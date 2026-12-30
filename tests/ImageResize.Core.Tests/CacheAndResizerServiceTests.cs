using ImageResize.Core.Cache;
using ImageResize.Core.Codecs;
using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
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
public sealed class CacheAndResizerServiceTests
{
    private string _tempDir = null!;
    private string _webRoot = null!;
    private string _cacheRoot = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = TestPaths.AllocateTempDir(nameof(CacheAndResizerServiceTests));
        _webRoot = Path.Combine(_tempDir, "wwwroot");
        _cacheRoot = Path.Combine(_tempDir, "_imgcache");
        Directory.CreateDirectory(Path.Combine(_webRoot, "photos"));
    }

    [TearDown]
    public void TearDown() => TestPaths.SafeDeleteDir(_tempDir);

    private static void WriteSampleJpeg(string path, int width, int height)
    {
        using var bmp = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.SteelBlue);
        using var pixmap = bmp.PeekPixels();
        using var w = new SKDynamicMemoryWStream();
        pixmap.Encode(w, new SKJpegEncoderOptions(85)).ShouldBeTrue();
        using var data = w.DetachAsData();
        File.WriteAllBytes(path, data.ToArray());
    }

    [Test]
    public async Task EnsureResizedAsync_CacheHit_ReturnsRealDimensionsAndThunderingHerdDecodesOnce()
    {
        var samplePath = Path.Combine(_webRoot, "photos", "hero.jpg");
        WriteSampleJpeg(samplePath, 800, 600);

        var opts = Options.Create(new ImageResizeOptions
        {
            WebRoot = _webRoot,
            CacheRoot = _cacheRoot
        });

        using var cache = new FileSystemImageCache(opts, Mock.Of<ILogger<FileSystemImageCache>>());
        var innerCodec = new SkiaCodec(opts, Mock.Of<ILogger<SkiaCodec>>());
        var countingCodec = new CountingCodec(innerCodec);
        var service = new ImageResizerService(opts, cache, countingCodec, Mock.Of<ILogger<ImageResizerService>>());

        // 16 concurrent callers requesting the exact same derivative -> only 1 decode.
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ =>
            service.EnsureResizedAsync("photos/hero.jpg", new ResizeOptions(Width: 400))));

        countingCodec.ResizeCalls.ShouldBe(1);
        results.Count(r => !r.CacheHit).ShouldBe(1);
        results.Count(r => r.CacheHit).ShouldBe(15);

        foreach (var r in results)
        {
            r.OutputWidth.ShouldBe(400);
            r.OutputHeight.ShouldBe(300);
            r.ContentType.ShouldBe("image/jpeg");
            r.BytesWritten.ShouldBeGreaterThan(0);
            File.Exists(r.CachedPath).ShouldBeTrue();
        }
    }

    [Test]
    public async Task EnforceRetentionAndSizeLimit_EvictsOldestFilesDownToBudget()
    {
        var opts = Options.Create(new ImageResizeOptions
        {
            CacheRoot = _cacheRoot,
            Cache = new ImageResizeOptions.CacheOptions { FolderSharding = 0, MaxCacheBytes = 2500 }
        });

        using var cache = new FileSystemImageCache(opts, Mock.Of<ILogger<FileSystemImageCache>>());

        for (var i = 0; i < 4; i++)
        {
            var path = Path.Combine(_cacheRoot, $"item-{i}.jpg");
            using var ms = new MemoryStream(new byte[1000]);
            await cache.WriteAtomicallyAsync(path, ms, new CachedImageMetadata(100, 100, "image/jpeg"));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-10 + i));
        }

        var deleted = cache.EnforceRetentionAndSizeLimit(2500, null);
        deleted.ShouldBe(2);
        File.Exists(Path.Combine(_cacheRoot, "item-0.jpg")).ShouldBeFalse();
        File.Exists(Path.Combine(_cacheRoot, "item-1.jpg")).ShouldBeFalse();
        File.Exists(Path.Combine(_cacheRoot, "item-2.jpg")).ShouldBeTrue();
        File.Exists(Path.Combine(_cacheRoot, "item-3.jpg")).ShouldBeTrue();
    }

    [Test]
    public void PruneCacheOnStartup_MissingCacheRoot_DoesNotThrow()
    {
        var opts = Options.Create(new ImageResizeOptions
        {
            CacheRoot = Path.Combine(_tempDir, "does-not-exist"),
            Cache = new ImageResizeOptions.CacheOptions { PruneOnStartup = true, MaxCacheBytes = 1024 }
        });

        using var cache = new FileSystemImageCache(opts, Mock.Of<ILogger<FileSystemImageCache>>());
        Should.NotThrow(() => cache.PruneCacheOnStartup());
    }

    [Test]
    public async Task ResizeAsync_NonSeekableStream_SucceedsWithoutThrowing()
    {
        var samplePath = Path.Combine(_webRoot, "photos", "stream.jpg");
        WriteSampleJpeg(samplePath, 300, 200);
        var bytes = await File.ReadAllBytesAsync(samplePath);

        var opts = Options.Create(new ImageResizeOptions { WebRoot = _webRoot, CacheRoot = _cacheRoot });
        using var cache = new FileSystemImageCache(opts, Mock.Of<ILogger<FileSystemImageCache>>());
        var codec = new SkiaCodec(opts, Mock.Of<ILogger<SkiaCodec>>());
        var service = new ImageResizerService(opts, cache, codec, Mock.Of<ILogger<ImageResizerService>>());

        await using var nonSeekable = new NonSeekableReadStream(bytes);
        using var result = await service.ResizeAsync(nonSeekable, "image/jpeg", new ResizeOptions(Width: 150));

        result.Width.ShouldBe(150);
        result.Height.ShouldBe(100);
        result.OriginalWidth.ShouldBe(300);
        result.OriginalHeight.ShouldBe(200);
    }

    private sealed class CountingCodec(IImageCodec inner) : IImageCodec
    {
        private int _resizeCalls;
        public int ResizeCalls => Volatile.Read(ref _resizeCalls);
        public string Name => inner.Name;
        public bool CanEncode(OutputFormat format) => inner.CanEncode(format);
        public Task<ImageProbeResult> ProbeAsync(Stream input, CancellationToken ct = default) => inner.ProbeAsync(input, ct);

        public async Task<(Stream Output, string ContentType, int OutW, int OutH)> ResizeAsync(
            Stream input, string? originalContentType, ResizeOptions resizeOptions, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _resizeCalls);
            await Task.Delay(30, ct);
            return await inner.ResizeAsync(input, originalContentType, resizeOptions, ct);
        }
    }

    private sealed class NonSeekableReadStream(byte[] data) : Stream
    {
        private int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = data.Length - _pos;
            var toCopy = Math.Min(remaining, count);
            if (toCopy <= 0) return 0;
            Array.Copy(data, _pos, buffer, offset, toCopy);
            _pos += toCopy;
            return toCopy;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
