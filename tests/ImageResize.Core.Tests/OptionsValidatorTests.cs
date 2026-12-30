using ImageResize.Core.Configuration;
using NUnit.Framework;
using Shouldly;

namespace ImageResize.Core.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class OptionsValidatorTests
{
    private static ImageResizeOptions ValidOptions() => new()
    {
        DefaultQuality = 82,
        PngCompressionLevel = 6,
        MaxSourceBytes = 1024 * 1024,
        MaxSourcePixels = 50_000_000,
        Bounds = new()
        {
            MinWidth = 16,
            MaxWidth = 4096,
            MinHeight = 16,
            MaxHeight = 4096,
            MinQuality = 10,
            MaxQuality = 100
        },
        Cache = new() { MaxCacheBytes = 0, FolderSharding = 2 },
        ResponseCache = new() { ClientCacheSeconds = 3600 }
    };

    [Test]
    public void Validate_Defaults_AreAccepted()
    {
        new ImageResizeOptionsValidator().Validate(null, ValidOptions()).Succeeded.ShouldBeTrue();
    }

    [Test]
    public void Validate_RejectsInvalidDefaultQuality()
    {
        var opts = ValidOptions();
        opts.DefaultQuality = 0;
        var result = new ImageResizeOptionsValidator().Validate(null, opts);
        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("DefaultQuality");
    }

    [Test]
    public void Validate_RejectsInvalidPngCompressionLevel()
    {
        var opts = ValidOptions();
        opts.PngCompressionLevel = 10;
        new ImageResizeOptionsValidator().Validate(null, opts).Failed.ShouldBeTrue();
    }

    [Test]
    public void Validate_RejectsNegativeMaxSourceBytesAndPixels()
    {
        var opts = ValidOptions();
        opts.MaxSourceBytes = -1;
        opts.MaxSourcePixels = -5;
        var result = new ImageResizeOptionsValidator().Validate(null, opts);
        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("MaxSourceBytes");
        result.FailureMessage.ShouldContain("MaxSourcePixels");
    }

    [Test]
    public void Validate_RejectsBoundsWithMaxBelowMin()
    {
        var opts = ValidOptions();
        opts.Bounds.MaxWidth = 10;
        opts.Bounds.MinWidth = 100;
        new ImageResizeOptionsValidator().Validate(null, opts).Failed.ShouldBeTrue();
    }

    [Test]
    public void Validate_RejectsExcessiveFolderShardingOrNonPositiveMaxAge()
    {
        var opts = ValidOptions();
        opts.Cache.FolderSharding = 12;
        opts.Cache.MaxAge = TimeSpan.Zero;
        var result = new ImageResizeOptionsValidator().Validate(null, opts);
        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("FolderSharding");
        result.FailureMessage.ShouldContain("MaxAge");
    }
}
