using ImageResize.Core.Models;

namespace ImageResize.Core.Batch;

/// <summary>
/// Reusable named resize configuration preset.
/// </summary>
public sealed record ResizePreset
{
    /// <summary>Stable preset identifier (kebab-case).</summary>
    public required string Id { get; init; }

    /// <summary>Human-readable display name.</summary>
    public required string Name { get; init; }

    /// <summary>Short plain-language description shown in the UI and CLI.</summary>
    public required string Description { get; init; }

    /// <summary>Whether this preset ships built-in (cannot be permanently deleted).</summary>
    public bool BuiltIn { get; init; }

    /// <summary>Resize mode mode label (<c>fit</c>, <c>percent</c>, <c>crop</c>, <c>pad</c>, <c>targetSize</c>, <c>maxMp</c>).</summary>
    public string SizingKind { get; init; } = "fit";

    /// <summary>Core resize options.</summary>
    public ResizeOptions Resize { get; init; } = new();

    /// <summary>Optional percentage scaling value when <see cref="SizingKind"/> is <c>percent</c>.</summary>
    public int? ScalePercent { get; init; }

    /// <summary>Optional maximum megapixel cap when <see cref="SizingKind"/> is <c>maxMp</c>.</summary>
    public double? MaxMegapixels { get; init; }

    /// <summary>Default filename template for non-destructive output.</summary>
    public string FilenameTemplate { get; init; } = "{name}-resized.{ext}";

    /// <summary>Optional responsive output widths for multi-size web exports.</summary>
    public IReadOnlyList<int>? ResponsiveWidths { get; init; }
}

/// <summary>
/// Built-in enterprise presets shipped with the Desktop App and CLI.
/// </summary>
public static class BuiltInPresets
{
    /// <summary>Returns the canonical set of built-in presets.</summary>
    public static IReadOnlyList<ResizePreset> All { get; } =
    [
        new ResizePreset
        {
            Id = "half-size",
            Name = "50% Half Size",
            Description = "Half width and height, keep original format, lossless quality",
            BuiltIn = true,
            SizingKind = "percent",
            ScalePercent = 50,
            Resize = new ResizeOptions(
                Quality: 95,
                OutputFormat: OutputFormat.KeepOriginal,
                AllowUpscale: false,
                AutoOrient: true,
                Lossless: true),
            FilenameTemplate = "{name}-resized.{ext}"
        },
        new ResizePreset
        {
            Id = "web-hero",
            Name = "Web Optimized",
            Description = "Max 1920px wide, WebP quality 82, strip GPS/EXIF",
            BuiltIn = true,
            SizingKind = "fit",
            Resize = new ResizeOptions(
                Width: 1920,
                Height: null,
                Quality: 82,
                Mode: ResizeMode.Fit,
                OutputFormat: OutputFormat.Webp,
                AllowUpscale: false,
                AutoOrient: true,
                MetadataPolicy: MetadataPolicy.StripPrivateKeepIcc,
                ConvertToSrgb: true),
            FilenameTemplate = "{name}-{width}w.{ext}"
        },
        new ResizePreset
        {
            Id = "email-friendly",
            Name = "Email & Slack",
            Description = "Max 1280px, JPEG quality 80 for fast sharing",
            BuiltIn = true,
            SizingKind = "fit",
            Resize = new ResizeOptions(
                Width: 1280,
                Height: 1280,
                Quality: 80,
                Mode: ResizeMode.Fit,
                OutputFormat: OutputFormat.Jpeg,
                AllowUpscale: false,
                AutoOrient: true,
                MetadataPolicy: MetadataPolicy.StripPrivateKeepIcc,
                ConvertToSrgb: true),
            FilenameTemplate = "{name}-email.{ext}"
        },
        new ResizePreset
        {
            Id = "social-square",
            Name = "Social Square",
            Description = "Exact 1080×1080 center crop, JPEG quality 85",
            BuiltIn = true,
            SizingKind = "crop",
            Resize = new ResizeOptions(
                Width: 1080,
                Height: 1080,
                Quality: 85,
                Mode: ResizeMode.FillCrop,
                Anchor: ResizeAnchor.Center,
                OutputFormat: OutputFormat.Jpeg,
                AllowUpscale: false,
                AutoOrient: true),
            FilenameTemplate = "{name}-1080sq.{ext}"
        },
        new ResizePreset
        {
            Id = "under-500kb",
            Name = "Under 500 KB",
            Description = "Max 1920px, auto-tuned JPEG under 500 KB for uploads & forms",
            BuiltIn = true,
            SizingKind = "targetSize",
            Resize = new ResizeOptions(
                Width: 1920,
                Height: 1920,
                Quality: 90,
                OutputFormat: OutputFormat.Jpeg,
                MaxOutputBytes: 500 * 1024,
                AllowUpscale: false,
                AutoOrient: true),
            FilenameTemplate = "{name}-500kb.{ext}"
        },
        new ResizePreset
        {
            Id = "responsive-set",
            Name = "Responsive Web Set",
            Description = "Generates 400w, 800w, and 1600w WebP derivatives for srcset",
            BuiltIn = true,
            SizingKind = "fit",
            Resize = new ResizeOptions(
                Quality: 82,
                OutputFormat: OutputFormat.Webp,
                AllowUpscale: false,
                AutoOrient: true,
                ConvertToSrgb: true),
            ResponsiveWidths = [400, 800, 1600],
            FilenameTemplate = "{name}-{width}w.{ext}"
        }
    ];
}
