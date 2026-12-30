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
public sealed class DecompressionBombTests
{
    private static SkiaCodec MakeCodec(long maxSourceBytes, long maxSourcePixels = 100_000_000)
    {
        var opts = Options.Create(new ImageResizeOptions
        {
            MaxSourceBytes = maxSourceBytes,
            MaxSourcePixels = maxSourcePixels
        });
        return new SkiaCodec(opts, Mock.Of<ILogger<SkiaCodec>>());
    }

    [Test]
    public async Task Probe_RejectsInputLargerThanMaxSourceBytes()
    {
        var codec = MakeCodec(maxSourceBytes: 1024);
        using var oversize = new MemoryStream(new byte[2048]);

        var ex = await Should.ThrowAsync<ImageTooLargeException>(async () =>
            await codec.ProbeAsync(oversize, CancellationToken.None));

        ex.Message.ShouldContain("MaxSourceBytes");
    }

    [Test]
    public async Task Resize_RejectsInputLargerThanMaxSourceBytes()
    {
        var codec = MakeCodec(maxSourceBytes: 512);
        using var oversize = new MemoryStream(new byte[4096]);

        await Should.ThrowAsync<ImageTooLargeException>(async () =>
            await codec.ResizeAsync(oversize, null, new ResizeOptions(64, 64, 80), CancellationToken.None));
    }

    [Test]
    public async Task Probe_AllowsValidSmallImage_WhenUnderCap()
    {
        var codec = MakeCodec(maxSourceBytes: 10 * 1024 * 1024);

        using var bitmap = new SKBitmap(64, 64);
        using var pixmap = bitmap.PeekPixels();
        using var w = new SKDynamicMemoryWStream();
        pixmap.Encode(w, new SKJpegEncoderOptions(80)).ShouldBeTrue();
        using var data = w.DetachAsData();
        using var stream = new MemoryStream(data.ToArray());

        var probe = await codec.ProbeAsync(stream, CancellationToken.None);

        probe.Width.ShouldBe(64);
        probe.Height.ShouldBe(64);
        probe.ContentType.ShouldBe("image/jpeg");
    }

    [Test]
    public async Task MaxSourceBytesZero_DisablesTheCheck()
    {
        var codec = MakeCodec(maxSourceBytes: 0, maxSourcePixels: 0);

        using var bitmap = new SKBitmap(16, 16);
        using var pixmap = bitmap.PeekPixels();
        using var w = new SKDynamicMemoryWStream();
        pixmap.Encode(w, new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 6)).ShouldBeTrue();
        using var data = w.DetachAsData();
        using var stream = new MemoryStream(data.ToArray());

        var probe = await codec.ProbeAsync(stream, CancellationToken.None);
        probe.Width.ShouldBe(16);
        probe.Height.ShouldBe(16);
    }
}
