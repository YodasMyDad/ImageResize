using System.Globalization;
using ImageMagick;
using ImageMagick.Drawing;
using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageResize.Codecs.Magick;

/// <summary>
/// Apache 2.0 Magick.NET image codec supporting HEIC/HEIF, AVIF, animated GIF/WebP, TIFF, BMP, SVG,
/// JPEG, PNG, CMYK-to-sRGB color conversion, and full EXIF/IPTC/XMP/ICC metadata policy control.
/// </summary>
public sealed partial class MagickCodec(
    IOptions<ImageResizeOptions> options,
    ILogger<MagickCodec> logger) : IImageCodec
{
    /// <inheritdoc />
    public string Name => "Magick.NET";

    /// <inheritdoc />
    public bool CanEncode(OutputFormat format) => format is
        OutputFormat.KeepOriginal or
        OutputFormat.Jpeg or
        OutputFormat.Png or
        OutputFormat.Webp or
        OutputFormat.Avif or
        OutputFormat.Bmp or
        OutputFormat.Gif or
        OutputFormat.Tiff;

    /// <inheritdoc />
    public async Task<ImageProbeResult> ProbeAsync(Stream input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var bytes = await ReadBoundedBytesAsync(input, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var infos = MagickImageInfo.ReadCollection(bytes).ToList();
        if (infos.Count == 0)
            throw new InvalidOperationException("Unable to decode image header with Magick.NET.");

        var first = infos[0];
        var rawW = checked((int)first.Width);
        var rawH = checked((int)first.Height);
        var orientation = MapOrientationToExif(first.Orientation);
        var (displayW, displayH) = ResizeMath.ApplyExifOrientationDimensions(rawW, rawH, orientation);
        var detectedFormat = FromMagickFormat(first.Format);
        var mime = MimeFromMagickFormat(first.Format);

        return new ImageProbeResult(
            Width: displayW,
            Height: displayH,
            RawWidth: rawW,
            RawHeight: rawH,
            ExifOrientation: orientation,
            ContentType: mime,
            Format: FormatUtilities.GetFormatNameFromMime(mime),
            DetectedFormat: detectedFormat,
            HasAlpha: first.Format is MagickFormat.Png or MagickFormat.Png32 or MagickFormat.Png64
                or MagickFormat.WebP or MagickFormat.Gif or MagickFormat.Gif87
                or MagickFormat.Avif or MagickFormat.Svg or MagickFormat.Ico,
            FrameCount: infos.Count);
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

        // Ping headers first to enforce MaxSourcePixels before allocating pixel buffers.
        var pingInfo = new MagickImageInfo(bytes);
        ValidateSourcePixels(checked((int)pingInfo.Width), checked((int)pingInfo.Height), opts.MaxSourcePixels);

        var resolvedFormat = ResolveOutputFormat(resizeOptions.OutputFormat, pingInfo.Format, originalContentType);
        var targetMagickFormat = ToMagickFormat(resolvedFormat);

        using var collection = new MagickImageCollection(bytes);
        if (collection.Count == 0)
            throw new InvalidOperationException("Image contains no frames.");

        var preserveAnimation = collection.Count > 1 && resolvedFormat is OutputFormat.Gif or OutputFormat.Webp;
        if (preserveAnimation)
        {
            collection.Coalesce();
        }
        else if (collection.Count > 1)
        {
            while (collection.Count > 1)
                collection.RemoveAt(collection.Count - 1);
        }

        var quality = Math.Clamp(resizeOptions.Quality ?? opts.DefaultQuality, 1, 100);
        if (resizeOptions.Lossless && resolvedFormat == OutputFormat.Jpeg)
            quality = Math.Max(quality, 95);
        var pngLevel = Math.Clamp(resizeOptions.PngCompressionLevel ?? opts.PngCompressionLevel, 0, 9);
        var isOpaque = FormatUtilities.IsOpaqueFormat(resolvedFormat);
        var bgColor = ParseMagickColor(resizeOptions.BackgroundColor, isOpaque);

        var outW = 0;
        var outH = 0;

        foreach (var frame in collection)
        {
            ct.ThrowIfCancellationRequested();
            ProcessFrame(frame, resizeOptions, opts.AllowUpscale, bgColor, isOpaque, resolvedFormat, pngLevel);
            outW = checked((int)frame.Width);
            outH = checked((int)frame.Height);
        }

        if (preserveAnimation && resolvedFormat == OutputFormat.Gif)
            collection.OptimizeTransparency();

        var outStream = EncodeCollectionWithSizeTarget(
            collection,
            resolvedFormat,
            targetMagickFormat,
            quality,
            resizeOptions.Lossless,
            resizeOptions.MaxOutputBytes,
            ct);

        var mime = FormatUtilities.GetMimeType(resolvedFormat);
        LogResized(logger, checked((int)pingInfo.Width), checked((int)pingInfo.Height), outW, outH, resolvedFormat, outStream.Length);

        return (outStream, mime, outW, outH);
    }

    private static void ProcessFrame(
        IMagickImage<byte> image,
        ResizeOptions resizeOptions,
        bool defaultAllowUpscale,
        MagickColor bgColor,
        bool isOpaqueTarget,
        OutputFormat resolvedFormat,
        int pngLevel)
    {
        if (resizeOptions.AutoOrient)
            image.AutoOrient();

        var rot = ((resizeOptions.RotationDegrees % 360) + 360) % 360;
        if (rot != 0)
            image.Rotate(rot);

        if (resizeOptions.FlipHorizontal)
            image.Flop();
        if (resizeOptions.FlipVertical)
            image.Flip();

        if (resizeOptions.ConvertToSrgb || image.ColorSpace == ColorSpace.CMYK)
        {
            if (image.GetColorProfile() is null && image.ColorSpace == ColorSpace.CMYK)
                image.SetProfile(ColorProfiles.USWebCoatedSWOP);

            image.TransformColorSpace(ColorProfiles.SRGB);
        }

        var layout = ResizeMath.CalculateLayout(
            checked((int)image.Width),
            checked((int)image.Height),
            resizeOptions,
            defaultAllowUpscale);

        if (layout.DrawWidth != (int)image.Width || layout.DrawHeight != (int)image.Height)
        {
            var geom = new MagickGeometry((uint)layout.DrawWidth, (uint)layout.DrawHeight)
            {
                IgnoreAspectRatio = true
            };
            image.FilterType = FilterType.Mitchell;
            image.Resize(geom);
        }

        if (resizeOptions.Mode == ResizeMode.FillCrop &&
            (layout.CanvasWidth != layout.DrawWidth || layout.CanvasHeight != layout.DrawHeight))
        {
            var cropX = Math.Max(0, -layout.DrawX);
            var cropY = Math.Max(0, -layout.DrawY);
            image.Crop(new MagickGeometry(cropX, cropY, (uint)layout.CanvasWidth, (uint)layout.CanvasHeight));
            image.ResetPage();
        }
        else if (resizeOptions.Mode == ResizeMode.Pad &&
                 (layout.CanvasWidth != layout.DrawWidth || layout.CanvasHeight != layout.DrawHeight))
        {
            image.BackgroundColor = bgColor;
            image.Extent(new MagickGeometry(-layout.DrawX, -layout.DrawY, (uint)layout.CanvasWidth, (uint)layout.CanvasHeight), bgColor);
            image.ResetPage();
        }

        if (resizeOptions.SharpenAmount > 0.001f)
        {
            var amount = Math.Clamp(resizeOptions.SharpenAmount, 0f, 1f) * 1.5;
            image.UnsharpMask(0, 1.0, amount, 0.02);
        }

        if (resizeOptions.Watermark is not null)
            ApplyWatermark(image, resizeOptions.Watermark);

        if (isOpaqueTarget)
        {
            image.BackgroundColor = bgColor;
            image.Alpha(AlphaAction.Remove);
        }

        ApplyMetadataPolicy(image, resizeOptions.MetadataPolicy);

        if (resolvedFormat == OutputFormat.Png)
        {
            image.Settings.SetDefine(MagickFormat.Png, "compression-level", pngLevel.ToString(CultureInfo.InvariantCulture));
        }
        else if (resolvedFormat == OutputFormat.Webp && resizeOptions.Lossless)
        {
            image.Settings.SetDefine(MagickFormat.WebP, "lossless", "true");
        }
        else if (resolvedFormat == OutputFormat.Avif && resizeOptions.Lossless)
        {
            image.Settings.SetDefine(MagickFormat.Avif, "lossless", "true");
        }
        else if (resolvedFormat == OutputFormat.Jpeg && resizeOptions.Lossless)
        {
            image.Settings.SetDefine(MagickFormat.Jpeg, "sampling-factor", "4:4:4");
        }
    }

    private static void ApplyMetadataPolicy(IMagickImage<byte> image, MetadataPolicy policy)
    {
        switch (policy)
        {
            case MetadataPolicy.StripAll:
                image.Strip();
                break;
            case MetadataPolicy.StripPrivateKeepIcc:
                var icc = image.GetColorProfile();
                image.Strip();
                if (icc is not null)
                    image.SetProfile(icc);
                break;
            case MetadataPolicy.PreserveAll:
                // Keep all EXIF, IPTC, XMP, and ICC profiles intact.
                break;
        }
    }

    private static void ApplyWatermark(IMagickImage<byte> image, WatermarkOptions wm)
    {
        var opacity = Math.Clamp(wm.Opacity, 0f, 1f);
        if (opacity <= 0f)
            return;

        var padding = Math.Max(0, wm.PaddingPx);

        if (!string.IsNullOrWhiteSpace(wm.ImagePath) && File.Exists(wm.ImagePath))
        {
            using var logo = new MagickImage(wm.ImagePath);
            var maxW = Math.Max(16, (int)image.Width / 4);
            var maxH = Math.Max(16, (int)image.Height / 4);
            if (logo.Width > maxW || logo.Height > maxH)
                logo.Resize(new MagickGeometry((uint)maxW, (uint)maxH));

            logo.Evaluate(Channels.Alpha, EvaluateOperator.Multiply, opacity);
            var (x, y) = ComputePosition((int)image.Width, (int)image.Height, (int)logo.Width, (int)logo.Height, padding, wm.Anchor);
            image.Composite(logo, x, y, CompositeOperator.Over);
        }

        if (!string.IsNullOrWhiteSpace(wm.Text))
        {
            var fontSize = wm.FontSize ?? Math.Clamp(image.Width * 0.035, 14.0, 72.0);
            var gravity = wm.Anchor switch
            {
                ResizeAnchor.TopLeft => Gravity.Northwest,
                ResizeAnchor.Top => Gravity.North,
                ResizeAnchor.TopRight => Gravity.Northeast,
                ResizeAnchor.Left => Gravity.West,
                ResizeAnchor.Right => Gravity.East,
                ResizeAnchor.BottomLeft => Gravity.Southwest,
                ResizeAnchor.Bottom => Gravity.South,
                ResizeAnchor.BottomRight => Gravity.Southeast,
                _ => Gravity.Center
            };

            var color = ParseMagickColor(wm.ColorHex, opaqueDefaultWhite: true);
            var alphaByte = (byte)Math.Round(opacity * 255f);
            var fill = new MagickColor(color.R, color.G, color.B, alphaByte);

            var draw = new Drawables()
                .FontPointSize(fontSize)
                .FillColor(fill)
                .Gravity(gravity)
                .Text(padding, padding, wm.Text);
            draw.Draw(image);
        }
    }

    private static (int X, int Y) ComputePosition(
        int canvasW,
        int canvasH,
        int contentW,
        int contentH,
        int padding,
        ResizeAnchor anchor)
    {
        var innerW = Math.Max(1, canvasW - (padding * 2));
        var innerH = Math.Max(1, canvasH - (padding * 2));
        var (dx, dy) = ResizeMath.ComputeAnchorOffset(innerW, innerH, contentW, contentH, anchor);
        return (Math.Clamp(padding + dx, 0, Math.Max(0, canvasW - contentW)),
                Math.Clamp(padding + dy, 0, Math.Max(0, canvasH - contentH)));
    }

    private static MemoryStream EncodeCollectionWithSizeTarget(
        MagickImageCollection collection,
        OutputFormat resolvedFormat,
        MagickFormat targetFormat,
        int initialQuality,
        bool lossless,
        long? maxOutputBytes,
        CancellationToken ct)
    {
        var first = WriteCollection(collection, targetFormat, initialQuality);
        if (maxOutputBytes is null or <= 0 || first.Length <= maxOutputBytes.Value || !FormatUtilities.SupportsLossyQuality(resolvedFormat) || lossless)
            return first;

        var targetBytes = maxOutputBytes.Value;
        first.Dispose();

        MemoryStream? bestFit = null;
        var low = 10;
        var high = Math.Max(10, initialQuality - 1);

        while (low <= high)
        {
            ct.ThrowIfCancellationRequested();
            var mid = (low + high) / 2;
            var candidate = WriteCollection(collection, targetFormat, mid);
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

        return bestFit ?? WriteCollection(collection, targetFormat, 10);
    }

    private static MemoryStream WriteCollection(
        MagickImageCollection collection,
        MagickFormat format,
        int quality)
    {
        foreach (var frame in collection)
            frame.Quality = (uint)Math.Clamp(quality, 1, 100);

        var ms = new MemoryStream();
        try
        {
            if (collection.Count == 1)
                collection[0].Write(ms, format);
            else
                collection.Write(ms, format);

            ms.Position = 0;
            return ms;
        }
        catch
        {
            ms.Dispose();
            throw;
        }
    }

    private async Task<byte[]> ReadBoundedBytesAsync(Stream input, CancellationToken ct)
    {
        var maxBytes = options.Value.MaxSourceBytes;
        if (input.CanSeek && maxBytes > 0 && input.Length - input.Position > maxBytes)
            throw new ImageTooLargeException($"Source image exceeds MaxSourceBytes ({maxBytes:N0} bytes).");

        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (maxBytes > 0 && total > maxBytes)
                throw new ImageTooLargeException($"Source image exceeds MaxSourceBytes ({maxBytes:N0} bytes).");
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

    private static OutputFormat ResolveOutputFormat(
        OutputFormat requested,
        MagickFormat sourceFormat,
        string? originalContentType)
    {
        if (requested != OutputFormat.KeepOriginal)
            return requested;

        var mapped = FromMagickFormat(sourceFormat);
        if (mapped != OutputFormat.KeepOriginal)
            return mapped;

        var fromMime = FormatUtilities.FromMimeType(originalContentType);
        return fromMime != OutputFormat.KeepOriginal ? fromMime : OutputFormat.Png;
    }

    private static OutputFormat FromMagickFormat(MagickFormat format) => format switch
    {
        MagickFormat.Jpeg or MagickFormat.Jpg or MagickFormat.Pjpeg => OutputFormat.Jpeg,
        MagickFormat.Png or MagickFormat.Png00 or MagickFormat.Png8 or MagickFormat.Png24 or MagickFormat.Png32 or MagickFormat.Png48 or MagickFormat.Png64 => OutputFormat.Png,
        MagickFormat.WebP => OutputFormat.Webp,
        MagickFormat.Avif => OutputFormat.Avif,
        MagickFormat.Bmp or MagickFormat.Bmp2 or MagickFormat.Bmp3 => OutputFormat.Bmp,
        MagickFormat.Gif or MagickFormat.Gif87 => OutputFormat.Gif,
        MagickFormat.Tiff or MagickFormat.Tif or MagickFormat.Tiff64 or MagickFormat.Ptif => OutputFormat.Tiff,
        _ => OutputFormat.KeepOriginal
    };

    private static MagickFormat ToMagickFormat(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => MagickFormat.Jpeg,
        OutputFormat.Png => MagickFormat.Png,
        OutputFormat.Webp => MagickFormat.WebP,
        OutputFormat.Avif => MagickFormat.Avif,
        OutputFormat.Bmp => MagickFormat.Bmp3,
        OutputFormat.Gif => MagickFormat.Gif,
        OutputFormat.Tiff => MagickFormat.Tiff,
        _ => throw new UnsupportedImageFormatException($"Unsupported output format '{format}'.")
    };

    private static string MimeFromMagickFormat(MagickFormat format) => format switch
    {
        MagickFormat.Jpeg or MagickFormat.Jpg or MagickFormat.Pjpeg => "image/jpeg",
        MagickFormat.Png or MagickFormat.Png00 or MagickFormat.Png8 or MagickFormat.Png24 or MagickFormat.Png32 or MagickFormat.Png48 or MagickFormat.Png64 => "image/png",
        MagickFormat.WebP => "image/webp",
        MagickFormat.Avif => "image/avif",
        MagickFormat.Heic => "image/heic",
        MagickFormat.Heif => "image/heif",
        MagickFormat.Gif or MagickFormat.Gif87 => "image/gif",
        MagickFormat.Bmp or MagickFormat.Bmp2 or MagickFormat.Bmp3 => "image/bmp",
        MagickFormat.Tiff or MagickFormat.Tif or MagickFormat.Tiff64 or MagickFormat.Ptif => "image/tiff",
        MagickFormat.Svg or MagickFormat.Svgz or MagickFormat.Msvg => "image/svg+xml",
        MagickFormat.Ico or MagickFormat.Icon => "image/x-icon",
        _ => "application/octet-stream"
    };

    private static int MapOrientationToExif(Orientation orientation) => orientation switch
    {
        Orientation.TopLeft => 1,
        Orientation.TopRight => 2,
        Orientation.BottomRight => 3,
        Orientation.BottomLeft => 4,
        Orientation.LeftTop => 5,
        Orientation.RightTop => 6,
        Orientation.RightBottom => 7,
        Orientation.LeftBottom => 8,
        _ => 1
    };

    private static MagickColor ParseMagickColor(string? hex, bool opaqueDefaultWhite)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return opaqueDefaultWhite ? MagickColors.White : MagickColors.Transparent;

        try
        {
            return new MagickColor(hex.Trim());
        }
        catch (ArgumentException)
        {
            return opaqueDefaultWhite ? MagickColors.White : MagickColors.Transparent;
        }
    }

    [LoggerMessage(EventId = 2301, Level = LogLevel.Debug,
        Message = "Magick.NET resized {SrcW}x{SrcH} -> {OutW}x{OutH} ({Format}, {Bytes} bytes)")]
    private static partial void LogResized(
        ILogger logger,
        int srcW,
        int srcH,
        int outW,
        int outH,
        OutputFormat format,
        long bytes);
}
