using ImageMagick;
using ImageResize.Codecs.Magick;
using ImageResize.Core.Codecs;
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
public sealed class MagickAndCompositeCodecTests
{
    private static (SkiaCodec Skia, MagickCodec Magick, CompositeImageCodec Composite) CreateCodecs()
    {
        var opts = Options.Create(new ImageResizeOptions());
        var skia = new SkiaCodec(opts, Mock.Of<ILogger<SkiaCodec>>());
        var magick = new MagickCodec(opts, Mock.Of<ILogger<MagickCodec>>());
        var composite = new CompositeImageCodec(skia, magick);
        return (skia, magick, composite);
    }

    [TestCase(OutputFormat.Gif, "image/gif")]
    [TestCase(OutputFormat.Tiff, "image/tiff")]
    [TestCase(OutputFormat.Bmp, "image/bmp")]
    [TestCase(OutputFormat.Avif, "image/avif")]
    [TestCase(OutputFormat.Webp, "image/webp")]
    public async Task CompositeCodec_EncodesFormatsViaMagickFallback(OutputFormat format, string expectedMime)
    {
        var (_, _, composite) = CreateCodecs();
        using var srcImg = new MagickImage(MagickColors.CornflowerBlue, 160, 120);
        using var srcStream = new MemoryStream();
        srcImg.Write(srcStream, MagickFormat.Png);
        srcStream.Position = 0;

        var (output, contentType, outW, outH) = await composite.ResizeAsync(
            srcStream,
            "image/png",
            new ResizeOptions(Width: 80, OutputFormat: format, Quality: 75));

        await using (output)
        {
            contentType.ShouldBe(expectedMime);
            outW.ShouldBe(80);
            outH.ShouldBe(60);
            output.Length.ShouldBeGreaterThan(0);

            var probed = await composite.ProbeAsync(output);
            probed.Width.ShouldBe(80);
            probed.Height.ShouldBe(60);
        }
    }

    [Test]
    public async Task CompositeCodec_AnimatedGif_PreservesAllFrames()
    {
        var (_, _, composite) = CreateCodecs();
        using var anim = new MagickImageCollection();
        var f1 = new MagickImage(MagickColors.Red, 120, 80) { AnimationDelay = 20 };
        var f2 = new MagickImage(MagickColors.Green, 120, 80) { AnimationDelay = 20 };
        anim.Add(f1);
        anim.Add(f2);

        using var srcStream = new MemoryStream();
        anim.Write(srcStream, MagickFormat.Gif);
        srcStream.Position = 0;

        var (output, contentType, outW, outH) = await composite.ResizeAsync(
            srcStream,
            "image/gif",
            new ResizeOptions(Width: 60));

        await using (output)
        {
            contentType.ShouldBe("image/gif");
            outW.ShouldBe(60);
            outH.ShouldBe(40);

            using var readBack = new MagickImageCollection(output);
            readBack.Count.ShouldBe(2);
            readBack[0].Width.ShouldBe(60u);
            readBack[0].Height.ShouldBe(40u);
        }
    }

    [Test]
    public async Task MagickCodec_MetadataPolicy_PreservesOrStripsExifAsRequested()
    {
        var (_, _, composite) = CreateCodecs();

        byte[] jpegWithExif;
        using (var img = new MagickImage(MagickColors.DarkSlateBlue, 200, 150))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Artist, "Lee Messenger");
            img.SetProfile(exif);
            using var ms = new MemoryStream();
            img.Write(ms, MagickFormat.Jpeg);
            jpegWithExif = ms.ToArray();
        }

        // PreserveAll keeps EXIF artist tag.
        using (var sKeep = new MemoryStream(jpegWithExif))
        {
            var (keepOut, _, _, _) = await composite.ResizeAsync(
                sKeep, "image/jpeg", new ResizeOptions(Width: 100, MetadataPolicy: MetadataPolicy.PreserveAll));
            await using (keepOut)
            {
                using var decoded = new MagickImage(keepOut);
                var profile = decoded.GetExifProfile();
                profile.ShouldNotBeNull();
                profile.GetValue(ExifTag.Artist)?.Value.ShouldBe("Lee Messenger");
            }
        }

        // StripAll removes EXIF artist tag.
        using (var sStrip = new MemoryStream(jpegWithExif))
        {
            var (stripOut, _, _, _) = await composite.ResizeAsync(
                sStrip, "image/jpeg", new ResizeOptions(Width: 100, MetadataPolicy: MetadataPolicy.StripAll));
            await using (stripOut)
            {
                using var decoded = new MagickImage(stripOut);
                decoded.GetExifProfile().ShouldBeNull();
            }
        }
    }
}
