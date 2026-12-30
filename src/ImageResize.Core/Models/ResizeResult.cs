namespace ImageResize.Core.Models;

/// <summary>
/// Result of a cached disk-backed image resize operation.
/// </summary>
/// <param name="OriginalPath">Absolute path to the source image on disk.</param>
/// <param name="CachedPath">Absolute path to the cached derivative on disk.</param>
/// <param name="ContentType">Output MIME content type.</param>
/// <param name="OutputWidth">Width of the resized derivative in pixels.</param>
/// <param name="OutputHeight">Height of the resized derivative in pixels.</param>
/// <param name="BytesWritten">Byte size of the cached derivative file.</param>
/// <param name="CacheHit">Whether the derivative was served from cache rather than newly generated.</param>
public sealed record ResizeResult(
    string OriginalPath,
    string CachedPath,
    string ContentType,
    int OutputWidth,
    int OutputHeight,
    long BytesWritten,
    bool CacheHit = false);
