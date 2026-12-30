using ImageResize.Core.Models;

namespace ImageResize.Core.Batch;

/// <summary>
/// Controls where resized batch files are written.
/// </summary>
public enum BatchOutputMode
{
    /// <summary>Save beside each original image using <see cref="BatchResizeRequest.FilenameTemplate"/> (non-destructive default).</summary>
    SameFolder = 0,

    /// <summary>Save into <see cref="BatchResizeRequest.OutputFolder"/> (optionally mirroring subfolder layout).</summary>
    CustomFolder = 1,

    /// <summary>Overwrite original files in place (supports Undo when an undo backup directory is configured).</summary>
    Overwrite = 2
}

/// <summary>
/// Parameters for a batch image resizing run.
/// </summary>
public sealed record BatchResizeRequest
{
    /// <summary>Input file paths and/or directory paths to process.</summary>
    public required IReadOnlyList<string> InputPaths { get; init; }

    /// <summary>When <c>true</c>, directory entries in <see cref="InputPaths"/> are scanned recursively.</summary>
    public bool IncludeSubfolders { get; init; } = true;

    /// <summary>Core resize, crop, format, quality, metadata, and transform options.</summary>
    public ResizeOptions Resize { get; init; } = new();

    /// <summary>Optional percentage scale (for example <c>50</c> = 50% of each image's dimensions).</summary>
    public int? ScalePercent { get; init; }

    /// <summary>Optional maximum megapixel budget (for example <c>2.0</c> = 2,000,000 pixels).</summary>
    public double? MaxMegapixels { get; init; }

    /// <summary>Where output files are written. Defaults to <see cref="BatchOutputMode.SameFolder"/>.</summary>
    public BatchOutputMode OutputMode { get; init; } = BatchOutputMode.SameFolder;

    /// <summary>Destination directory when <see cref="OutputMode"/> is <see cref="BatchOutputMode.CustomFolder"/>.</summary>
    public string? OutputFolder { get; init; }

    /// <summary>Whether to preserve relative subfolder structure inside <see cref="OutputFolder"/>.</summary>
    public bool MirrorFolderStructure { get; init; } = true;

    /// <summary>
    /// Output filename template supporting <c>{name}</c>, <c>{width}</c>, <c>{height}</c>,
    /// <c>{scale}</c>, <c>{ext}</c>, <c>{index}</c>, and <c>{date}</c>.
    /// </summary>
    public string FilenameTemplate { get; init; } = "{name}-resized.{ext}";

    /// <summary>When <c>true</c>, keeps the original file untouched if the encoded output is larger in bytes.</summary>
    public bool SkipIfLarger { get; init; }

    /// <summary>When <c>true</c>, preserves the source file's last-write timestamp on the output file.</summary>
    public bool PreserveTimestamps { get; init; } = true;

    /// <summary>Maximum concurrent files to process. Defaults to half of CPU cores (clamped 2–8).</summary>
    public int MaxParallelism { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    /// <summary>Optional list of responsive widths to generate multiple derivatives per source image (for example <c>[400, 800, 1600]</c>).</summary>
    public IReadOnlyList<int>? ResponsiveWidths { get; init; }

    /// <summary>Optional directory where pre-overwrite backups and an undo manifest are stored.</summary>
    public string? UndoRootDirectory { get; init; }
}

/// <summary>
/// Outcome for a single source image in a batch run.
/// </summary>
public sealed record BatchFileOutcome(
    string SourcePath,
    IReadOnlyList<string> OutputPaths,
    bool Succeeded,
    bool Skipped,
    string? Error,
    int OriginalWidth,
    int OriginalHeight,
    int OutputWidth,
    int OutputHeight,
    long OriginalBytes,
    long OutputBytes,
    long ElapsedMs);

/// <summary>
/// Incremental progress report emitted during batch processing.
/// </summary>
public sealed record BatchProgressUpdate(
    int Completed,
    int Total,
    int Succeeded,
    int Failed,
    int Skipped,
    string CurrentFile,
    long OriginalBytesTotal,
    long OutputBytesTotal,
    long ElapsedMs,
    long EtaMs,
    BatchFileOutcome LatestOutcome);

/// <summary>
/// Final summary of a completed or cancelled batch resize job.
/// </summary>
public sealed record BatchSummary(
    string JobId,
    int Total,
    int Succeeded,
    int Failed,
    int Skipped,
    bool Cancelled,
    long OriginalBytesTotal,
    long OutputBytesTotal,
    long SavedBytes,
    double SavedPercent,
    long ElapsedMs,
    bool CanUndo,
    string? UndoManifestPath,
    IReadOnlyList<BatchFileOutcome> Outcomes);

/// <summary>
/// Result of undoing a completed batch run.
/// </summary>
public sealed record UndoResult(
    int RestoredFiles,
    int DeletedFiles,
    IReadOnlyList<string> Warnings);
