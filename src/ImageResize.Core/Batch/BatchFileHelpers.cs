using System.Globalization;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;

namespace ImageResize.Core.Batch;

/// <summary>
/// Discovers supported image files from mixed file and directory paths and renders safe output filenames.
/// </summary>
public static class BatchFileHelpers
{
    /// <summary>Default image file extensions recognized by batch discovery.</summary>
    public static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".avif", ".heic", ".heif",
        ".gif", ".bmp", ".tif", ".tiff", ".ico", ".svg"
    };

    /// <summary>
    /// Expands mixed file and folder paths into deduplicated, normalized image file paths.
    /// </summary>
    public static IReadOnlyList<(string FilePath, string? BaseRoot)> DiscoverImages(
        IEnumerable<string> inputPaths,
        bool includeSubfolders = true)
    {
        ArgumentNullException.ThrowIfNull(inputPaths);

        var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var seen = new HashSet<string>(comparer);
        var results = new List<(string FilePath, string? BaseRoot)>();

        foreach (var raw in inputPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var trimmed = raw.Trim().Trim('"');
            if (trimmed.Length == 0)
                continue;

            string full;
            try
            {
                full = Path.GetFullPath(trimmed);
            }
            catch (ArgumentException) { continue; }
            catch (PathTooLongException) { continue; }
            catch (NotSupportedException) { continue; }

            if (File.Exists(full))
            {
                if (IsSupportedImage(full) && seen.Add(full))
                    results.Add((full, Path.GetDirectoryName(full)));
            }
            else if (Directory.Exists(full))
            {
                var searchOpt = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(full, "*", searchOpt))
                    {
                        if (IsSupportedImage(file) && seen.Add(file))
                            results.Add((file, full));
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        return results;
    }

    /// <summary>Returns <c>true</c> if <paramref name="path"/> has a recognized image extension.</summary>
    public static bool IsSupportedImage(string path)
        => !string.IsNullOrEmpty(path) && SupportedExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Formats a filename template such as <c>{name}-{width}w.{ext}</c> and strips invalid filesystem characters.
    /// </summary>
    public static string RenderFilename(
        string template,
        string sourcePath,
        int outputWidth,
        int outputHeight,
        int scalePercent,
        string outputExtension,
        int index,
        DateTime? utcNow = null)
    {
        var stem = Path.GetFileNameWithoutExtension(sourcePath);
        var cleanExt = outputExtension.TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(cleanExt))
            cleanExt = Path.GetExtension(sourcePath).TrimStart('.').ToLowerInvariant();

        var effectiveTemplate = string.IsNullOrWhiteSpace(template) ? "{name}-resized.{ext}" : template.Trim();
        var now = utcNow ?? DateTime.UtcNow;

        var rendered = effectiveTemplate
            .Replace("{name}", stem, StringComparison.OrdinalIgnoreCase)
            .Replace("{width}", outputWidth.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{height}", outputHeight.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{scale}", scalePercent.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{ext}", cleanExt, StringComparison.OrdinalIgnoreCase)
            .Replace("{index}", index.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

        if (!effectiveTemplate.Contains("{ext}", StringComparison.OrdinalIgnoreCase) &&
            !rendered.EndsWith("." + cleanExt, StringComparison.OrdinalIgnoreCase))
        {
            rendered += "." + cleanExt;
        }

        var invalid = Path.GetInvalidFileNameChars();
        var chars = rendered.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0)
                chars[i] = '_';
        }

        return new string(chars);
    }

    /// <summary>Determines the expected output file extension for a source file and requested <see cref="OutputFormat"/>.</summary>
    public static string ResolveOutputExtension(string sourcePath, OutputFormat outputFormat, string? resultContentType = null)
    {
        if (outputFormat != OutputFormat.KeepOriginal)
            return FormatUtilities.GetExtension(outputFormat);

        if (!string.IsNullOrWhiteSpace(resultContentType))
        {
            var fromMime = FormatUtilities.GetExtensionFromMime(resultContentType);
            if (fromMime != ".bin")
                return fromMime;
        }

        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        return string.IsNullOrEmpty(ext) ? ".png" : ext;
    }
}
