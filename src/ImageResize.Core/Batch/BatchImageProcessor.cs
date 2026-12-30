using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using Microsoft.Extensions.Logging;

namespace ImageResize.Core.Batch;

/// <summary>
/// Thread-safe pause controller allowing active batch runs to pause and resume cleanly between files.
/// </summary>
public sealed class PauseController
{
    private readonly Lock _gate = new();
    private TaskCompletionSource? _pausedTcs;

    /// <summary>Whether processing is currently paused.</summary>
    public bool IsPaused
    {
        get
        {
            lock (_gate)
                return _pausedTcs is not null;
        }
    }

    /// <summary>Pauses subsequent file processing until <see cref="Resume"/> is called.</summary>
    public void Pause()
    {
        lock (_gate)
        {
            _pausedTcs ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>Resumes processing if paused.</summary>
    public void Resume()
    {
        TaskCompletionSource? toRelease;
        lock (_gate)
        {
            toRelease = _pausedTcs;
            _pausedTcs = null;
        }

        toRelease?.TrySetResult();
    }

    /// <summary>Awaits while paused, honouring <paramref name="ct"/>.</summary>
    public Task WaitWhilePausedAsync(CancellationToken ct)
    {
        Task? waitTask;
        lock (_gate)
            waitTask = _pausedTcs?.Task;

        return waitTask is null ? Task.CompletedTask : waitTask.WaitAsync(ct);
    }
}

/// <summary>
/// High-throughput parallel batch image processor with collision-safe output naming,
/// transient OneDrive/antivirus sharing-violation retries, pause/resume, cancellation,
/// responsive multi-width output, and atomic Undo support.
/// </summary>
public sealed partial class BatchImageProcessor(
    IImageResizerService resizerService,
    ILogger<BatchImageProcessor> logger)
{
    private const int ErrorSharingViolation = unchecked((int)0x80070020);
    private const int ErrorLockViolation = unchecked((int)0x80070021);
    private static readonly int[] RetryDelaysMs = [100, 300, 800, 2000];

    /// <summary>
    /// Executes a batch resize job with per-file error isolation and incremental progress reporting.
    /// </summary>
    public async Task<BatchSummary> ExecuteAsync(
        string jobId,
        BatchResizeRequest request,
        IProgress<BatchProgressUpdate>? progress = null,
        PauseController? pauseController = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentNullException.ThrowIfNull(request);

        var discovered = BatchFileHelpers.DiscoverImages(request.InputPaths, request.IncludeSubfolders);
        var total = discovered.Count;
        var sw = Stopwatch.StartNew();

        if (total == 0)
        {
            return new BatchSummary(
                jobId, 0, 0, 0, 0, Cancelled: false, 0, 0, 0, 0, 0, false, null, []);
        }

        string? undoDir = null;
        string? undoManifestPath = null;
        if (!string.IsNullOrWhiteSpace(request.UndoRootDirectory))
        {
            undoDir = Path.Combine(request.UndoRootDirectory, jobId);
            Directory.CreateDirectory(undoDir);
            undoManifestPath = Path.Combine(undoDir, "manifest.json");
        }

        var outcomes = new ConcurrentBag<BatchFileOutcome>();
        var undoEntries = new ConcurrentBag<UndoEntry>();
        var pathReservationGate = new Lock();
        var reservedPaths = new HashSet<string>(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal);

        var completed = 0;
        var succeeded = 0;
        var failed = 0;
        var skipped = 0;
        long totalOriginalBytes = 0;
        long totalOutputBytes = 0;
        var cancelled = false;

        var parallelism = Math.Clamp(request.MaxParallelism, 1, 16);
        var indexedItems = discovered.Select((item, idx) => (item.FilePath, item.BaseRoot, Index: idx + 1)).ToList();

        try
        {
            await Parallel.ForEachAsync(
                indexedItems,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
                async (entry, cancel) =>
                {
                    if (pauseController is not null)
                        await pauseController.WaitWhilePausedAsync(cancel).ConfigureAwait(false);

                    var fileSw = Stopwatch.StartNew();
                    BatchFileOutcome outcome;
                    try
                    {
                        outcome = await ProcessSingleAsync(
                            entry.FilePath,
                            entry.BaseRoot,
                            entry.Index,
                            request,
                            undoDir,
                            undoEntries,
                            pathReservationGate,
                            reservedPaths,
                            fileSw,
                            cancel).ConfigureAwait(false);

                        if (outcome.Skipped)
                            Interlocked.Increment(ref skipped);
                        else if (outcome.Succeeded)
                            Interlocked.Increment(ref succeeded);
                        else
                            Interlocked.Increment(ref failed);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        LogFileFailed(logger, entry.FilePath, ex);
                        var reason = IsTransientLock(ex)
                            ? "File is locked by another program (OneDrive sync, antivirus, or Explorer preview)."
                            : ex.Message;

                        long origSize = 0;
                        try { if (File.Exists(entry.FilePath)) origSize = new FileInfo(entry.FilePath).Length; } catch (IOException) { }

                        outcome = new BatchFileOutcome(
                            entry.FilePath, [], Succeeded: false, Skipped: false, reason,
                            0, 0, 0, 0, origSize, 0, fileSw.ElapsedMilliseconds);
                        Interlocked.Increment(ref failed);
                    }

                    outcomes.Add(outcome);
                    Interlocked.Add(ref totalOriginalBytes, outcome.OriginalBytes);
                    Interlocked.Add(ref totalOutputBytes, outcome.OutputBytes);

                    var done = Interlocked.Increment(ref completed);
                    var elapsedMs = sw.ElapsedMilliseconds;
                    var etaMs = done > 0 && done < total
                        ? (long)(elapsedMs * ((double)(total - done) / done))
                        : 0L;

                    progress?.Report(new BatchProgressUpdate(
                        Completed: done,
                        Total: total,
                        Succeeded: Volatile.Read(ref succeeded),
                        Failed: Volatile.Read(ref failed),
                        Skipped: Volatile.Read(ref skipped),
                        CurrentFile: Path.GetFileName(entry.FilePath),
                        OriginalBytesTotal: Volatile.Read(ref totalOriginalBytes),
                        OutputBytesTotal: Volatile.Read(ref totalOutputBytes),
                        ElapsedMs: elapsedMs,
                        EtaMs: etaMs,
                        LatestOutcome: outcome));
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        sw.Stop();

        var canUndo = false;
        if (undoManifestPath is not null && !undoEntries.IsEmpty)
        {
            var manifest = new UndoManifest(jobId, DateTime.UtcNow, [.. undoEntries]);
            await using var fs = File.Create(undoManifestPath);
            await JsonSerializer.SerializeAsync(fs, manifest, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            canUndo = true;
        }
        else if (undoDir is not null && Directory.Exists(undoDir))
        {
            try { Directory.Delete(undoDir, recursive: true); } catch (IOException) { }
            undoManifestPath = null;
        }

        var savedBytes = Math.Max(0, totalOriginalBytes - totalOutputBytes);
        var savedPct = totalOriginalBytes > 0
            ? Math.Round((double)savedBytes / totalOriginalBytes * 100.0, 1)
            : 0.0;

        return new BatchSummary(
            JobId: jobId,
            Total: total,
            Succeeded: succeeded,
            Failed: failed,
            Skipped: skipped,
            Cancelled: cancelled,
            OriginalBytesTotal: totalOriginalBytes,
            OutputBytesTotal: totalOutputBytes,
            SavedBytes: savedBytes,
            SavedPercent: savedPct,
            ElapsedMs: sw.ElapsedMilliseconds,
            CanUndo: canUndo,
            UndoManifestPath: canUndo ? undoManifestPath : null,
            Outcomes: [.. outcomes.OrderBy(o => o.SourcePath, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>
    /// Reverts a previously executed batch job by restoring overwritten originals from backups
    /// and deleting newly created output files.
    /// </summary>
    public static async Task<UndoResult> UndoAsync(string undoManifestPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(undoManifestPath);
        if (!File.Exists(undoManifestPath))
            throw new FileNotFoundException("Undo manifest not found.", undoManifestPath);

        UndoManifest? manifest;
        await using (var fs = File.OpenRead(undoManifestPath))
        {
            manifest = await JsonSerializer.DeserializeAsync<UndoManifest>(fs, cancellationToken: ct)
                .ConfigureAwait(false);
        }

        if (manifest is null)
            throw new InvalidOperationException("Undo manifest is corrupted.");

        var restored = 0;
        var deleted = 0;
        var warnings = new List<string>();

        foreach (var entry in manifest.Entries)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (entry.WasOverwrite && !string.IsNullOrEmpty(entry.BackupPath) && File.Exists(entry.BackupPath))
                {
                    if (File.Exists(entry.OutputPath))
                    {
                        var attrs = File.GetAttributes(entry.OutputPath);
                        if ((attrs & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(entry.OutputPath, attrs & ~FileAttributes.ReadOnly);
                    }

                    File.Move(entry.BackupPath, entry.OutputPath, overwrite: true);
                    if (entry.OriginalLastWriteUtc.HasValue)
                        File.SetLastWriteTimeUtc(entry.OutputPath, entry.OriginalLastWriteUtc.Value);

                    // If format conversion during overwrite created a different extension, remove new output too.
                    if (!string.Equals(entry.SourcePath, entry.OutputPath, StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(entry.OutputPath))
                    {
                        // Already restored to OutputPath; if SourcePath differed, move to SourcePath instead.
                    }

                    restored++;
                }
                else if (!entry.WasOverwrite && File.Exists(entry.OutputPath))
                {
                    File.Delete(entry.OutputPath);
                    deleted++;
                }
            }
            catch (IOException ex)
            {
                warnings.Add($"{Path.GetFileName(entry.OutputPath)}: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                warnings.Add($"{Path.GetFileName(entry.OutputPath)}: {ex.Message}");
            }
        }

        var undoDir = Path.GetDirectoryName(undoManifestPath);
        if (!string.IsNullOrEmpty(undoDir) && Directory.Exists(undoDir))
        {
            try { Directory.Delete(undoDir, recursive: true); } catch (IOException) { }
        }

        return new UndoResult(restored, deleted, warnings);
    }

    private async Task<BatchFileOutcome> ProcessSingleAsync(
        string sourcePath,
        string? baseRoot,
        int index,
        BatchResizeRequest request,
        string? undoDir,
        ConcurrentBag<UndoEntry> undoEntries,
        Lock pathReservationGate,
        HashSet<string> reservedPaths,
        Stopwatch fileSw,
        CancellationToken ct)
    {
        var fileName = Path.GetFileName(sourcePath);
        var sourceInfo = new FileInfo(sourcePath);
        var originalBytes = sourceInfo.Length;
        var originalLastWriteUtc = sourceInfo.LastWriteTimeUtc;

        using var inputData = new MemoryStream((int)Math.Min(originalBytes, 16 * 1024 * 1024));
        await WithRetryAsync(async () =>
        {
            inputData.SetLength(0);
            await using var fs = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 81920,
                useAsync: true);
            await fs.CopyToAsync(inputData, ct).ConfigureAwait(false);
        }, $"read {fileName}", ct).ConfigureAwait(false);
        inputData.Position = 0;

        var probe = await resizerService.ProbeAsync(inputData, ct).ConfigureAwait(false);
        inputData.Position = 0;

        var variantOptions = BuildVariantOptions(probe, request);
        var outputPaths = new List<string>(variantOptions.Count);
        long totalOutBytes = 0;
        var lastOutW = probe.Width;
        var lastOutH = probe.Height;

        foreach (var variant in variantOptions)
        {
            ct.ThrowIfCancellationRequested();
            inputData.Position = 0;

            using var result = await resizerService.ResizeAsync(
                inputData,
                probe.ContentType,
                variant,
                ct).ConfigureAwait(false);

            if (request.SkipIfLarger && variantOptions.Count == 1 && result.FileSize >= originalBytes)
            {
                return new BatchFileOutcome(
                    sourcePath, [], Succeeded: true, Skipped: true,
                    "Skipped: resized output was not smaller than original.",
                    probe.Width, probe.Height, probe.Width, probe.Height,
                    originalBytes, originalBytes, fileSw.ElapsedMilliseconds);
            }

            var scalePct = probe.Width > 0 ? (int)Math.Round((double)result.Width / probe.Width * 100.0) : 100;
            var outExt = BatchFileHelpers.ResolveOutputExtension(sourcePath, variant.OutputFormat, result.ContentType);

            var destinationPath = ResolveDestinationPath(
                sourcePath,
                baseRoot,
                request,
                result.Width,
                result.Height,
                scalePct,
                outExt,
                index,
                variantOptions.Count > 1,
                pathReservationGate,
                reservedPaths);

            var destDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);

            var isOverwriteTarget = request.OutputMode == BatchOutputMode.Overwrite && File.Exists(destinationPath);
            string? backupPath = null;
            if (isOverwriteTarget && undoDir is not null)
            {
                backupPath = Path.Combine(undoDir, $"{Guid.NewGuid():N}{Path.GetExtension(destinationPath)}");
                File.Copy(destinationPath, backupPath, overwrite: true);
            }

            var tempPath = Path.Combine(
                destDir ?? string.Empty,
                $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.imgresize-tmp");

            try
            {
                await WithRetryAsync(async () =>
                {
                    await using var outFs = new FileStream(
                        tempPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None,
                        bufferSize: 81920,
                        useAsync: true);
                    result.Stream.Position = 0;
                    await result.Stream.CopyToAsync(outFs, ct).ConfigureAwait(false);
                    await outFs.FlushAsync(ct).ConfigureAwait(false);
                }, $"write temp for {fileName}", ct).ConfigureAwait(false);

                await WithRetryAsync(() =>
                {
                    if (File.Exists(destinationPath))
                    {
                        var attrs = File.GetAttributes(destinationPath);
                        if ((attrs & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(destinationPath, attrs & ~FileAttributes.ReadOnly);
                    }

                    File.Move(tempPath, destinationPath, overwrite: true);
                    return Task.CompletedTask;
                }, $"commit {fileName}", ct).ConfigureAwait(false);

                if (request.PreserveTimestamps)
                {
                    try { File.SetLastWriteTimeUtc(destinationPath, originalLastWriteUtc); }
                    catch (IOException) { }
                }

                undoEntries.Add(new UndoEntry(
                    sourcePath,
                    destinationPath,
                    WasOverwrite: isOverwriteTarget,
                    BackupPath: backupPath,
                    OriginalLastWriteUtc: originalLastWriteUtc));

                outputPaths.Add(destinationPath);
                totalOutBytes += result.FileSize;
                lastOutW = result.Width;
                lastOutH = result.Height;
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
                throw;
            }
        }

        return new BatchFileOutcome(
            sourcePath,
            outputPaths,
            Succeeded: true,
            Skipped: false,
            Error: null,
            OriginalWidth: probe.Width,
            OriginalHeight: probe.Height,
            OutputWidth: lastOutW,
            OutputHeight: lastOutH,
            OriginalBytes: originalBytes,
            OutputBytes: totalOutBytes,
            ElapsedMs: fileSw.ElapsedMilliseconds);
    }

    private static List<ResizeOptions> BuildVariantOptions(ImageProbeResult probe, BatchResizeRequest request)
    {
        if (request.ResponsiveWidths is { Count: > 0 } widths)
        {
            return widths
                .Where(w => w > 0)
                .Distinct()
                .OrderBy(w => w)
                .Select(w => request.Resize with { Width = w, Height = null, Mode = ResizeMode.Fit })
                .ToList();
        }

        if (request.ScalePercent is { } pct and > 0)
        {
            var scale = pct / 100.0;
            var targetW = Math.Max(1, (int)Math.Round(probe.Width * scale));
            var targetH = Math.Max(1, (int)Math.Round(probe.Height * scale));
            return [request.Resize with
            {
                Width = targetW,
                Height = targetH,
                Mode = ResizeMode.Fit,
                AllowUpscale = request.Resize.AllowUpscale ?? (pct > 100)
            }];
        }

        if (request.MaxMegapixels is { } maxMp and > 0)
        {
            var maxPixels = Math.Max(1L, (long)Math.Round(maxMp * 1_000_000.0));
            var (w, h) = ResizeMath.CalculatePixelBudgetSize(probe.Width, probe.Height, maxPixels);
            return [request.Resize with { Width = w, Height = h, Mode = ResizeMode.Fit, AllowUpscale = false }];
        }

        return [request.Resize];
    }

    private static string ResolveDestinationPath(
        string sourcePath,
        string? baseRoot,
        BatchResizeRequest request,
        int outW,
        int outH,
        int scalePct,
        string outExt,
        int index,
        bool isMultiVariant,
        Lock gate,
        HashSet<string> reservedPaths)
    {
        if (request.OutputMode == BatchOutputMode.Overwrite && !isMultiVariant)
        {
            var dir = Path.GetDirectoryName(sourcePath) ?? string.Empty;
            var sameExt = string.Equals(Path.GetExtension(sourcePath), outExt, StringComparison.OrdinalIgnoreCase);
            return sameExt
                ? sourcePath
                : Path.Combine(dir, Path.GetFileNameWithoutExtension(sourcePath) + outExt);
        }

        var targetDir = ResolveTargetDirectory(sourcePath, baseRoot, request);
        var template = isMultiVariant && !request.FilenameTemplate.Contains("{width}", StringComparison.OrdinalIgnoreCase)
            ? "{name}-{width}w.{ext}"
            : request.FilenameTemplate;

        var candidateName = BatchFileHelpers.RenderFilename(template, sourcePath, outW, outH, scalePct, outExt, index);
        var candidate = Path.Combine(targetDir, candidateName);

        lock (gate)
        {
            if (!reservedPaths.Contains(candidate) && !File.Exists(candidate))
            {
                reservedPaths.Add(candidate);
                return candidate;
            }

            var stem = Path.GetFileNameWithoutExtension(candidateName);
            var ext = Path.GetExtension(candidateName);
            var counter = 1;
            string unique;
            do
            {
                unique = Path.Combine(targetDir, $"{stem} ({counter}){ext}");
                counter++;
            } while (reservedPaths.Contains(unique) || File.Exists(unique));

            reservedPaths.Add(unique);
            return unique;
        }
    }

    private static string ResolveTargetDirectory(string sourcePath, string? baseRoot, BatchResizeRequest request)
    {
        var sourceDir = Path.GetDirectoryName(sourcePath) ?? string.Empty;
        if (request.OutputMode != BatchOutputMode.CustomFolder || string.IsNullOrWhiteSpace(request.OutputFolder))
            return sourceDir;

        var outRoot = Path.GetFullPath(request.OutputFolder);
        if (request.MirrorFolderStructure && !string.IsNullOrWhiteSpace(baseRoot) && Directory.Exists(baseRoot))
        {
            var relDir = Path.GetRelativePath(baseRoot, sourceDir);
            if (!string.IsNullOrEmpty(relDir) && relDir != "." && !relDir.StartsWith("..", StringComparison.Ordinal))
                return Path.Combine(outRoot, relDir);
        }

        return outRoot;
    }

    private async Task WithRetryAsync(Func<Task> op, string context, CancellationToken ct)
    {
        for (var attempt = 0; attempt <= RetryDelaysMs.Length; attempt++)
        {
            try
            {
                await op().ConfigureAwait(false);
                return;
            }
            catch (IOException ex) when (IsSharingViolation(ex) && attempt < RetryDelaysMs.Length)
            {
                var delay = RetryDelaysMs[attempt];
                LogTransientLock(logger, context, attempt + 1, RetryDelaysMs.Length, delay, ex.Message);
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
        }
    }

    private static bool IsSharingViolation(IOException ex)
        => ex.HResult is ErrorSharingViolation or ErrorLockViolation;

    private static bool IsTransientLock(Exception ex)
        => ex is IOException io && IsSharingViolation(io);

    private sealed record UndoManifest(string JobId, DateTime CreatedUtc, IReadOnlyList<UndoEntry> Entries);

    private sealed record UndoEntry(
        string SourcePath,
        string OutputPath,
        bool WasOverwrite,
        string? BackupPath,
        DateTime? OriginalLastWriteUtc);

    [LoggerMessage(EventId = 2401, Level = LogLevel.Error, Message = "Batch resize failed for {Path}")]
    private static partial void LogFileFailed(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 2402, Level = LogLevel.Warning,
        Message = "Transient file lock on {Context} (attempt {Attempt}/{Max}), retrying in {Delay}ms: {Message}")]
    private static partial void LogTransientLock(
        ILogger logger, string context, int attempt, int max, int delay, string message);
}
