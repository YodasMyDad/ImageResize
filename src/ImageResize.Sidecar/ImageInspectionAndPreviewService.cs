using System.Collections.Concurrent;
using System.Diagnostics;
using ImageResize.Core.Batch;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;

namespace ImageResize.Sidecar;

internal sealed record InspectedImageDto(
    string Id,
    string Path,
    string FileName,
    string Directory,
    long FileSize,
    int Width,
    int Height,
    int RawWidth,
    int RawHeight,
    int ExifOrientation,
    string Format,
    string ContentType,
    bool HasAlpha,
    int FrameCount,
    DateTime LastModifiedUtc,
    string? Error);

internal sealed record PreviewRequestDto(
    string Path,
    ResizeOptions Resize,
    int? ScalePercent = null,
    double? MaxMegapixels = null);

internal sealed record PreviewResponseDto(
    string DataUrl,
    string ContentType,
    string Format,
    int OriginalWidth,
    int OriginalHeight,
    int OutputWidth,
    int OutputHeight,
    long OriginalBytes,
    long OutputBytes,
    long SavedBytes,
    double SavedPercent,
    long ElapsedMs);

internal sealed class ImageInspectionAndPreviewService(IImageResizerService resizerService)
{
    // Bounded in-memory thumbnail cache keyed by path|mtime|size|thumbSize.
    private readonly ConcurrentDictionary<string, byte[]> _thumbnailCache = new(StringComparer.Ordinal);
    private const int MaxCachedThumbnails = 256;

