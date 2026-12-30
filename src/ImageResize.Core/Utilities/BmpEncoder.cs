using System.Buffers.Binary;
using SkiaSharp;

namespace ImageResize.Core.Utilities;

/// <summary>
/// Zero-dependency 24-bit/32-bit Windows BMP encoder for <see cref="SKBitmap"/>.
/// SkiaSharp does not ship a built-in BMP encoder; this guarantees BMP encoding works cleanly
/// without returning null or requiring external native codecs.
/// </summary>
internal static class BmpEncoder
{
    public static void Encode(SKBitmap bitmap, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(destination);

        // Convert pixels to BGRA8888 so byte layout is predictable across platforms.
        var targetInfo = new SKImageInfo(
            bitmap.Width,
            bitmap.Height,
            SKColorType.Bgra8888,
            SKAlphaType.Unpremul);

        using var bgra = new SKBitmap(targetInfo);
        if (!bitmap.CopyTo(bgra, SKColorType.Bgra8888))
        {
            using var canvas = new SKCanvas(bgra);
            canvas.Clear(SKColors.Transparent);
            using var img = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(img, 0, 0, SKSamplingOptions.Default);
            canvas.Flush();
        }

        var width = bgra.Width;
        var height = bgra.Height;
        var hasAlpha = !bitmap.Info.IsOpaque;
        var bytesPerPixel = hasAlpha ? 4 : 3;
        var rowUnpadded = width * bytesPerPixel;
        var rowStride = (rowUnpadded + 3) & ~3;
        var pixelDataSize = rowStride * height;
        const int fileHeaderSize = 14;
        const int dibHeaderSize = 40;
        var pixelOffset = fileHeaderSize + dibHeaderSize;
        var fileSize = pixelOffset + pixelDataSize;

        Span<byte> header = stackalloc byte[pixelOffset];
        header.Clear();

        // BITMAPFILEHEADER (14 bytes)
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(header[2..], fileSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[10..], pixelOffset);

        // BITMAPINFOHEADER (40 bytes)
        BinaryPrimitives.WriteInt32LittleEndian(header[14..], dibHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[18..], width);
        BinaryPrimitives.WriteInt32LittleEndian(header[22..], height); // positive = bottom-up rows
        BinaryPrimitives.WriteInt16LittleEndian(header[26..], 1); // planes
        BinaryPrimitives.WriteInt16LittleEndian(header[28..], (short)(bytesPerPixel * 8)); // bpp
        BinaryPrimitives.WriteInt32LittleEndian(header[30..], 0); // BI_RGB (uncompressed)
        BinaryPrimitives.WriteInt32LittleEndian(header[34..], pixelDataSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[38..], 2835); // 72 DPI horizontal
        BinaryPrimitives.WriteInt32LittleEndian(header[42..], 2835); // 72 DPI vertical

        destination.Write(header);

        var srcPixels = bgra.GetPixelSpan();
        var srcStride = bgra.RowBytes;
        var rowBuffer = new byte[rowStride];

        for (var y = height - 1; y >= 0; y--)
        {
            var srcRow = srcPixels.Slice(y * srcStride, width * 4);
            if (hasAlpha)
            {
                srcRow.CopyTo(rowBuffer);
            }
            else
            {
                var dstIdx = 0;
                for (var x = 0; x < width; x++)
                {
                    var s = x * 4;
                    rowBuffer[dstIdx++] = srcRow[s];     // B
                    rowBuffer[dstIdx++] = srcRow[s + 1]; // G
                    rowBuffer[dstIdx++] = srcRow[s + 2]; // R
                }

                for (var p = rowUnpadded; p < rowStride; p++)
                    rowBuffer[p] = 0;
            }

            destination.Write(rowBuffer, 0, rowStride);
        }
    }
}
