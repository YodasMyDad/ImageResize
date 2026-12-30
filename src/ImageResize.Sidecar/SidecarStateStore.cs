using System.Text.Json;
using System.Text.Json.Serialization;
using ImageResize.Core.Batch;
using ImageResize.Core.Models;

namespace ImageResize.Sidecar;

internal sealed record WatchFolderRule(
    string Id,
    string FolderPath,
    string PresetId,
    string? OutputFolder,
    bool Enabled,
    bool IncludeSubfolders);

internal sealed record SidecarSettings
{
    public int SchemaVersion { get; init; } = 2;
    public string Theme { get; init; } = "system";
    public string DefaultPresetId { get; init; } = "half-size";
    public bool AutoCloseOnSuccess { get; init; }
    public bool CheckUpdatesAutomatically { get; init; } = true;
    public int MaxParallelism { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
    public bool PreserveTimestamps { get; init; } = true;
    public bool KeepInTrayForWatchFolders { get; init; } = true;
    public List<WatchFolderRule> WatchFolders { get; init; } = [];
}

internal sealed class SidecarStateStore
{
    public static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static readonly JsonSerializerOptions CompactJsonOpts = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly Lock _gate = new();
    private readonly string _presetsPath;
    private readonly string _settingsPath;

    public string StateDir { get; }
    public string UndoDir { get; }
    public string ClipboardDir { get; }

    public SidecarStateStore(string stateDir)
    {
        StateDir = Path.GetFullPath(stateDir);
        Directory.CreateDirectory(StateDir);
        UndoDir = Path.Combine(StateDir, "undo");
        ClipboardDir = Path.Combine(StateDir, "clipboard");
        Directory.CreateDirectory(UndoDir);
        Directory.CreateDirectory(ClipboardDir);
        _presetsPath = Path.Combine(StateDir, "presets.json");
        _settingsPath = Path.Combine(StateDir, "settings.json");

        CleanupOldTempFolders();
    }

    public IReadOnlyList<ResizePreset> GetPresets()
    {
        lock (_gate)
        {
            var custom = ReadJsonOrDefault<List<ResizePreset>>(_presetsPath) ?? [];
            var byId = new Dictionary<string, ResizePreset>(StringComparer.OrdinalIgnoreCase);
            foreach (var builtIn in BuiltInPresets.All)
                byId[builtIn.Id] = builtIn;
            foreach (var userPreset in custom)
                byId[userPreset.Id] = userPreset with { BuiltIn = BuiltInPresets.All.Any(b => b.Id == userPreset.Id) };
            return [.. byId.Values];
        }
    }

    public ResizePreset UpsertPreset(ResizePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (string.IsNullOrWhiteSpace(preset.Id) || string.IsNullOrWhiteSpace(preset.Name))
            throw new ArgumentException("Preset id and name are required.");

        lock (_gate)
        {
            var custom = ReadJsonOrDefault<List<ResizePreset>>(_presetsPath) ?? [];
            var isBuiltIn = BuiltInPresets.All.Any(b => string.Equals(b.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
            var normalized = preset with { BuiltIn = isBuiltIn };
            custom.RemoveAll(p => string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
            custom.Add(normalized);
            WriteJsonAtomic(_presetsPath, custom);
            return normalized;
        }
    }

    public bool DeletePreset(string id)
    {
        if (BuiltInPresets.All.Any(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase)))
            return false;

        lock (_gate)
        {
            var custom = ReadJsonOrDefault<List<ResizePreset>>(_presetsPath) ?? [];
            var removed = custom.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
                WriteJsonAtomic(_presetsPath, custom);
            return removed;
        }
    }

    public SidecarSettings GetSettings()
    {
        lock (_gate)
        {
            var loaded = ReadJsonOrDefault<SidecarSettings>(_settingsPath);
            if (loaded is null)
                return new SidecarSettings();

            if (loaded.SchemaVersion < 2 && string.Equals(loaded.DefaultPresetId, "web-hero", StringComparison.OrdinalIgnoreCase))
            {
                var migrated = loaded with { SchemaVersion = 2, DefaultPresetId = "half-size" };
                WriteJsonAtomic(_settingsPath, migrated);
                return migrated;
            }

            return loaded;
        }
    }

    public SidecarSettings SaveSettings(SidecarSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings with
        {
            MaxParallelism = Math.Clamp(settings.MaxParallelism, 1, 16)
        };
        lock (_gate)
        {
            WriteJsonAtomic(_settingsPath, normalized);
            return normalized;
        }
    }

    private void CleanupOldTempFolders()
    {
        var cutoff = DateTime.UtcNow.AddDays(-3);
        foreach (var root in new[] { UndoDir, ClipboardDir })
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                        Directory.Delete(dir, recursive: true);
                }

                foreach (var file in Directory.EnumerateFiles(root))
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static T? ReadJsonOrDefault<T>(string path)
    {
        if (!File.Exists(path))
            return default;
        try
        {
            var text = File.ReadAllText(path);
            return JsonSerializer.Deserialize<T>(text, JsonOpts);
        }
        catch (IOException) { return default; }
        catch (JsonException) { return default; }
    }

    private static void WriteJsonAtomic<T>(string path, T value)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(value, JsonOpts);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }
}
