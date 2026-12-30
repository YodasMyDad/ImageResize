using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageResize.Core.Services;

/// <summary>
/// Core image resizing service coordinating path security, keyed thundering-herd locking,
/// codec execution, and disk caching.
/// </summary>
public sealed partial class ImageResizerService(
    IOptions<ImageResizeOptions> options,
    IImageCache cache,
    IImageCodec codec,
    ILogger<ImageResizerService> logger) : IImageResizerService
{
    private readonly AsyncKeyedLocker _locker = new();

    /// <inheritdoc />
    public async Task<ResizeResult> EnsureResizedAsync(
        string relativePath,
        ResizeOptions resizeOptions,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(resizeOptions);

        var originalPath = PathSecurity.ResolveSafePath(options.Value.WebRoot, relativePath);
        if (!File.Exists(originalPath))
            throw new FileNotFoundException("Original image not found.", originalPath);

        var sourceSignature = await GenerateSourceSignatureAsync(originalPath, ct).ConfigureAwait(false);
        var resolvedOutputFormat = resizeOptions.OutputFormat != OutputFormat.KeepOriginal
            ? resizeOptions.OutputFormat
            : FormatUtilities.FromMimeType(FormatUtilities.GetMimeTypeFromPath(originalPath));

        var cachedPath = cache.GetCachedFilePath(relativePath, resizeOptions, sourceSignature, resolvedOutputFormat);

        await using var lockHandle = await _locker.LockAsync(cachedPath, ct).ConfigureAwait(false);

        if (await cache.ExistsAsync(cachedPath, ct).ConfigureAwait(false))
        {
            LogCacheHit(logger, cachedPath);
            var fi = new FileInfo(cachedPath);
            var meta = await cache.TryReadMetadataAsync(cachedPath, ct).ConfigureAwait(false);

            var hitW = meta?.Width ?? 0;
            var hitH = meta?.Height ?? 0;
            var hitCt = meta?.ContentType ?? FormatUtilities.GetMimeTypeFromPath(cachedPath);

            // If metadata sidecar is absent (e.g., upgraded cache), probe the cached header once.
            if (meta is null && fi.Exists && fi.Length > 0)
            {
                try
                {
                    await using var cachedStream = File.OpenRead(cachedPath);
                    var probed = await codec.ProbeAsync(cachedStream, ct).ConfigureAwait(false);
                    hitW = probed.Width;
                    hitH = probed.Height;
                    hitCt = probed.ContentType;
                }
                catch (InvalidOperationException)
                {
                    // Fall back to path-derived content type if header probe fails.
                }
            }

            return new ResizeResult(
                OriginalPath: originalPath,
                CachedPath: cachedPath,
                ContentType: hitCt,
                OutputWidth: hitW,
                OutputHeight: hitH,
                BytesWritten: fi.Length,
                CacheHit: true);
        }

        LogCacheMiss(logger, cachedPath);

        await using var originalStream = File.OpenRead(originalPath);
        var (resizedStream, contentType, outW, outH) = await codec.ResizeAsync(
            originalStream,
            FormatUtilities.GetMimeTypeFromPath(originalPath),
            resizeOptions,
            ct).ConfigureAwait(false);

        long bytesWritten;
        await using (resizedStream)
        {
            bytesWritten = resizedStream.CanSeek ? resizedStream.Length : 0;
            await cache.WriteAtomicallyAsync(
                cachedPath,
                resizedStream,
                new CachedImageMetadata(outW, outH, contentType),
                ct).ConfigureAwait(false);

            if (bytesWritten == 0 && File.Exists(cachedPath))
                bytesWritten = new FileInfo(cachedPath).Length;
        }

        LogResizedAndCached(logger, originalPath, cachedPath, outW, outH, bytesWritten);

        return new ResizeResult(
            OriginalPath: originalPath,
            CachedPath: cachedPath,
            ContentType: contentType,
            OutputWidth: outW,
            OutputHeight: outH,
            BytesWritten: bytesWritten,
            CacheHit: false);
    }

    /// <inheritdoc />
    public IImageCodec GetCodec() => codec;

    /// <inheritdoc />
    public Task<ImageProbeResult> ProbeAsync(Stream original, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        return codec.ProbeAsync(original, ct);
    }

    /// <inheritdoc />
    public Task<(Stream Stream, string ContentType, int Width, int Height)> ResizeToStreamAsync(
        Stream original,
        string? originalContentType,
        ResizeOptions resizeOptions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(resizeOptions);
        return codec.ResizeAsync(original, originalContentType, resizeOptions, ct);
    }

    /// <inheritdoc />
    public async Task<ImageResult> ResizeAsync(
        Stream original,
        string? originalContentType,
        ResizeOptions resizeOptions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(resizeOptions);

        // Buffer non-seekable streams once so Probe + Resize never throw NotSupportedException.
        Stream working = original;
        MemoryStream? buffered = null;
        if (!original.CanSeek)
        {
            buffered = new MemoryStream();
            await original.CopyToAsync(buffered, ct).ConfigureAwait(false);
            buffered.Position = 0;
            working = buffered;
        }

        try
        {
            var startPos = working.Position;
            var probe = await codec.ProbeAsync(working, ct).ConfigureAwait(false);
            working.Position = startPos;

            var (resizedStream, contentType, newWidth, newHeight) = await codec.ResizeAsync(
                working,
                originalContentType ?? probe.ContentType,
                resizeOptions,
                ct).ConfigureAwait(false);

            return new ImageResult(
                stream: resizedStream,
                width: newWidth,
                height: newHeight,
                contentType: contentType,
                fileSize: resizedStream.CanSeek ? resizedStream.Length : 0,
                fileExtension: FormatUtilities.GetExtensionFromMime(contentType),
                format: FormatUtilities.GetFormatNameFromMime(contentType),
                originalWidth: probe.Width,
                originalHeight: probe.Height,
                quality: resizeOptions.Quality,
                isProcessed: true);
        }
        finally
        {
            if (buffered is not null)
                await buffered.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<string> GenerateSourceSignatureAsync(string filePath, CancellationToken ct)
    {
        var fi = new FileInfo(filePath);
        var signature = $"{fi.LastWriteTimeUtc.Ticks}:{fi.Length}";

        if (options.Value.HashOriginalContent)
        {
            await using var stream = File.OpenRead(filePath);
            var hash = await HashingUtilities.HashStreamToHexAsync(stream, ct).ConfigureAwait(false);
            signature += $":{hash}";
        }

        return signature;
    }

    [LoggerMessage(EventId = 2201, Level = LogLevel.Debug, Message = "Cache hit for {Path}")]
    private static partial void LogCacheHit(ILogger logger, string path);

    [LoggerMessage(EventId = 2202, Level = LogLevel.Debug, Message = "Cache miss for {Path}, resizing")]
    private static partial void LogCacheMiss(ILogger logger, string path);

    [LoggerMessage(EventId = 2203, Level = LogLevel.Information, Message = "Resized {Original} -> {Cached} ({Width}x{Height}, {Bytes} bytes)")]
    private static partial void LogResizedAndCached(
        ILogger logger,
        string original,
        string cached,
        int width,
        int height,
        long bytes);
}
