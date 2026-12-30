namespace ImageResize.Core.Models;

/// <summary>
/// Configuration for drawing a text or image watermark onto the resized output.
/// </summary>
/// <param name="Text">Optional text watermark to render.</param>
/// <param name="ImagePath">Optional local file path to a PNG/WebP logo overlay.</param>
/// <param name="Anchor">Corner or edge where the watermark is placed.</param>
/// <param name="Opacity">Watermark opacity from 0.0 (invisible) to 1.0 (opaque).</param>
/// <param name="FontSize">Optional font size in pixels for text watermarks; auto-scaled when null.</param>
/// <param name="ColorHex">Hex color for text watermarks (for example <c>#FFFFFF</c>).</param>
/// <param name="PaddingPx">Edge inset in pixels.</param>
public sealed record WatermarkOptions(
    string? Text = null,
    string? ImagePath = null,
    ResizeAnchor Anchor = ResizeAnchor.BottomRight,
    float Opacity = 0.35f,
    float? FontSize = null,
    string ColorHex = "#FFFFFF",
    int PaddingPx = 24);
