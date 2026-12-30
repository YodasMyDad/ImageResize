using ImageResize.Core.Cache;
using ImageResize.Core.Configuration;
using ImageResize.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Shouldly;

namespace ImageResize.Core.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class CacheTests
{
    private string _tempDir = null!;
    private FileSystemImageCache _cache = null!;

    [SetUp]
    public void Setup()
    {
        _tempDir = TestPaths.AllocateTempDir(nameof(CacheTests));
        var options = Options.Create(new ImageResizeOptions
        {
            CacheRoot = _tempDir,
            AllowUpscale = false,
            DefaultQuality = 80,
            Cache = new ImageResizeOptions.CacheOptions { FolderSharding = 2 }
        });

        _cache = new FileSystemImageCache(options, Mock.Of<ILogger<FileSystemImageCache>>());
    }

    [TearDown]
    public void TearDown()
    {
        _cache.Dispose();
        TestPaths.SafeDeleteDir(_tempDir);
    }

    [Test]
    public void GetCachedFilePath_GeneratesConsistentKeysIndependentOfSlashStyle()
    {
        var opts = new ResizeOptions(Width: 800, Height: 600, Quality: 85);
        var path1 = _cache.GetCachedFilePath("photos/cat.jpg", opts, "123:1024");
        var path2 = _cache.GetCachedFilePath(@"photos\cat.jpg", opts, "123:1024");

        path1.ShouldBe(path2);
        path1.ShouldEndWith(".jpg");
    }

    [Test]
    public void GetCachedFilePath_FormatConversionChangesExtensionAndKey()
    {
        var jpgOpts = new ResizeOptions(Width: 800, OutputFormat: OutputFormat.Jpeg);
        var webpOpts = new ResizeOptions(Width: 800, OutputFormat: OutputFormat.Webp);

        var jpgPath = _cache.GetCachedFilePath("photos/cat.jpg", jpgOpts, "sig", OutputFormat.Jpeg);
        var webpPath = _cache.GetCachedFilePath("photos/cat.jpg", webpOpts, "sig", OutputFormat.Webp);

        jpgPath.ShouldEndWith(".jpg");
        webpPath.ShouldEndWith(".webp");
        jpgPath.ShouldNotBe(webpPath);
    }

    [Test]
    public void GetCachedFilePath_DifferentOptionsOrSignature_ProduceDifferentKeys()
    {
        var p1 = _cache.GetCachedFilePath("photos/cat.jpg", new ResizeOptions(Width: 800, Quality: 80), "1:10");
        var p2 = _cache.GetCachedFilePath("photos/cat.jpg", new ResizeOptions(Width: 800, Quality: 85), "1:10");
        var p3 = _cache.GetCachedFilePath("photos/cat.jpg", new ResizeOptions(Width: 800, Quality: 80), "1:11");

        p1.ShouldNotBe(p2);
        p1.ShouldNotBe(p3);
    }
}
