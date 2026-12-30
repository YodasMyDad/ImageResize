namespace ImageResize.Core.Models;

/// <summary>
/// Controls how an image is fitted into target dimensions.
/// </summary>
public enum ResizeMode
{
    /// <summary>Preserves aspect ratio and fits inside target width/height without cropping.</summary>
    Fit = 0,

    /// <summary>Preserves aspect ratio, scales to fill target box completely, and crops overflow using <see cref="ResizeAnchor"/>.</summary>
    FillCrop = 1,

    /// <summary>Preserves aspect ratio, fits inside target box, and pads remaining space using background color.</summary>
    Pad = 2,

    /// <summary>Scales directly to exact target width and height without preserving aspect ratio.</summary>
    Stretch = 3
}

/// <summary>
/// Anchor point used by <see cref="ResizeMode.FillCrop"/>, <see cref="ResizeMode.Pad"/>, and watermarks.
/// </summary>
public enum ResizeAnchor
{
    /// <summary>Centered horizontally and vertically.</summary>
    Center = 0,
    /// <summary>Top-left corner.</summary>
    TopLeft = 1,
    /// <summary>Top edge, centered horizontally.</summary>
    Top = 2,
    /// <summary>Top-right corner.</summary>
    TopRight = 3,
    /// <summary>Left edge, centered vertically.</summary>
    Left = 4,
    /// <summary>Right edge, centered vertically.</summary>
    Right = 5,
    /// <summary>Bottom-left corner.</summary>
    BottomLeft = 6,
    /// <summary>Bottom edge, centered horizontally.</summary>
    Bottom = 7,
    /// <summary>Bottom-right corner.</summary>
    BottomRight = 8
}

/// <summary>
/// Requested output encoding format for a resized image.
/// </summary>
public enum OutputFormat
{
    /// <summary>Keep the input image's original format.</summary>
    KeepOriginal = 0,
    /// <summary>JPEG format.</summary>
    Jpeg = 1,
    /// <summary>PNG format.</summary>
    Png = 2,
    /// <summary>WebP format.</summary>
    Webp = 3,
    /// <summary>AVIF format.</summary>
    Avif = 4,
    /// <summary>BMP format.</summary>
    Bmp = 5,
    /// <summary>GIF format.</summary>
    Gif = 6,
    /// <summary>TIFF format.</summary>
    Tiff = 7
}

/// <summary>
/// Policy governing how image metadata (EXIF, IPTC, XMP, ICC color profile) is handled on output.
/// </summary>
public enum MetadataPolicy
{
    /// <summary>Removes private camera/GPS EXIF metadata while keeping ICC color profiles when supported.</summary>
    StripPrivateKeepIcc = 0,
    /// <summary>Preserves all metadata (requires a metadata-capable codec such as Magick.NET).</summary>
    PreserveAll = 1,
    /// <summary>Strips all metadata including EXIF, XMP, IPTC, and color profiles for minimum file size.</summary>
    StripAll = 2
}
