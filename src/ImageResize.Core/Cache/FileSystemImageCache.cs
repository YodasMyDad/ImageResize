using System.Globalization;
using System.Text.Json;
using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageResize.Core.Cache;

/// <summary>
/// File-system-backed image derivative cache with XxHash128 sharding, unique atomic writes,
/// persisted derivative dimensions, and non-blocking throttled size-budget enforcement.
/// </summary>
public sealed partial class FileSystemImageCache(
    IOptions<ImageResizeOptions> options,
    ILogger<FileSystemImageCache> logger) : IImageCache, IDisposable
{
    private const string TempSuffix = ".tmp";
    private const string MetaSuffix = ".meta";
    private static readonly TimeSpan SweepMinInterval = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _sweepGate = new(1, 1);
    private long _lastSweepUtcTicks;

    /// <inheritdoc />
    public string GetCachedFilePath(
        string relPath,
        ResizeOptions resizeOptions,
        string sourceSignature,
        OutputFormat resolvedOutputFormat = OutputFormat.KeepOriginal)
    {
        ArgumentNullException.ThrowIfNull(relPath);
        ArgumentNullException.ThrowIfNull(resizeOptions);
        ArgumentNullException.ThrowIfNull(sourceSignature);

        var cacheKey = GenerateCacheKey(relPath, resizeOptions, sourceSignature, resolvedOutputFormat);
        var shardedPath = GetShardedPath(cacheKey);
        var extension = resolvedOutputFormat != OutputFormat.KeepOriginal
            ? FormatUtilities.GetExtension(resolvedOutputFormat)
            : Path.GetExtension(relPath).ToLowerInvariant();

        if (string.IsNullOrEmpty(extension))
            extension = ".bin";

        return Path.Combine(options.Value.CacheRoot, shardedPath + extension);
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string cachedPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cachedPath);
        var exists = File.Exists(cachedPath);
        LogCacheExists(logger, cachedPath, exists);
        return Task.FromResult(exists);
    }

    /// <inheritdoc />
    public Task<Stream> OpenReadAsync(string cachedPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cachedPath);
        return Task.FromResult<Stream>(File.OpenRead(cachedPath));
    }

    /// <inheritdoc />
    public async Task<CachedImageMetadata?> TryReadMetadataAsync(string cachedPath, CancellationToken ct = default)
    {
        var metaPath = cachedPath + MetaSuffix;
        if (!File.Exists(metaPath))
            return null;

        try
        {
            await using var fs = File.OpenRead(metaPath);
            return await JsonSerializer.DeserializeAsync<CachedImageMetadata>(fs, cancellationToken: ct)
                .ConfigureAwait(false);
        }
        catch (IOException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task WriteAtomicallyAsync(
        string cachedPath,
        Stream data,
        CachedImageMetadata? metadata = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cachedPath);
        ArgumentNullException.ThrowIfNull(data);

        var directory = Path.GetDirectoryName(cachedPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        // Unique temp path guarantees concurrent writers never collide on a shared .tmp file.
        var tempPath = $"{cachedPath}.{Guid.NewGuid():N}{TempSuffix}";
        long bytesWritten = 0;

        try
        {
            await using (var tempFile = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                if (data.CanSeek)
                    data.Position = 0;

                await data.CopyToAsync(tempFile, ct).ConfigureAwait(false);
                await tempFile.FlushAsync(ct).ConfigureAwait(false);
                bytesWritten = tempFile.Length;
            }

            File.Move(tempPath, cachedPath, overwrite: true);

            if (metadata is not null)
                await WriteMetadataAtomicallyAsync(cachedPath + MetaSuffix, metadata, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            throw;
        }
        catch (IOException ex)
        {
            LogWriteIoFailure(logger, cachedPath, ex);
            TryDeleteFile(tempPath);
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogWriteAccessDenied(logger, cachedPath, ex);
            TryDeleteFile(tempPath);
            throw;
        }

        LogCacheWritten(logger, cachedPath, bytesWritten);
        TriggerBackgroundSizeEnforcement();
    }

    /// <summary>
    /// Sweeps orphaned <c>.tmp</c> files older than 1 hour unconditionally and prunes cache entries
    /// down to configured <see cref="ImageResizeOptions.CacheOptions.MaxCacheBytes"/> /
    /// <see cref="ImageResizeOptions.CacheOptions.MaxAge"/> when <c>PruneOnStartup</c> is enabled.
    /// </summary>
    public void PruneCacheOnStartup()
    {
        SweepOrphanedTempFiles();

        var cacheOpts = options.Value.Cache;
        if (!cacheOpts.PruneOnStartup)
            return;

        var root = options.Value.CacheRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return;

        EnforceRetentionAndSizeLimit(cacheOpts.MaxCacheBytes, cacheOpts.MaxAge);
    }

    /// <summary>
    /// Enforces <see cref="ImageResizeOptions.CacheOptions.MaxCacheBytes"/> and
    /// <see cref="ImageResizeOptions.CacheOptions.MaxAge"/> synchronously (used by startup pruning and tests).
    /// </summary>
    internal int EnforceRetentionAndSizeLimit(long maxCacheBytes, TimeSpan? maxAge)
    {
        var root = options.Value.CacheRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return 0;

        if (maxCacheBytes <= 0 && maxAge is null)
            return 0;

        var deleted = 0;
        try
        {
            var entries = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase) &&
                            !f.EndsWith(MetaSuffix, StringComparison.OrdinalIgnoreCase))
                .Select(f =>
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        return (Exists: fi.Exists, Path: fi.FullName, Length: fi.Length, ModifiedUtc: fi.LastWriteTimeUtc);
                    }
                    catch (IOException)
                    {
                        return (Exists: false, Path: f, Length: 0L, ModifiedUtc: DateTime.MaxValue);
                    }
                })
                .Where(e => e.Exists)
                .OrderBy(e => e.ModifiedUtc)
                .ToList();

            var nowUtc = DateTime.UtcNow;
            var remaining = new List<(string Path, long Length)>(entries.Count);
            long totalBytes = 0;

            foreach (var entry in entries)
            {
                if (maxAge is { } age && nowUtc - entry.ModifiedUtc > age)
                {
                    if (DeleteCacheEntry(entry.Path))
                        deleted++;
                }
                else
                {
                    remaining.Add((entry.Path, entry.Length));
                    totalBytes += entry.Length;
                }
            }

            if (maxCacheBytes > 0 && totalBytes > maxCacheBytes)
            {
                foreach (var entry in remaining)
                {
                    if (totalBytes <= maxCacheBytes)
                        break;

                    if (DeleteCacheEntry(entry.Path))
                    {
                        totalBytes -= entry.Length;
                        deleted++;
                    }
                }
            }

            if (deleted > 0)
                LogPrunedCount(logger, deleted);
        }
        catch (IOException ex)
        {
            LogPruneFailed(logger, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogPruneFailed(logger, ex);
        }

        return deleted;
    }

    private void TriggerBackgroundSizeEnforcement()
    {
        var maxBytes = options.Value.Cache.MaxCacheBytes;
        if (maxBytes <= 0)
            return;

        var nowTicks = DateTime.UtcNow.Ticks;
        var prevTicks = Volatile.Read(ref _lastSweepUtcTicks);
        if (nowTicks - prevTicks < SweepMinInterval.Ticks)
            return;

        if (Interlocked.CompareExchange(ref _lastSweepUtcTicks, nowTicks, prevTicks) != prevTicks)
            return;

        _ = Task.Run(() =>
        {
            if (!_sweepGate.Wait(0))
                return;
            try
            {
                EnforceRetentionAndSizeLimit(maxBytes, options.Value.Cache.MaxAge);
            }
            finally
            {
                _sweepGate.Release();
            }
        });
    }

    private static async Task WriteMetadataAtomicallyAsync(string metaPath, CachedImageMetadata metadata, CancellationToken ct)
    {
        var tempMeta = $"{metaPath}.{Guid.NewGuid():N}{TempSuffix}";
        try
        {
            await using (var fs = new FileStream(tempMeta, FileMode.CreateNew, FileAccess.Write, FileShare.None, 512, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(fs, metadata, cancellationToken: ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(tempMeta, metaPath, overwrite: true);
        }
        catch (IOException)
        {
            TryDeleteFile(tempMeta);
        }
        catch (UnauthorizedAccessException)
        {
            TryDeleteFile(tempMeta);
        }
    }

    private bool DeleteCacheEntry(string filePath)
    {
        try
        {
            File.Delete(filePath);
            TryDeleteFile(filePath + MetaSuffix);
            return true;
        }
        catch (IOException ex)
        {
            LogDeleteWarning(logger, filePath, ex);
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogDeleteWarning(logger, filePath, ex);
            return false;
        }
    }

    private void SweepOrphanedTempFiles()
    {
        var root = options.Value.CacheRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return;

        var threshold = DateTime.UtcNow.AddHours(-1);
        try
        {
            foreach (var tmp in Directory.EnumerateFiles(root, "*" + TempSuffix, SearchOption.AllDirectories))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(tmp) < threshold)
                        File.Delete(tmp);
                }
                catch (IOException) { /* best effort */ }
                catch (UnauthorizedAccessException) { /* best effort */ }
            }
        }
        catch (IOException ex)
        {
            LogTempSweepError(logger, root, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogTempSweepError(logger, root, ex);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    private string GenerateCacheKey(
        string relPath,
        ResizeOptions resizeOptions,
        string sourceSignature,
        OutputFormat resolvedOutputFormat)
    {
        // Pure relative normalization — never depends on Environment.CurrentDirectory.
        var normalizedPath = relPath
            .Replace('\\', '/')
            .Trim('/')
            .ToLowerInvariant();

        var opts = options.Value;
        var allowUpscale = resizeOptions.AllowUpscale ?? opts.AllowUpscale;
        var quality = resizeOptions.Quality ?? opts.DefaultQuality;
        var pngLevel = resizeOptions.PngCompressionLevel ?? opts.PngCompressionLevel;

        var optionsPart = string.Create(
            CultureInfo.InvariantCulture,
            $"w={resizeOptions.Width ?? 0},h={resizeOptions.Height ?? 0},q={quality},m={(int)resizeOptions.Mode},a={(int)resizeOptions.Anchor},f={(int)resolvedOutputFormat},up={allowUpscale},bg={resizeOptions.BackgroundColor ?? ""},or={resizeOptions.AutoOrient},mp={(int)resizeOptions.MetadataPolicy},srgb={resizeOptions.ConvertToSrgb},ll={resizeOptions.Lossless},png={pngLevel},mb={resizeOptions.MaxOutputBytes ?? 0},sh={resizeOptions.SharpenAmount:F2},rot={resizeOptions.RotationDegrees},fh={resizeOptions.FlipHorizontal},fv={resizeOptions.FlipVertical}");

        return HashingUtilities.HashStringToHex($"{normalizedPath}|{optionsPart}|{sourceSignature}");
    }

    private string GetShardedPath(string cacheKey)
    {
        var shardingLevels = options.Value.Cache.FolderSharding;
        if (shardingLevels <= 0)
            return cacheKey;

        var charsNeeded = shardingLevels * 2;
        if (cacheKey.Length <= charsNeeded)
            return cacheKey;

        var parts = new string[shardingLevels + 1];
        for (var i = 0; i < shardingLevels; i++)
            parts[i] = cacheKey.Substring(i * 2, 2);

        parts[shardingLevels] = cacheKey[charsNeeded..];
        return Path.Combine(parts);
    }

    /// <inheritdoc />
    public void Dispose() => _sweepGate.Dispose();

    [LoggerMessage(EventId = 2101, Level = LogLevel.Debug, Message = "Cache file {Path} exists: {Exists}")]
    private static partial void LogCacheExists(ILogger logger, string path, bool exists);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Debug, Message = "Atomically wrote cache file {Path} ({Size} bytes)")]
    private static partial void LogCacheWritten(ILogger logger, string path, long size);

    [LoggerMessage(EventId = 2103, Level = LogLevel.Warning, Message = "I/O failure writing cache file {Path}")]
    private static partial void LogWriteIoFailure(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 2104, Level = LogLevel.Error, Message = "Permission denied writing cache file {Path}")]
    private static partial void LogWriteAccessDenied(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 2105, Level = LogLevel.Information, Message = "Pruned {Count} cache entries")]
    private static partial void LogPrunedCount(ILogger logger, int count);

    [LoggerMessage(EventId = 2106, Level = LogLevel.Warning, Message = "Failed deleting cache file {Path}")]
    private static partial void LogDeleteWarning(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 2107, Level = LogLevel.Error, Message = "Cache pruning failed")]
    private static partial void LogPruneFailed(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 2108, Level = LogLevel.Debug, Message = "Orphaned temp-file sweep failed under {Root}")]
    private static partial void LogTempSweepError(ILogger logger, string root, Exception ex);
}
