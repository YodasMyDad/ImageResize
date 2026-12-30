using System.Collections.Concurrent;
using ImageResize.Core.Batch;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ImageResize.Sidecar;

/// <summary>
/// Watches configured user folders and automatically resizes newly landed images using the assigned preset.
/// Debounces rapid writes so partial downloads or OneDrive syncs settle before processing.
/// </summary>
internal sealed partial class WatchFolderService(
    SidecarStateStore stateStore,
    BatchImageProcessor processor,
    ILogger<WatchFolderService> logger) : IHostedService, IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ConcurrentDictionary<string, DateTime> _recentlyProcessed = new(StringComparer.OrdinalIgnoreCase);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ReloadWatchers();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        ClearWatchers();
        return Task.CompletedTask;
    }

    public void ReloadWatchers()
    {
        ClearWatchers();
        var settings = stateStore.GetSettings();
        var presets = stateStore.GetPresets().ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

        lock (_gate)
        {
            foreach (var rule in settings.WatchFolders)
            {
                if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.FolderPath) || !Directory.Exists(rule.FolderPath))
                    continue;
                if (!presets.TryGetValue(rule.PresetId, out var preset))
                    continue;

                try
                {
                    var watcher = new FileSystemWatcher(rule.FolderPath)
                    {
                        IncludeSubdirectories = rule.IncludeSubfolders,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                        EnableRaisingEvents = true
                    };

                    watcher.Created += (_, e) => OnFileDetected(e.FullPath, rule, preset);
                    watcher.Renamed += (_, e) => OnFileDetected(e.FullPath, rule, preset);
                    _watchers.Add(watcher);
                    LogWatcherStarted(logger, rule.FolderPath, preset.Name);
                }
                catch (IOException ex)
                {
                    LogWatcherError(logger, rule.FolderPath, ex);
                }
            }
        }
    }

    private void OnFileDetected(string fullPath, WatchFolderRule rule, ResizePreset preset)
    {
        if (!BatchFileHelpers.IsSupportedImage(fullPath))
            return;

        // Ignore files we ourselves just wrote in the output directory.
        if (!string.IsNullOrWhiteSpace(rule.OutputFolder))
        {
            var outFull = Path.GetFullPath(rule.OutputFolder);
            if (Path.GetFullPath(fullPath).StartsWith(outFull, StringComparison.OrdinalIgnoreCase))
                return;
        }

        var now = DateTime.UtcNow;
        if (_recentlyProcessed.TryGetValue(fullPath, out var last) && now - last < TimeSpan.FromSeconds(5))
            return;

        _recentlyProcessed[fullPath] = now;

        _ = Task.Run(async () =>
        {
            await Task.Delay(700).ConfigureAwait(false);
            if (!File.Exists(fullPath))
                return;

            var outputFolder = string.IsNullOrWhiteSpace(rule.OutputFolder)
                ? Path.Combine(rule.FolderPath, "resized")
                : rule.OutputFolder;

            var request = new BatchResizeRequest
            {
                InputPaths = [fullPath],
                IncludeSubfolders = false,
                Resize = preset.Resize,
                ScalePercent = preset.ScalePercent,
                MaxMegapixels = preset.MaxMegapixels,
                ResponsiveWidths = preset.ResponsiveWidths,
                FilenameTemplate = preset.FilenameTemplate,
                OutputMode = BatchOutputMode.CustomFolder,
                OutputFolder = outputFolder,
                MirrorFolderStructure = false
            };

            try
            {
                var summary = await processor.ExecuteAsync($"watch-{Guid.NewGuid():N}"[..16], request).ConfigureAwait(false);
                foreach (var outcome in summary.Outcomes)
                {
                    foreach (var outPath in outcome.OutputPaths)
                        _recentlyProcessed[outPath] = DateTime.UtcNow;
                }

                LogWatchProcessed(logger, fullPath, summary.Succeeded);
            }
            catch (Exception ex)
            {
                LogWatcherError(logger, fullPath, ex);
            }
        });
    }

    private void ClearWatchers()
    {
        lock (_gate)
        {
            foreach (var w in _watchers)
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
            }

            _watchers.Clear();
        }
    }

    public void Dispose() => ClearWatchers();

    [LoggerMessage(EventId = 2501, Level = LogLevel.Information, Message = "Watch folder active on {Folder} using preset {Preset}")]
    private static partial void LogWatcherStarted(ILogger logger, string folder, string preset);

    [LoggerMessage(EventId = 2502, Level = LogLevel.Information, Message = "Watch folder resized {Path} (succeeded={Count})")]
    private static partial void LogWatchProcessed(ILogger logger, string path, int count);

    [LoggerMessage(EventId = 2503, Level = LogLevel.Warning, Message = "Watch folder error for {Path}")]
    private static partial void LogWatcherError(ILogger logger, string path, Exception ex);
}
