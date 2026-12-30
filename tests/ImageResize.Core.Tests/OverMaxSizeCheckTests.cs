using ImageResize.Core.Codecs;
using ImageResize.Core.Configuration;
using ImageResize.Core.Extensions;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Shouldly;
using SkiaSharp;

namespace ImageResize.Core.Tests;

[TestFixture]
[Parallelizable(ParallelScope.Self)]
public sealed class OverMaxSizeCheckTests
{
    private string _tempDir = null!;
    private ImageResizerService _service = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = TestPaths.AllocateTempDir(nameof(OverMaxSizeCheckTests));
        var opts = Options.Create(new ImageResizeOptions
        {
            WebRoot = _tempDir,
            CacheRoot = Path.Combine(_tempDir, "cache"),
            AllowUpscale = false,
            DefaultQuality = 82,
            PngCompressionLevel = 6
        });

        var codec = new SkiaCodec(opts, Mock.Of<ILogger<SkiaCodec>>());
        _service = new ImageResizerService(opts, Mock.Of<IImageCache>(), codec, Mock.Of<ILogger<ImageResizerService>>());
    }

    [TearDown]
    public void TearDown() => TestPaths.SafeDeleteDir(_tempDir);

    private static byte[] MakeJpeg(int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        using var pixmap = bmp.PeekPixels();
        using var ms = new SKDynamicMemoryWStream();
        pixmap.Encode(ms, new SKJpegEncoderOptions(85)).ShouldBeTrue();
        using var data = ms.DetachAsData();
        return data.ToArray();
    }

    [Test]
    public async Task OverMaxSizeCheckByPixelCountAsync_WithNullService_ThrowsArgumentNullException()
    {
        // Properly awaited regression test (used to be an unawaited void test hiding NullReferenceException!).
        using var stream = new MemoryStream([0xFF, 0xD8, 0xFF]);
        await Should.ThrowAsync<ArgumentNullException>(async () =>
            await stream.OverMaxSizeCheckByPixelCountAsync(100_000, null!));
    }

    [Test]
    public async Task OverMaxSizeCheckByPixelCountAsync_SmallImage_ReturnsOriginalUnresized()
    {
        using var stream = new MemoryStream(MakeJpeg(100, 100));
        using var result = await stream.OverMaxSizeCheckByPixelCountAsync(50_000, _service);

        result.Width.ShouldBe(100);
        result.Height.ShouldBe(100);
        result.WasResized.ShouldBeFalse();
        result.ContentType.ShouldBe("image/jpeg");
    }

    [Test]
    public async Task OverMaxSizeCheckByPixelCountAsync_LargeImage_ResizesWithinBudget()
    {
        using var stream = new MemoryStream(MakeJpeg(2000, 1500));
        using var result = await stream.OverMaxSizeCheckByPixelCountAsync(1_000_000, _service);

        result.OriginalWidth.ShouldBe(2000);
        result.OriginalHeight.ShouldBe(1500);
        result.WasResized.ShouldBeTrue();
        result.PixelCount.ShouldBeLessThanOrEqualTo(1_000_000);
        ((double)result.Width / result.Height).ShouldBeInRange(1.32, 1.34);
    }

    [Test]
    public async Task OverMaxSizeCheckAsync_WithMaxDimension_ConstrainsLargerDimension()
    {
        using var stream = new MemoryStream(MakeJpeg(1200, 1800));
        using var result = await stream.OverMaxSizeCheckAsync(1000, _service);

        result.WasResized.ShouldBeTrue();
        result.Width.ShouldBeLessThanOrEqualTo(1000);
        result.Height.ShouldBeLessThanOrEqualTo(1000);
        ((double)result.Height / result.Width).ShouldBeInRange(1.49, 1.51);
    }
}
