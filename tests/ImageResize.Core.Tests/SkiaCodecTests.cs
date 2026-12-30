using ImageMagick;
using ImageResize.Core.Codecs;
using ImageResize.Core.Configuration;
using ImageResize.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Shouldly;
using SkiaSharp;

namespace ImageResize.Core.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class SkiaCodecTests
{
    private static SkiaCodec CreateCodec(Action<ImageResizeOptions>? configure = null)
    {
        var opts = new ImageResizeOptions();
        configure?.Invoke(opts);
        return new SkiaCodec(Options.Create(opts), Mock.Of<ILogger<SkiaCodec>>());
    }

    private static byte[] CreateTestPng(int width, int height, bool withTransparency = false)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(withTransparency ? SKColors.Transparent : SKColors.White);

        // Non-uniform pattern so compression level and quality differences are measurable.
        var rng = new Random(42);
        using var paint = new SKPaint();
        for (var i = 0; i < 120; i++)
        {
            paint.Color = new SKColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 255);
            canvas.DrawRect(rng.Next(width), rng.Next(height), rng.Next(10, 60), rng.Next(10, 60), paint);
        }

        canvas.Flush();
        using var pixmap = bmp.PeekPixels();
        using var w = new SKDynamicMemoryWStream();
        pixmap.Encode(w, new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 6)).ShouldBeTrue();
        using var data = w.DetachAsData();
        return data.ToArray();
    }

    [TestCase(OutputFormat.Jpeg, "image/jpeg")]
    [TestCase(OutputFormat.Png, "image/png")]
    [TestCase(OutputFormat.Webp, "image/webp")]
    [TestCase(OutputFormat.Bmp, "image/bmp")]
    public async Task ResizeAsync_EncodesAllSupportedSkiaFormatsAndDecodesCleanly(
        OutputFormat targetFormat,
        string expectedMime)
    {
        var codec = CreateCodec();
        using var src = new MemoryStream(CreateTestPng(320, 200));

        var (output, contentType, outW, outH) = await codec.ResizeAsync(
            src,
            "image/png",
            new ResizeOptions(Width: 160, OutputFormat: targetFormat, Quality: 80));

        await using (output)
        {
            contentType.ShouldBe(expectedMime);
            outW.ShouldBe(160);
            outH.ShouldBe(100);
            output.Length.ShouldBeGreaterThan(0);

            var probed = await codec.ProbeAsync(output);
            probed.Width.ShouldBe(160);
            probed.Height.ShouldBe(100);
            probed.ContentType.ShouldBe(expectedMime);
        }
    }

    [Test]
    public async Task ResizeAsync_PngCompressionLevel0Vs9_ProducesMeasurablySmallerOutput()
    {
        var codec = CreateCodec();
        var pngBytes = CreateTestPng(400, 300);

        using var s0 = new MemoryStream(pngBytes);
        var (out0, _, _, _) = await codec.ResizeAsync(s0, "image/png", new ResizeOptions(Width: 300, PngCompressionLevel: 0));

        using var s9 = new MemoryStream(pngBytes);
        var (out9, _, _, _) = await codec.ResizeAsync(s9, "image/png", new ResizeOptions(Width: 300, PngCompressionLevel: 9));

        await using (out0)
        await using (out9)
        {
            out9.Length.ShouldBeLessThan(out0.Length);
        }
    }

    [Test]
    public async Task ResizeAsync_UnsupportedGifOutput_ThrowsTypedUnsupportedImageFormatExceptionNotNullRef()
    {
        var codec = CreateCodec();
        using var src = new MemoryStream(CreateTestPng(64, 64));

        await Should.ThrowAsync<UnsupportedImageFormatException>(async () =>
            await codec.ResizeAsync(src, "image/png", new ResizeOptions(Width: 32, OutputFormat: OutputFormat.Gif)));
    }

    [Test]
    public async Task ResizeAsync_ExifOrientationRightTop6_AutoOrientsToPortrait()
    {
        // Build a 200x100 landscape JPEG tagged with EXIF Orientation 6 (90° CW -> display 100x200 portrait).
        byte[] exifJpeg;
        using (var img = new MagickImage(MagickColors.Red, 200, 100))
        {
            // Paint right half blue so we can verify orientation visually/pixel-wise too.
            using var blue = new MagickImage(MagickColors.Blue, 100, 100);
            img.Composite(blue, 100, 0, CompositeOperator.Over);
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            img.SetProfile(exif);
            img.Orientation = Orientation.RightTop;
            using var ms = new MemoryStream();
            img.Write(ms, MagickFormat.Jpeg);
            exifJpeg = ms.ToArray();
        }

        var codec = CreateCodec();
        using var probeStream = new MemoryStream(exifJpeg);
        var probe = await codec.ProbeAsync(probeStream);
        probe.ExifOrientation.ShouldBe(6);
        probe.RawWidth.ShouldBe(200);
        probe.RawHeight.ShouldBe(100);
        probe.Width.ShouldBe(100);
        probe.Height.ShouldBe(200);

        using var resizeStream = new MemoryStream(exifJpeg);
        var (output, _, outW, outH) = await codec.ResizeAsync(
            resizeStream,
            "image/jpeg",
            new ResizeOptions(Width: 50, AutoOrient: true));

        await using (output)
        {
            outW.ShouldBe(50);
            outH.ShouldBe(100);

            using var decoded = SKBitmap.Decode(output);
            decoded.Width.ShouldBe(50);
            decoded.Height.ShouldBe(100);
            // After 90° CW rotation, original left (red) becomes top, original right (blue) becomes bottom.
            decoded.GetPixel(25, 10).Red.ShouldBeGreaterThan((byte)180);
            decoded.GetPixel(25, 90).Blue.ShouldBeGreaterThan((byte)180);
        }
    }

    [Test]
    public async Task ResizeAsync_MaxSourcePixelsBomb_RejectedBeforeFullDecode()
    {
        var codec = CreateCodec(o => o.MaxSourcePixels = 10_000);
        using var src = new MemoryStream(CreateTestPng(200, 200)); // 40,000 pixels > 10,000

        var ex = await Should.ThrowAsync<ImageTooLargeException>(async () =>
            await codec.ResizeAsync(src, "image/png", new ResizeOptions(Width: 50)));

        ex.Message.ShouldContain("MaxSourcePixels");
    }

    [Test]
    public async Task ResizeAsync_TransparentPngToJpeg_FlattensOntoBackgroundColor()
    {
        var codec = CreateCodec();
        using var src = new MemoryStream(CreateTestPng(100, 100, withTransparency: true));

        var (output, contentType, _, _) = await codec.ResizeAsync(
            src,
            "image/png",
            new ResizeOptions(Width: 100, OutputFormat: OutputFormat.Jpeg, BackgroundColor: "#00FF00"));

        await using (output)
        {
            contentType.ShouldBe("image/jpeg");
            using var bmp = SKBitmap.Decode(output);
            // Corner pixel (transparent in source) should be flattened to green rather than black.
            var corner = bmp.GetPixel(0, 0);
            corner.Green.ShouldBeGreaterThan((byte)200);
            corner.Red.ShouldBeLessThan((byte)60);
        }
    }

    [Test]
    public async Task ResizeAsync_MaxOutputBytes_BinarySearchesQualityToFitBudget()
    {
        var codec = CreateCodec();
        var srcBytes = CreateTestPng(600, 400);

        using var sFull = new MemoryStream(srcBytes);
        var (fullOut, _, _, _) = await codec.ResizeAsync(
            sFull, "image/png", new ResizeOptions(Width: 600, Quality: 95, OutputFormat: OutputFormat.Jpeg));
        var fullSize = fullOut.Length;
        await fullOut.DisposeAsync();

        var budget = fullSize / 2;
        using var sBudget = new MemoryStream(srcBytes);
        var (budgetOut, _, _, _) = await codec.ResizeAsync(
            sBudget, "image/png", new ResizeOptions(Width: 600, Quality: 95, OutputFormat: OutputFormat.Jpeg, MaxOutputBytes: budget));

        await using (budgetOut)
        {
            budgetOut.Length.ShouldBeLessThanOrEqualTo(budget);
        }
    }

    [Test]
    public async Task ResizeAsync_WatermarkAndSharpen_ProducesValidOutput()
    {
        var codec = CreateCodec();
        using var src = new MemoryStream(CreateTestPng(400, 300));

        var (output, _, outW, outH) = await codec.ResizeAsync(
            src,
            "image/png",
            new ResizeOptions(
                Width: 200,
                Height: 200,
                Mode: ResizeMode.FillCrop,
                SharpenAmount: 0.5f,
                Watermark: new WatermarkOptions(Text: "© ImageResize", Anchor: ResizeAnchor.BottomRight, Opacity: 0.5f)));

        await using (output)
        {
            outW.ShouldBe(200);
            outH.ShouldBe(200);
            output.Length.ShouldBeGreaterThan(0);
        }
    }
}