    public async Task<IReadOnlyList<InspectedImageDto>> InspectAsync(
        IReadOnlyList<string> inputPaths,
        bool includeSubfolders,
        CancellationToken ct)
    {
        var discovered = BatchFileHelpers.DiscoverImages(inputPaths, includeSubfolders);
        var results = new InspectedImageDto[discovered.Count];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, discovered.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8), CancellationToken = ct },
            async (idx, cancel) =>
            {
                var (path, _) = discovered[idx];
                results[idx] = await InspectSingleAsync(path, cancel).ConfigureAwait(false);
            }).ConfigureAwait(false);

        return results;
    }

    public async Task<InspectedImageDto> InspectSingleAsync(string path, CancellationToken ct)
    {
        var full = Path.GetFullPath(path);
        var id = HashingUtilities.HashStringToHex(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? full.ToLowerInvariant() : full)[..16];

        try
        {
            var fi = new FileInfo(full);
            if (!fi.Exists)
            {
                return new InspectedImageDto(
                    id, full, Path.GetFileName(full), Path.GetDirectoryName(full) ?? string.Empty,
                    0, 0, 0, 0, 0, 1, "Unknown", "application/octet-stream", false, 0, DateTime.MinValue,
                    "File not found.");
            }

            await using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 32768, useAsync: true);
            var probe = await resizerService.ProbeAsync(fs, ct).ConfigureAwait(false);

            return new InspectedImageDto(
                id,
                full,
                fi.Name,
                fi.DirectoryName ?? string.Empty,
                fi.Length,
                probe.Width,
                probe.Height,
                probe.RawWidth,
                probe.RawHeight,
                probe.ExifOrientation,
                probe.Format,
                probe.ContentType,
                probe.HasAlpha,
                probe.FrameCount,
                fi.LastWriteTimeUtc,
                Error: null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new InspectedImageDto(
                id, full, Path.GetFileName(full), Path.GetDirectoryName(full) ?? string.Empty,
                0, 0, 0, 0, 0, 1, "Unknown", "application/octet-stream", false, 0, DateTime.UtcNow,
                ex.Message);
        }
    }

    public async Task<(byte[] Bytes, string ContentType)> GetThumbnailAsync(
        string path,
        int maxDimension,
        CancellationToken ct)
    {
        var full = Path.GetFullPath(path);
        var fi = new FileInfo(full);
        if (!fi.Exists)
            throw new FileNotFoundException("Image not found.", full);

        var clampedSize = Math.Clamp(maxDimension, 64, 1600);
        var cacheKey = $"{full}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}|{clampedSize}";
        if (_thumbnailCache.TryGetValue(cacheKey, out var cached))
            return (cached, "image/webp");

        await using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, useAsync: true);
        using var resized = await resizerService.ResizeAsync(
            fs,
            FormatUtilities.GetMimeTypeFromPath(full),
            new ResizeOptions(
                Width: clampedSize,
                Height: clampedSize,
                Quality: 80,
                Mode: ResizeMode.Fit,
                OutputFormat: OutputFormat.Webp,
                AllowUpscale: false,
                AutoOrient: true,
                ConvertToSrgb: true),
            ct).ConfigureAwait(false);

        using var ms = new MemoryStream();
        resized.Stream.Position = 0;
        await resized.Stream.CopyToAsync(ms, ct).ConfigureAwait(false);
        var bytes = ms.ToArray();

        if (_thumbnailCache.Count >= MaxCachedThumbnails)
            _thumbnailCache.Clear();

        _thumbnailCache[cacheKey] = bytes;
        return (bytes, "image/webp");
    }

    public async Task<PreviewResponseDto> RenderPreviewAsync(PreviewRequestDto req, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var full = Path.GetFullPath(req.Path);
        var fi = new FileInfo(full);
        if (!fi.Exists)
            throw new FileNotFoundException("Image not found.", full);

        await using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
        var probe = await resizerService.ProbeAsync(fs, ct).ConfigureAwait(false);
        fs.Position = 0;

        var effectiveOptions = req.Resize;
        if (req.ScalePercent is { } pct and > 0)
        {
            var scale = pct / 100.0;
            effectiveOptions = effectiveOptions with
            {
                Width = Math.Max(1, (int)Math.Round(probe.Width * scale)),
                Height = Math.Max(1, (int)Math.Round(probe.Height * scale)),
                Mode = ResizeMode.Fit,
                AllowUpscale = effectiveOptions.AllowUpscale ?? (pct > 100)
            };
        }
        else if (req.MaxMegapixels is { } maxMp and > 0)
        {
            var (w, h) = ResizeMath.CalculatePixelBudgetSize(probe.Width, probe.Height, Math.Max(1L, (long)Math.Round(maxMp * 1_000_000.0)));
            effectiveOptions = effectiveOptions with { Width = w, Height = h, Mode = ResizeMode.Fit, AllowUpscale = false };
        }

        using var actualResized = await resizerService.ResizeAsync(fs, probe.ContentType, effectiveOptions, ct).ConfigureAwait(false);
        var actualBytes = actualResized.FileSize;

        // If the encoded format isn't browser-renderable (e.g., TIFF), transcode a display copy to WebP
        // while still reporting the exact byte size of the true encoded output!
        byte[] displayBytes;
        string displayMime;
        if (actualResized.ContentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif" or "image/avif" or "image/bmp")
        {
            using var ms = new MemoryStream();
            actualResized.Stream.Position = 0;
            await actualResized.Stream.CopyToAsync(ms, ct).ConfigureAwait(false);
            displayBytes = ms.ToArray();
            displayMime = actualResized.ContentType;
        }
        else
        {
            actualResized.Stream.Position = 0;
            using var webCopy = await resizerService.ResizeAsync(
                actualResized.Stream,
                actualResized.ContentType,
                new ResizeOptions(OutputFormat: OutputFormat.Webp, Quality: 90, AutoOrient: false),
                ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            webCopy.Stream.Position = 0;
            await webCopy.Stream.CopyToAsync(ms, ct).ConfigureAwait(false);
            displayBytes = ms.ToArray();
            displayMime = "image/webp";
        }

        sw.Stop();
        var savedBytes = fi.Length - actualBytes;
        var savedPct = fi.Length > 0 ? Math.Round((double)savedBytes / fi.Length * 100.0, 1) : 0.0;

        return new PreviewResponseDto(
            DataUrl: $"data:{displayMime};base64,{Convert.ToBase64String(displayBytes)}",
            ContentType: actualResized.ContentType,
            Format: actualResized.Format,
            OriginalWidth: probe.Width,
            OriginalHeight: probe.Height,
            OutputWidth: actualResized.Width,
            OutputHeight: actualResized.Height,
            OriginalBytes: fi.Length,
            OutputBytes: actualBytes,
            SavedBytes: savedBytes,
            SavedPercent: savedPct,
            ElapsedMs: sw.ElapsedMilliseconds);
    }
}
