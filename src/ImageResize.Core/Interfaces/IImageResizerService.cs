using ImageResize.Core.Models;

namespace ImageResize.Core.Interfaces;

/// <summary>
/// High-level service for probing, resizing, and caching images.
/// </summary>
public interface IImageResizerService
{
    /// <summary>
    /// Loads an image relative to <c>WebRoot</c>, resizes it if not cached, writes to disk cache atomically, and returns metadata.
    /// </summary>
    Task<ResizeResult> EnsureResizedAsync(
        string relativePath,
        ResizeOptions resizeOptions,
        CancellationToken ct = default);

    /// <summary>
    /// Probes image header metadata from a stream without performing a full pixel decode.
    /// </summary>
    Task<ImageProbeResult> ProbeAsync(
        Stream original,
        CancellationToken ct = default);

    /// <summary>
    /// Resizes a stream directly without interacting with disk cache.
    /// </summary>
    Task<(Stream Stream, string ContentType, int Width, int Height)> ResizeToStreamAsync(
        Stream original,
        string? originalContentType,
        ResizeOptions resizeOptions,
        CancellationToken ct = default);

    /// <summary>
    /// Resizes a stream and returns a rich <see cref="ImageResult"/> containing stream data and metadata.
    /// </summary>
    Task<ImageResult> ResizeAsync(
        Stream original,
        string? originalContentType,
        ResizeOptions resizeOptions,
        CancellationToken ct = default);

    /// <summary>Gets the underlying <see cref="IImageCodec"/> used by this service.</summary>
    IImageCodec GetCodec();
}
