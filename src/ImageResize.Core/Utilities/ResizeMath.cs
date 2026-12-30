using ImageResize.Core.Models;

namespace ImageResize.Core.Utilities;

/// <summary>
/// Computed output layout geometry for an image resize operation.
/// </summary>
/// <param name="CanvasWidth">Final encoded output width in pixels.</param>
/// <param name="CanvasHeight">Final encoded output height in pixels.</param>
/// <param name="DrawWidth">Scaled source image draw width in pixels.</param>
/// <param name="DrawHeight">Scaled source image draw height in pixels.</param>
/// <param name="DrawX">Horizontal destination offset (negative when cropped, positive when padded).</param>
/// <param name="DrawY">Vertical destination offset (negative when cropped, positive when padded).</param>
public readonly record struct ResizeLayout(
    int CanvasWidth,
    int CanvasHeight,
    int DrawWidth,
    int DrawHeight,
    int DrawX,
    int DrawY);

/// <summary>
/// Pure geometry calculations for resizing, cropping, padding, EXIF orientation, and pixel budgets.
/// </summary>
public static class ResizeMath
{
    /// <summary>
    /// Computes target canvas and draw geometry for <paramref name="srcWidth"/> × <paramref name="srcHeight"/>.
    /// </summary>
    public static ResizeLayout CalculateLayout(
        int srcWidth,
        int srcHeight,
        ResizeOptions options,
        bool defaultAllowUpscale = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcHeight);
        ArgumentNullException.ThrowIfNull(options);

        var allowUpscale = options.AllowUpscale ?? defaultAllowUpscale;
        var reqW = options.Width;
        var reqH = options.Height;

        if (reqW is null && reqH is null)
            return new ResizeLayout(srcWidth, srcHeight, srcWidth, srcHeight, 0, 0);

        if (reqW is <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Width must be positive when specified.");
        if (reqH is <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Height must be positive when specified.");

        return options.Mode switch
        {
            ResizeMode.Fit => CalculateFit(srcWidth, srcHeight, reqW, reqH, allowUpscale),
            ResizeMode.FillCrop => CalculateFillCrop(srcWidth, srcHeight, reqW, reqH, options.Anchor, allowUpscale),
            ResizeMode.Pad => CalculatePad(srcWidth, srcHeight, reqW, reqH, options.Anchor, allowUpscale),
            ResizeMode.Stretch => CalculateStretch(srcWidth, srcHeight, reqW, reqH, allowUpscale),
            _ => CalculateFit(srcWidth, srcHeight, reqW, reqH, allowUpscale)
        };
    }

    /// <summary>
    /// Computes simple aspect-preserving fit dimensions.
    /// </summary>
    public static (int Width, int Height) Fit(
        int srcWidth,
        int srcHeight,
        int? reqWidth,
        int? reqHeight,
        bool allowUpscale)
    {
        var layout = CalculateFit(srcWidth, srcHeight, reqWidth, reqHeight, allowUpscale);
        return (layout.CanvasWidth, layout.CanvasHeight);
    }

    /// <summary>
    /// Computes display dimensions after applying an EXIF orientation tag (1–8).
    /// Orientations 5–8 transpose width and height.
    /// </summary>
    public static (int Width, int Height) ApplyExifOrientationDimensions(int rawWidth, int rawHeight, int exifOrientation)
        => exifOrientation is >= 5 and <= 8 ? (rawHeight, rawWidth) : (rawWidth, rawHeight);

    /// <summary>
    /// Computes dimensions after applying clockwise rotation (0, 90, 180, 270 degrees).
    /// </summary>
    public static (int Width, int Height) ApplyRotationDimensions(int width, int height, int rotationDegrees)
    {
        var normalized = ((rotationDegrees % 360) + 360) % 360;
        return normalized is 90 or 270 ? (height, width) : (width, height);
    }

    /// <summary>
    /// Computes aspect-preserving dimensions whose total pixel count does not exceed <paramref name="maxPixelCount"/>.
    /// Uses 64-bit arithmetic to avoid integer overflow on large images.
    /// </summary>
    public static (int Width, int Height) CalculatePixelBudgetSize(int srcWidth, int srcHeight, long maxPixelCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPixelCount);

        var totalPixels = (long)srcWidth * srcHeight;
        if (totalPixels <= maxPixelCount)
            return (srcWidth, srcHeight);

        var scale = Math.Sqrt((double)maxPixelCount / totalPixels);
        var newWidth = Math.Max(1, (int)Math.Round(srcWidth * scale));
        var newHeight = Math.Max(1, (int)Math.Round(srcHeight * scale));

        while ((long)newWidth * newHeight > maxPixelCount && (newWidth > 1 || newHeight > 1))
        {
            if (newWidth >= newHeight && newWidth > 1)
                newWidth--;
            else if (newHeight > 1)
                newHeight--;
            else
                break;
        }

        return (Math.Max(1, newWidth), Math.Max(1, newHeight));
    }

