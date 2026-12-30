namespace ImageResize.Core.Models;

/// <summary>
/// Options controlling a single image resize and encode operation.
/// </summary>
/// <param name="Width">Target width in pixels, or <c>null</c> to compute from height and aspect ratio.</param>
/// <param name="Height">Target height in pixels, or <c>null</c> to compute from width and aspect ratio.</param>
/// <param name="Quality">Encoder quality (1–100) for lossy formats, or <c>null</c> to use configured default.</param>
/// <param name="Mode">How the image fits into the target dimensions.</param>
/// <param name="Anchor">Anchor point for <see cref="ResizeMode.FillCrop"/> and <see cref="ResizeMode.Pad"/>.</param>
/// <param name="OutputFormat">Output image format, or <see cref="OutputFormat.KeepOriginal"/>.</param>
/// <param name="AllowUpscale">Optional per-operation override for upscaling past original dimensions.</param>
/// <param name="BackgroundColor">Optional hex matte color (for example <c>#FFFFFF</c>) for padding or flattening alpha into opaque formats.</param>
/// <param name="AutoOrient">Whether to apply EXIF orientation tags (1–8) before resizing. Defaults to <c>true</c>.</param>
/// <param name="MetadataPolicy">How EXIF/IPTC/XMP/ICC metadata is handled.</param>
/// <param name="ConvertToSrgb">Whether to convert wide-gamut or CMYK images to sRGB.</param>
/// <param name="Lossless">Whether to use lossless encoding where supported (WebP/AVIF).</param>
/// <param name="PngCompressionLevel">Optional PNG zlib compression level override (0–9).</param>
/// <param name="MaxOutputBytes">Optional target maximum output size in bytes (binary-searches quality for lossy formats).</param>
/// <param name="SharpenAmount">Optional post-downscale unsharp-mask intensity (0.0 to 1.0).</param>
/// <param name="RotationDegrees">Optional clockwise rotation in degrees (0, 90, 180, or 270).</param>
/// <param name="FlipHorizontal">Whether to mirror the image horizontally.</param>
/// <param name="FlipVertical">Whether to mirror the image vertically.</param>
/// <param name="Watermark">Optional text or logo watermark overlay.</param>
public sealed record ResizeOptions(
    int? Width = null,
    int? Height = null,
    int? Quality = null,
    ResizeMode Mode = ResizeMode.Fit,
    ResizeAnchor Anchor = ResizeAnchor.Center,
    OutputFormat OutputFormat = OutputFormat.KeepOriginal,
    bool? AllowUpscale = null,
    string? BackgroundColor = null,
    bool AutoOrient = true,
    MetadataPolicy MetadataPolicy = MetadataPolicy.StripPrivateKeepIcc,
    bool ConvertToSrgb = false,
    bool Lossless = false,
    int? PngCompressionLevel = null,
    long? MaxOutputBytes = null,
    float SharpenAmount = 0f,
    int RotationDegrees = 0,
    bool FlipHorizontal = false,
    bool FlipVertical = false,
    WatermarkOptions? Watermark = null);
