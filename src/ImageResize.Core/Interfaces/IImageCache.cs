using ImageResize.Core.Models;

namespace ImageResize.Core.Interfaces;

/// <summary>
/// Cached derivative dimensions stored alongside a cached image.
/// </summary>
/// <param name="Width">Output width in pixels.</param>
/// <param name="Height">Output height in pixels.</param>
/// <param name="ContentType">Output MIME content type.</param>
public sealed record CachedImageMetadata(int Width, int Height, string ContentType);

/// <summary>
/// Abstraction for persistent image derivative caching.
/// </summary>
public interface IImageCache
{
    /// <summary>
    /// Computes the deterministic cache file path for the requested derivative.
    /// </summary>
    string GetCachedFilePath(
        string relPath,
        ResizeOptions resizeOptions,
        string sourceSignature,
        OutputFormat resolvedOutputFormat = OutputFormat.KeepOriginal);

    /// <summary>Checks whether a cached derivative exists at <paramref name="cachedPath"/>.</summary>
    Task<bool> ExistsAsync(string cachedPath, CancellationToken ct = default);

    /// <summary>Opens an existing cached derivative for reading.</summary>
    Task<Stream> OpenReadAsync(string cachedPath, CancellationToken ct = default);

    /// <summary>
    /// Attempts to read cached derivative metadata (output dimensions and content type), returning <c>null</c> if unavailable.
    /// </summary>
    Task<CachedImageMetadata?> TryReadMetadataAsync(string cachedPath, CancellationToken ct = default);

    /// <summary>
    /// Writes derivative bytes (and optional metadata) atomically so concurrent readers never observe partial files.
    /// </summary>
    Task WriteAtomicallyAsync(
        string cachedPath,
        Stream data,
        CachedImageMetadata? metadata = null,
        CancellationToken ct = default);
}
