using ImageResize.Core.Models;

namespace ImageResize.Core.Utilities;

/// <summary>
/// Canonical mappings between <see cref="OutputFormat"/>, MIME types, file extensions, and display names.
/// </summary>
public static class FormatUtilities
{
    /// <summary>Gets the MIME content type for an <see cref="OutputFormat"/>.</summary>
    public static string GetMimeType(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => "image/jpeg",
        OutputFormat.Png => "image/png",
        OutputFormat.Webp => "image/webp",
        OutputFormat.Avif => "image/avif",
        OutputFormat.Bmp => "image/bmp",
        OutputFormat.Gif => "image/gif",
        OutputFormat.Tiff => "image/tiff",
        _ => "application/octet-stream"
    };

    /// <summary>Gets the canonical lowercase file extension (including leading dot) for an <see cref="OutputFormat"/>.</summary>
    public static string GetExtension(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => ".jpg",
        OutputFormat.Png => ".png",
        OutputFormat.Webp => ".webp",
        OutputFormat.Avif => ".avif",
        OutputFormat.Bmp => ".bmp",
        OutputFormat.Gif => ".gif",
        OutputFormat.Tiff => ".tiff",
        _ => ".bin"
    };

    /// <summary>Gets a human-readable format name for an <see cref="OutputFormat"/>.</summary>
    public static string GetFormatName(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => "JPEG",
        OutputFormat.Png => "PNG",
        OutputFormat.Webp => "WebP",
        OutputFormat.Avif => "AVIF",
        OutputFormat.Bmp => "BMP",
        OutputFormat.Gif => "GIF",
        OutputFormat.Tiff => "TIFF",
        _ => "Unknown"
    };

    /// <summary>Gets the canonical file extension for a MIME content type.</summary>
    public static string GetExtensionFromMime(string? contentType) => contentType?.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/avif" => ".avif",
        "image/gif" => ".gif",
        "image/bmp" or "image/x-ms-bmp" => ".bmp",
        "image/tiff" => ".tiff",
        "image/heic" => ".heic",
        "image/heif" => ".heif",
        "image/svg+xml" => ".svg",
        "image/x-icon" or "image/vnd.microsoft.icon" => ".ico",
        _ => ".bin"
    };

    /// <summary>Gets the display format name for a MIME content type.</summary>
    public static string GetFormatNameFromMime(string? contentType) => contentType?.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => "JPEG",
        "image/png" => "PNG",
        "image/webp" => "WebP",
        "image/avif" => "AVIF",
        "image/gif" => "GIF",
        "image/bmp" or "image/x-ms-bmp" => "BMP",
        "image/tiff" => "TIFF",
        "image/heic" => "HEIC",
        "image/heif" => "HEIF",
        "image/svg+xml" => "SVG",
        "image/x-icon" or "image/vnd.microsoft.icon" => "ICO",
        _ => "Unknown"
    };

    /// <summary>Gets the MIME content type from a file path or extension.</summary>
    public static string GetMimeTypeFromPath(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".avif" => "image/avif",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".tif" or ".tiff" => "image/tiff",
            ".heic" => "image/heic",
            ".heif" => "image/heif",
            ".svg" => "image/svg+xml",
            ".ico" => "image/x-icon",
            _ => "application/octet-stream"
        };
    }

    /// <summary>Parses a format query/CLI string (such as <c>webp</c>, <c>jpg</c>, <c>png</c>) into an <see cref="OutputFormat"/>.</summary>
    public static bool TryParseOutputFormat(string? value, out OutputFormat format)
    {
        switch (value?.Trim().TrimStart('.').ToLowerInvariant())
        {
            case "original" or "keep" or "keeporiginal" or "auto":
                format = OutputFormat.KeepOriginal;
                return true;
            case "jpg" or "jpeg":
                format = OutputFormat.Jpeg;
                return true;
            case "png":
                format = OutputFormat.Png;
                return true;
            case "webp":
                format = OutputFormat.Webp;
                return true;
            case "avif":
                format = OutputFormat.Avif;
                return true;
            case "bmp":
                format = OutputFormat.Bmp;
                return true;
            case "gif":
                format = OutputFormat.Gif;
                return true;
            case "tif" or "tiff":
                format = OutputFormat.Tiff;
                return true;
            default:
                format = OutputFormat.KeepOriginal;
                return false;
        }
    }

    /// <summary>Resolves <see cref="OutputFormat"/> from a MIME content type.</summary>
    public static OutputFormat FromMimeType(string? contentType) => contentType?.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => OutputFormat.Jpeg,
        "image/png" => OutputFormat.Png,
        "image/webp" => OutputFormat.Webp,
        "image/avif" => OutputFormat.Avif,
        "image/bmp" or "image/x-ms-bmp" => OutputFormat.Bmp,
        "image/gif" => OutputFormat.Gif,
        "image/tiff" => OutputFormat.Tiff,
        _ => OutputFormat.KeepOriginal
    };

    /// <summary>Returns <c>true</c> if the format does not support an alpha channel and requires matte flattening.</summary>
    public static bool IsOpaqueFormat(OutputFormat format)
        => format is OutputFormat.Jpeg;

    /// <summary>Returns <c>true</c> if the format supports a lossy quality slider (1–100).</summary>
    public static bool SupportsLossyQuality(OutputFormat format)
        => format is OutputFormat.Jpeg or OutputFormat.Webp or OutputFormat.Avif;
}
