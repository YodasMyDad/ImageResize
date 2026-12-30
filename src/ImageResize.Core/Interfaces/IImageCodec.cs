using ImageResize.Core.Models;

namespace ImageResize.Core.Interfaces;

/// <summary>
/// Abstraction for image decoding, resizing, and encoding backends.
/// </summary>
public interface IImageCodec
{
    /// <summary>Display name of the codec backend (for example <c>SkiaSharp</c> or <c>Magick.NET</c>).</summary>
    string Name { get; }

    /// <summary>Returns <c>true</c> if this codec can encode images into <paramref name="format"/>.</summary>
    bool CanEncode(OutputFormat format);

    /// <summary>
    /// Reads image header metadata (dimensions, EXIF orientation, format, alpha) without decoding full pixel buffers.
    /// </summary>
    Task<ImageProbeResult> ProbeAsync(Stream input, CancellationToken ct = default);

    /// <summary>
    /// Decodes, transforms, resizes, and encodes the image according to <paramref name="resizeOptions"/>.
    /// </summary>
    Task<(Stream Output, string ContentType, int OutW, int OutH)> ResizeAsync(
        Stream input,
        string? originalContentType,
        ResizeOptions resizeOptions,
        CancellationToken ct = default);
}
