using ImageResize.Core.Codecs;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;

namespace ImageResize.Codecs.Magick;

/// <summary>
/// Composite codec combining SkiaSharp's high-speed decode/encode path for common single-frame formats
/// (JPEG, PNG, WebP, BMP) with automatic fallback to <see cref="MagickCodec"/> for HEIC/HEIF, AVIF,
/// animated GIF/WebP, TIFF, SVG, EXIF/ICC metadata preservation, and wide-gamut/CMYK color spaces.
/// </summary>
public sealed class CompositeImageCodec(SkiaCodec skia, MagickCodec magick) : IImageCodec
{
    /// <inheritdoc />
    public string Name => "Composite (SkiaSharp + Magick.NET)";

    /// <inheritdoc />
    public bool CanEncode(OutputFormat format) => skia.CanEncode(format) || magick.CanEncode(format);

    /// <inheritdoc />
    public async Task<ImageProbeResult> ProbeAsync(Stream input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (working, owns) = await BufferIfNeededAsync(input, ct).ConfigureAwait(false);
        try
        {
            var pos = working.Position;
            try
            {
                return await skia.ProbeAsync(working, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                working.Position = pos;
                return await magick.ProbeAsync(working, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (owns)
                await working.DisposeAsync().ConfigureAwait(false);
        }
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

        var (working, owns) = await BufferIfNeededAsync(input, ct).ConfigureAwait(false);
        try
        {
            var pos = working.Position;
            if (RequiresMagickUpfront(resizeOptions, originalContentType))
                return await magick.ResizeAsync(working, originalContentType, resizeOptions, ct).ConfigureAwait(false);

            // Try fast Skia probe first to detect multi-frame animations or unsupported formats.
            ImageProbeResult? probe = null;
            try
            {
                probe = await skia.ProbeAsync(working, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // Format not decoded by Skia (e.g., TIFF, HEIC, SVG) -> route to Magick.NET.
            }

            working.Position = pos;

            var targetFormat = resizeOptions.OutputFormat != OutputFormat.KeepOriginal
                ? resizeOptions.OutputFormat
                : probe?.DetectedFormat ?? OutputFormat.KeepOriginal;

            var canUseSkia = probe is not null &&
                             probe.FrameCount <= 1 &&
                             targetFormat != OutputFormat.KeepOriginal &&
                             skia.CanEncode(targetFormat);

            if (canUseSkia)
            {
                try
                {
                    return await skia.ResizeAsync(working, originalContentType, resizeOptions, ct).ConfigureAwait(false);
                }
                catch (UnsupportedImageFormatException)
                {
                    working.Position = pos;
                }
                catch (InvalidOperationException)
                {
                    working.Position = pos;
                }
            }

            return await magick.ResizeAsync(working, originalContentType, resizeOptions, ct).ConfigureAwait(false);
        }
        finally
        {
            if (owns)
                await working.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static bool RequiresMagickUpfront(ResizeOptions opts, string? contentType)
    {
        if (opts.MetadataPolicy == MetadataPolicy.PreserveAll)
            return true;

        if (opts.OutputFormat is OutputFormat.Avif or OutputFormat.Gif or OutputFormat.Tiff)
            return true;

        if (!string.IsNullOrEmpty(contentType))
        {
            var lower = contentType.ToLowerInvariant();
            if (lower is "image/heic" or "image/heif" or "image/tiff" or "image/svg+xml" or "image/avif" or "image/gif")
                return true;
        }

        return false;
    }

    private static async Task<(Stream Stream, bool Owns)> BufferIfNeededAsync(Stream input, CancellationToken ct)
    {
        if (input.CanSeek)
            return (input, false);

        var ms = new MemoryStream();
        await input.CopyToAsync(ms, ct).ConfigureAwait(false);
        ms.Position = 0;
        return (ms, true);
    }
}
