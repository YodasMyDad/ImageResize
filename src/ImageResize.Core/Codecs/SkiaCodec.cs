using System.Globalization;
using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace ImageResize.Core.Codecs;

/// <summary>
/// High-performance, cross-platform SkiaSharp 4.x image codec supporting JPEG, PNG, WebP, and BMP encoding,
/// EXIF orientation correction, crop/pad/fit layouts, alpha flattening, sharpening, watermarking,
/// and target byte-size compression.
/// </summary>
public sealed partial class SkiaCodec(
    IOptions<ImageResizeOptions> options,
    ILogger<SkiaCodec> logger) : IImageCodec
{
    /// <inheritdoc />
    public string Name => "SkiaSharp";

    /// <inheritdoc />
    public bool CanEncode(OutputFormat format) => format is
        OutputFormat.KeepOriginal or
        OutputFormat.Jpeg or
        OutputFormat.Png or
        OutputFormat.Webp or
        OutputFormat.Bmp;

    /// <inheritdoc />
    public async Task<ImageProbeResult> ProbeAsync(Stream input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var bytes = await ReadBoundedBytesAsync(input, ct).ConfigureAwait(false);
        using var skData = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(skData)
            ?? throw new InvalidOperationException("Unable to decode image header.");

        var info = codec.Info;
        var origin = (int)codec.EncodedOrigin;
        var (displayW, displayH) = ResizeMath.ApplyExifOrientationDimensions(info.Width, info.Height, origin);
        var detectedFormat = FromSkiaFormat(codec.EncodedFormat);
        var mime = MimeFromSkiaFormat(codec.EncodedFormat);
        var frameCount = Math.Max(1, codec.FrameCount);

        return new ImageProbeResult(
            Width: displayW,
            Height: displayH,
            RawWidth: info.Width,
            RawHeight: info.Height,
            ExifOrientation: origin is >= 1 and <= 8 ? origin : 1,
            ContentType: mime,
            Format: FormatUtilities.GetFormatNameFromMime(mime),
            DetectedFormat: detectedFormat,
            HasAlpha: !info.IsOpaque,
            FrameCount: frameCount);
    }

    /// <inheritdoc />
    public async Task<(Stream Output, string ContentType, int OutW, int OutH)> ResizeAsync(
        Stream input,
        string? originalContentType,
        ResizeOptions resizeOptions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(resizeOptions);

        var opts = options.Value;
        var bytes = await ReadBoundedBytesAsync(input, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        using var skData = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(skData)
            ?? throw new InvalidOperationException("Unable to decode image.");

        var info = codec.Info;
        ValidateSourcePixels(info.Width, info.Height, opts.MaxSourcePixels);

        var resolvedFormat = ResolveOutputFormat(resizeOptions.OutputFormat, codec.EncodedFormat, originalContentType);
        if (!CanEncode(resolvedFormat) || resolvedFormat == OutputFormat.KeepOriginal)
        {
            throw new UnsupportedImageFormatException(
                $"SkiaSharp codec cannot encode format '{codec.EncodedFormat}'. " +
                "Specify an output format (JPEG, PNG, WebP, BMP) or register ImageResize.Codecs.Magick.");
        }

        using var decoded = SKBitmap.Decode(codec)
            ?? throw new InvalidOperationException("Unable to decode bitmap pixels from image data.");

        ct.ThrowIfCancellationRequested();

        using var oriented = ApplyOrientationAndTransforms(
            decoded,
            resizeOptions.AutoOrient ? codec.EncodedOrigin : SKEncodedOrigin.TopLeft,
            resizeOptions.RotationDegrees,
            resizeOptions.FlipHorizontal,
            resizeOptions.FlipVertical);

        var layout = ResizeMath.CalculateLayout(oriented.Width, oriented.Height, resizeOptions, opts.AllowUpscale);
        var isOpaqueTarget = FormatUtilities.IsOpaqueFormat(resolvedFormat);

        var targetColorSpace = resizeOptions.ConvertToSrgb
            ? SKColorSpace.CreateSrgb()
            : oriented.ColorSpace ?? SKColorSpace.CreateSrgb();

        var targetInfo = new SKImageInfo(
            layout.CanvasWidth,
            layout.CanvasHeight,
            SKColorType.Bgra8888,
            isOpaqueTarget ? SKAlphaType.Opaque : SKAlphaType.Premul,
            targetColorSpace);

        using var canvasBitmap = RenderResizedCanvas(oriented, targetInfo, layout, resizeOptions, isOpaqueTarget);

        var quality = Math.Clamp(resizeOptions.Quality ?? opts.DefaultQuality, 1, 100);
        var pngLevel = Math.Clamp(resizeOptions.PngCompressionLevel ?? opts.PngCompressionLevel, 0, 9);

        var outStream = EncodeWithOptionalSizeTarget(
            canvasBitmap,
            resolvedFormat,
            quality,
            pngLevel,
            resizeOptions.Lossless,
            resizeOptions.MaxOutputBytes,
            ct);

        var mime = FormatUtilities.GetMimeType(resolvedFormat);
        LogResized(logger, oriented.Width, oriented.Height, canvasBitmap.Width, canvasBitmap.Height, resolvedFormat, outStream.Length);

        return (outStream, mime, canvasBitmap.Width, canvasBitmap.Height);
    }

    private async Task<byte[]> ReadBoundedBytesAsync(Stream input, CancellationToken ct)
    {
        var maxBytes = options.Value.MaxSourceBytes;
        if (input.CanSeek && maxBytes > 0 && input.Length - input.Position > maxBytes)
        {
            throw new ImageTooLargeException(
                $"Source image exceeds MaxSourceBytes ({maxBytes:N0} bytes).");
        }

        using var ms = input.CanSeek && input.Length >= input.Position && input.Length - input.Position <= int.MaxValue
            ? new MemoryStream((int)(input.Length - input.Position))
            : new MemoryStream();

        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (maxBytes > 0 && total > maxBytes)
            {
                throw new ImageTooLargeException(
                    $"Source image exceeds MaxSourceBytes ({maxBytes:N0} bytes).");
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static void ValidateSourcePixels(int width, int height, long maxSourcePixels)
    {
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException($"Invalid image dimensions ({width}x{height}).");

        if (maxSourcePixels > 0 && (long)width * height > maxSourcePixels)
        {
            throw new ImageTooLargeException(
                $"Source image dimensions ({width}x{height} = {(long)width * height:N0} px) exceed MaxSourcePixels ({maxSourcePixels:N0}).");
        }
    }

    private static SKBitmap ApplyOrientationAndTransforms(
        SKBitmap source,
        SKEncodedOrigin origin,
        int rotationDegrees,
        bool flipH,
        bool flipV)
    {
        var current = ApplyExifOrigin(source, origin);
        var normalizedRot = ((rotationDegrees % 360) + 360) % 360;

        if (normalizedRot == 0 && !flipH && !flipV)
            return current;

        var ownsCurrent = !ReferenceEquals(current, source);
        try
        {
            var (outW, outH) = ResizeMath.ApplyRotationDimensions(current.Width, current.Height, normalizedRot);
            var info = new SKImageInfo(outW, outH, current.ColorType, current.AlphaType, current.ColorSpace);
            var transformed = new SKBitmap(info);
            using var canvas = new SKCanvas(transformed);
            canvas.Clear(SKColors.Transparent);

            canvas.Translate(outW / 2f, outH / 2f);
            if (flipH || flipV)
                canvas.Scale(flipH ? -1f : 1f, flipV ? -1f : 1f);
            if (normalizedRot != 0)
                canvas.RotateDegrees(normalizedRot);
            canvas.Translate(-current.Width / 2f, -current.Height / 2f);
            using var curImg = SKImage.FromBitmap(current);
            canvas.DrawImage(curImg, 0, 0, SKSamplingOptions.Default);
            canvas.Flush();

            return transformed;
        }
        finally
        {
            if (ownsCurrent)
                current.Dispose();
        }
    }

    private static SKBitmap ApplyExifOrigin(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
            return source.Copy();

        var w = source.Width;
        var h = source.Height;
        var (outW, outH) = ResizeMath.ApplyExifOrientationDimensions(w, h, (int)origin);

        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity
        };

        var info = new SKImageInfo(outW, outH, source.ColorType, source.AlphaType, source.ColorSpace);
        var result = new SKBitmap(info);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix);
        using var srcImg = SKImage.FromBitmap(source);
        canvas.DrawImage(srcImg, 0, 0, SKSamplingOptions.Default);
        canvas.Flush();
        return result;
    }

    private static SKBitmap RenderResizedCanvas(
        SKBitmap oriented,
        SKImageInfo targetInfo,
        ResizeLayout layout,
        ResizeOptions resizeOptions,
        bool isOpaqueTarget)
    {
        var isDownscale = layout.DrawWidth < oriented.Width || layout.DrawHeight < oriented.Height;
        var sampling = isDownscale
            ? new SKSamplingOptions(SKCubicResampler.Mitchell)
            : new SKSamplingOptions(SKCubicResampler.CatmullRom);

        var destBitmap = new SKBitmap(targetInfo);
        using var canvas = new SKCanvas(destBitmap);

        var bgColor = ParseBackgroundColor(resizeOptions.BackgroundColor, isOpaqueTarget);
        canvas.Clear(bgColor);

        using var srcImage = SKImage.FromBitmap(oriented);
        var destRect = SKRect.Create(layout.DrawX, layout.DrawY, layout.DrawWidth, layout.DrawHeight);

        if (resizeOptions.SharpenAmount > 0.001f)
        {
            using var resizedStep = new SKBitmap(targetInfo);
            using (var stepCanvas = new SKCanvas(resizedStep))
            {
                stepCanvas.Clear(bgColor);
                stepCanvas.DrawImage(srcImage, destRect, sampling);
                stepCanvas.Flush();
            }

            var amount = Math.Clamp(resizeOptions.SharpenAmount, 0f, 1f) * 0.6f;
            float[] kernel =
            [
                0f, -amount, 0f,
                -amount, 1f + (4f * amount), -amount,
                0f, -amount, 0f
            ];

            using var filter = SKImageFilter.CreateMatrixConvolution(
                new SKSizeI(3, 3),
                kernel,
                gain: 1f,
                bias: 0f,
                kernelOffset: new SKPointI(1, 1),
                tileMode: SKShaderTileMode.Clamp,
                convolveAlpha: false);
            using var paint = new SKPaint { ImageFilter = filter };
            using var stepImg = SKImage.FromBitmap(resizedStep);
            canvas.DrawImage(stepImg, 0, 0, SKSamplingOptions.Default, paint);
        }
        else
        {
            canvas.DrawImage(srcImage, destRect, sampling);
        }

        if (resizeOptions.Watermark is not null)
            DrawWatermark(canvas, targetInfo.Width, targetInfo.Height, resizeOptions.Watermark);

        canvas.Flush();
        return destBitmap;
    }

    private static void DrawWatermark(SKCanvas canvas, int width, int height, WatermarkOptions wm)
    {
        var opacity = Math.Clamp(wm.Opacity, 0f, 1f);
        if (opacity <= 0f)
            return;

        var alpha = (byte)Math.Round(opacity * 255f);
        var padding = Math.Max(0, wm.PaddingPx);

        if (!string.IsNullOrWhiteSpace(wm.ImagePath) && File.Exists(wm.ImagePath))
        {
            using var logo = SKBitmap.Decode(wm.ImagePath);
            if (logo is not null && logo.Width > 0 && logo.Height > 0)
            {
                var maxLogoW = Math.Max(16, width / 4);
                var maxLogoH = Math.Max(16, height / 4);
                var scale = Math.Min(1.0, Math.Min((double)maxLogoW / logo.Width, (double)maxLogoH / logo.Height));
                var drawW = Math.Max(1, (int)Math.Round(logo.Width * scale));
                var drawH = Math.Max(1, (int)Math.Round(logo.Height * scale));
                var (x, y) = ComputeWatermarkPosition(width, height, drawW, drawH, padding, wm.Anchor);

                using var logoImg = SKImage.FromBitmap(logo);
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha(alpha) };
                canvas.DrawImage(logoImg, SKRect.Create(x, y, drawW, drawH), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
            }
        }

        if (!string.IsNullOrWhiteSpace(wm.Text))
        {
            var fontSize = wm.FontSize ?? Math.Clamp(width * 0.035f, 14f, 72f);
            using var font = new SKFont(SKTypeface.Default, fontSize);
            var textWidth = font.MeasureText(wm.Text);
            var metrics = font.Metrics;
            var textHeight = Math.Max(fontSize, metrics.Descent - metrics.Ascent);

            var (x, y) = ComputeWatermarkPosition(
                width,
                height,
                (int)Math.Ceiling(textWidth),
                (int)Math.Ceiling(textHeight),
                padding,
                wm.Anchor);

            var baseColor = ParseHexColor(wm.ColorHex, SKColors.White);
            var baselineY = y - metrics.Ascent;

            // Subtle dark drop shadow for legibility on light backgrounds.
            using var shadowPaint = new SKPaint
            {
                IsAntialias = true,
                Color = SKColors.Black.WithAlpha((byte)(alpha * 0.65f))
            };
            canvas.DrawText(wm.Text, x + 1.5f, baselineY + 1.5f, SKTextAlign.Left, font, shadowPaint);

            using var textPaint = new SKPaint
            {
                IsAntialias = true,
                Color = baseColor.WithAlpha(alpha)
            };
            canvas.DrawText(wm.Text, x, baselineY, SKTextAlign.Left, font, textPaint);
        }
    }

    private static (int X, int Y) ComputeWatermarkPosition(
        int canvasW,
        int canvasH,
        int contentW,
        int contentH,
        int padding,
        ResizeAnchor anchor)
    {
        var innerW = Math.Max(1, canvasW - (padding * 2));
        var innerH = Math.Max(1, canvasH - (padding * 2));
        var (relX, relY) = ResizeMath.ComputeAnchorOffset(innerW, innerH, contentW, contentH, anchor);
        return (Math.Clamp(padding + relX, 0, Math.Max(0, canvasW - contentW)),
                Math.Clamp(padding + relY, 0, Math.Max(0, canvasH - contentH)));
    }

    private static MemoryStream EncodeWithOptionalSizeTarget(
        SKBitmap bitmap,
        OutputFormat format,
        int initialQuality,
        int pngCompressionLevel,
        bool lossless,
        long? maxOutputBytes,
        CancellationToken ct)
    {
        var first = EncodeSingle(bitmap, format, initialQuality, pngCompressionLevel, lossless);
        if (maxOutputBytes is null or <= 0 || first.Length <= maxOutputBytes.Value || !FormatUtilities.SupportsLossyQuality(format) || lossless)
            return first;

        // Binary search lossy quality down to 10 to fit within MaxOutputBytes with highest visual quality.
        var targetBytes = maxOutputBytes.Value;
        first.Dispose();

        MemoryStream? bestFit = null;
        var low = 10;
        var high = Math.Max(10, initialQuality - 1);

        while (low <= high)
        {
            ct.ThrowIfCancellationRequested();
            var mid = (low + high) / 2;
            var candidate = EncodeSingle(bitmap, format, mid, pngCompressionLevel, lossless: false);
            if (candidate.Length <= targetBytes)
            {
                bestFit?.Dispose();
                bestFit = candidate;
                low = mid + 1;
            }
            else
            {
                candidate.Dispose();
                high = mid - 1;
            }
        }

        if (bestFit is not null)
            return bestFit;

        // Even quality 10 exceeded budget; return lowest quality encode cleanly rather than failing.
        return EncodeSingle(bitmap, format, quality: 10, pngCompressionLevel, lossless: false);
    }

    private static MemoryStream EncodeSingle(
        SKBitmap bitmap,
        OutputFormat format,
        int quality,
        int pngCompressionLevel,
        bool lossless)
    {
        var outStream = new MemoryStream();
        try
        {
            if (format == OutputFormat.Bmp)
            {
                BmpEncoder.Encode(bitmap, outStream);
                outStream.Position = 0;
                return outStream;
            }

            using var pixmap = bitmap.PeekPixels()
                ?? throw new InvalidOperationException("Failed to access pixel buffer for encoding.");

            using var wStream = new SKDynamicMemoryWStream();
            var ok = format switch
            {
                OutputFormat.Png => pixmap.Encode(
                    wStream,
                    new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, pngCompressionLevel)),
                OutputFormat.Jpeg => pixmap.Encode(
                    wStream,
                    new SKJpegEncoderOptions(
                        lossless ? Math.Max(quality, 95) : quality,
                        lossless ? SKJpegEncoderDownsample.Downsample444 : SKJpegEncoderDownsample.Downsample420,
                        SKJpegEncoderAlphaOption.Ignore)),
                OutputFormat.Webp => pixmap.Encode(
                    wStream,
                    new SKWebpEncoderOptions(
                        lossless ? SKWebpEncoderCompression.Lossless : SKWebpEncoderCompression.Lossy,
                        lossless ? 100f : quality)),
                _ => throw new UnsupportedImageFormatException($"SkiaSharp does not support encoding '{format}'.")
            };

            if (!ok)
                throw new InvalidOperationException($"SkiaSharp failed to encode image as {format}.");

            using var encoded = wStream.DetachAsData()
                ?? throw new InvalidOperationException($"SkiaSharp produced empty output encoding {format}.");

            encoded.SaveTo(outStream);
            outStream.Position = 0;
            return outStream;
        }
        catch
        {
            outStream.Dispose();
            throw;
        }
    }

    private static OutputFormat ResolveOutputFormat(
        OutputFormat requested,
        SKEncodedImageFormat sourceFormat,
        string? originalContentType)
    {
        if (requested != OutputFormat.KeepOriginal)
            return requested;

        var mapped = FromSkiaFormat(sourceFormat);
        if (mapped != OutputFormat.KeepOriginal)
            return mapped;

        return FormatUtilities.FromMimeType(originalContentType);
    }

    private static OutputFormat FromSkiaFormat(SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Jpeg => OutputFormat.Jpeg,
        SKEncodedImageFormat.Png => OutputFormat.Png,
        SKEncodedImageFormat.Webp => OutputFormat.Webp,
        SKEncodedImageFormat.Avif => OutputFormat.Avif,
        SKEncodedImageFormat.Bmp => OutputFormat.Bmp,
        SKEncodedImageFormat.Gif => OutputFormat.Gif,
        SKEncodedImageFormat.Dng => OutputFormat.Tiff,
        _ => OutputFormat.KeepOriginal
    };

    private static string MimeFromSkiaFormat(SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Jpeg => "image/jpeg",
        SKEncodedImageFormat.Png => "image/png",
        SKEncodedImageFormat.Webp => "image/webp",
        SKEncodedImageFormat.Gif => "image/gif",
        SKEncodedImageFormat.Bmp => "image/bmp",
        SKEncodedImageFormat.Avif => "image/avif",
        SKEncodedImageFormat.Heif => "image/heif",
        SKEncodedImageFormat.Ico => "image/x-icon",
        SKEncodedImageFormat.Dng => "image/tiff",
        _ => "application/octet-stream"
    };

    private static SKColor ParseBackgroundColor(string? hex, bool opaqueDefaultWhite)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return opaqueDefaultWhite ? SKColors.White : SKColors.Transparent;

        return ParseHexColor(hex, opaqueDefaultWhite ? SKColors.White : SKColors.Transparent);
    }

    private static SKColor ParseHexColor(string? hex, SKColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;

        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#", StringComparison.Ordinal))
            span = span[1..];

        if (span.Length == 6 && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return new SKColor((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF), 255);

        if (span.Length == 8 && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
            return new SKColor((byte)((argb >> 16) & 0xFF), (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF), (byte)((argb >> 24) & 0xFF));

        return fallback;
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Debug,
        Message = "SkiaSharp resized {SrcW}x{SrcH} -> {OutW}x{OutH} ({Format}, {Bytes} bytes)")]
    private static partial void LogResized(
        ILogger logger,
        int srcW,
        int srcH,
        int outW,
        int outH,
        OutputFormat format,
        long bytes);
}
