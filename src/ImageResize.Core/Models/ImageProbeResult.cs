namespace ImageResize.Core.Models;

/// <summary>
/// Result of probing an image header without fully decoding its pixels.
/// </summary>
/// <param name="Width">Effective display width in pixels after EXIF orientation.</param>
/// <param name="Height">Effective display height in pixels after EXIF orientation.</param>
/// <param name="RawWidth">Encoded pixel width prior to EXIF orientation.</param>
/// <param name="RawHeight">Encoded pixel height prior to EXIF orientation.</param>
/// <param name="ExifOrientation">EXIF orientation tag value (1–8; 1 is normal top-left).</param>
/// <param name="ContentType">Detected MIME type (for example <c>image/jpeg</c>).</param>
/// <param name="Format">Human-readable format label (for example <c>JPEG</c>).</param>
/// <param name="DetectedFormat">Normalized format enum, or <see cref="OutputFormat.KeepOriginal"/> if unknown.</param>
/// <param name="HasAlpha">Whether the image carries an alpha channel.</param>
/// <param name="FrameCount">Number of frames/pages detected (greater than 1 for animated GIF/WebP or multi-page TIFF).</param>
public sealed record ImageProbeResult(
    int Width,
    int Height,
    int RawWidth,
    int RawHeight,
    int ExifOrientation,
    string ContentType,
    string Format,
    OutputFormat DetectedFormat,
    bool HasAlpha,
    int FrameCount = 1);