    private static ResizeLayout CalculateFit(int srcW, int srcH, int? reqW, int? reqH, bool allowUpscale)
    {
        var scaleW = reqW.HasValue ? (double)reqW.Value / srcW : double.PositiveInfinity;
        var scaleH = reqH.HasValue ? (double)reqH.Value / srcH : double.PositiveInfinity;

        var scale = Math.Min(scaleW, scaleH);
        if (double.IsInfinity(scale))
            scale = reqW.HasValue ? scaleW : scaleH;

        if (!allowUpscale)
            scale = Math.Min(scale, 1.0);

        var outW = Math.Max(1, (int)Math.Round(srcW * scale));
        var outH = Math.Max(1, (int)Math.Round(srcH * scale));
        return new ResizeLayout(outW, outH, outW, outH, 0, 0);
    }

    private static ResizeLayout CalculateFillCrop(
        int srcW,
        int srcH,
        int? reqW,
        int? reqH,
        ResizeAnchor anchor,
        bool allowUpscale)
    {
        // FillCrop requires both dimensions; if only one is supplied, fall back to Fit.
        if (!reqW.HasValue || !reqH.HasValue)
            return CalculateFit(srcW, srcH, reqW, reqH, allowUpscale);

        var targetW = reqW.Value;
        var targetH = reqH.Value;

        if (!allowUpscale)
        {
            targetW = Math.Min(targetW, srcW);
            targetH = Math.Min(targetH, srcH);
        }

        var scale = Math.Max((double)targetW / srcW, (double)targetH / srcH);
        var drawW = Math.Max(targetW, (int)Math.Round(srcW * scale));
        var drawH = Math.Max(targetH, (int)Math.Round(srcH * scale));

        var (offsetX, offsetY) = ComputeAnchorOffset(targetW, targetH, drawW, drawH, anchor);
        return new ResizeLayout(targetW, targetH, drawW, drawH, offsetX, offsetY);
    }

    private static ResizeLayout CalculatePad(
        int srcW,
        int srcH,
        int? reqW,
        int? reqH,
        ResizeAnchor anchor,
        bool allowUpscale)
    {
        if (!reqW.HasValue || !reqH.HasValue)
            return CalculateFit(srcW, srcH, reqW, reqH, allowUpscale);

        var targetW = reqW.Value;
        var targetH = reqH.Value;
        var fit = CalculateFit(srcW, srcH, targetW, targetH, allowUpscale);

        var (offsetX, offsetY) = ComputeAnchorOffset(targetW, targetH, fit.DrawWidth, fit.DrawHeight, anchor);
        return new ResizeLayout(targetW, targetH, fit.DrawWidth, fit.DrawHeight, offsetX, offsetY);
    }

    private static ResizeLayout CalculateStretch(int srcW, int srcH, int? reqW, int? reqH, bool allowUpscale)
    {
        var outW = reqW ?? srcW;
        var outH = reqH ?? srcH;

        if (!allowUpscale)
        {
            outW = Math.Min(outW, srcW);
            outH = Math.Min(outH, srcH);
        }

        return new ResizeLayout(Math.Max(1, outW), Math.Max(1, outH), Math.Max(1, outW), Math.Max(1, outH), 0, 0);
    }

    /// <summary>Computes anchored (X, Y) offset of content inside a container.</summary>
    public static (int X, int Y) ComputeAnchorOffset(
        int containerW,
        int containerH,
        int contentW,
        int contentH,
        ResizeAnchor anchor)
    {
        var dx = containerW - contentW;
        var dy = containerH - contentH;

        var x = anchor switch
        {
            ResizeAnchor.TopLeft or ResizeAnchor.Left or ResizeAnchor.BottomLeft => 0,
            ResizeAnchor.TopRight or ResizeAnchor.Right or ResizeAnchor.BottomRight => dx,
            _ => dx / 2
        };

        var y = anchor switch
        {
            ResizeAnchor.TopLeft or ResizeAnchor.Top or ResizeAnchor.TopRight => 0,
            ResizeAnchor.BottomLeft or ResizeAnchor.Bottom or ResizeAnchor.BottomRight => dy,
            _ => dy / 2
        };

        return (x, y);
    }
}
