using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using NUnit.Framework;
using Shouldly;

namespace ImageResize.Core.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ResizeMathTests
{
    [TestCase(4000, 3000, 800, null, false, 800, 600)]
    [TestCase(4000, 3000, 800, 800, false, 800, 600)]
    [TestCase(800, 600, 1600, null, false, 800, 600)]
    [TestCase(800, 600, 1600, null, true, 1600, 1200)]
    [TestCase(1000, 1000, null, 500, false, 500, 500)]
    [TestCase(1920, 1080, 800, 600, false, 800, 450)]
    [TestCase(500, 1000, 250, null, false, 250, 500)]
    public void Fit_UsesProductionResizeMath(
        int srcW, int srcH, int? reqW, int? reqH, bool allowUpscale, int expW, int expH)
    {
        var (outW, outH) = ResizeMath.Fit(srcW, srcH, reqW, reqH, allowUpscale);
        outW.ShouldBe(expW);
        outH.ShouldBe(expH);
    }

    [Test]
    public void CalculateLayout_FillCrop_CoversBoxAndAppliesAnchor()
    {
        var center = ResizeMath.CalculateLayout(2000, 1000, new ResizeOptions(Width: 400, Height: 400, Mode: ResizeMode.FillCrop, Anchor: ResizeAnchor.Center));
        center.CanvasWidth.ShouldBe(400);
        center.CanvasHeight.ShouldBe(400);
        center.DrawWidth.ShouldBe(800);
        center.DrawHeight.ShouldBe(400);
        center.DrawX.ShouldBe(-200);
        center.DrawY.ShouldBe(0);

        var left = ResizeMath.CalculateLayout(2000, 1000, new ResizeOptions(Width: 400, Height: 400, Mode: ResizeMode.FillCrop, Anchor: ResizeAnchor.Left));
        left.DrawX.ShouldBe(0);

        var right = ResizeMath.CalculateLayout(2000, 1000, new ResizeOptions(Width: 400, Height: 400, Mode: ResizeMode.FillCrop, Anchor: ResizeAnchor.Right));
        right.DrawX.ShouldBe(-400);
    }

    [Test]
    public void CalculateLayout_Pad_FitsInsideAndOffsets()
    {
        var layout = ResizeMath.CalculateLayout(2000, 1000, new ResizeOptions(Width: 400, Height: 400, Mode: ResizeMode.Pad, Anchor: ResizeAnchor.Center));
        layout.CanvasWidth.ShouldBe(400);
        layout.CanvasHeight.ShouldBe(400);
        layout.DrawWidth.ShouldBe(400);
        layout.DrawHeight.ShouldBe(200);
        layout.DrawX.ShouldBe(0);
        layout.DrawY.ShouldBe(100);
    }

    [Test]
    public void CalculateLayout_Stretch_RespectsAllowUpscale()
    {
        var noUp = ResizeMath.CalculateLayout(200, 100, new ResizeOptions(Width: 500, Height: 500, Mode: ResizeMode.Stretch, AllowUpscale: false));
        noUp.CanvasWidth.ShouldBe(200);
        noUp.CanvasHeight.ShouldBe(100);

        var withUp = ResizeMath.CalculateLayout(200, 100, new ResizeOptions(Width: 500, Height: 500, Mode: ResizeMode.Stretch, AllowUpscale: true));
        withUp.CanvasWidth.ShouldBe(500);
        withUp.CanvasHeight.ShouldBe(500);
    }

    [Test]
    public void ApplyExifOrientationDimensions_SwapsForOrientations5To8()
    {
        ResizeMath.ApplyExifOrientationDimensions(4000, 3000, 1).ShouldBe((4000, 3000));
        ResizeMath.ApplyExifOrientationDimensions(4000, 3000, 3).ShouldBe((4000, 3000));
        ResizeMath.ApplyExifOrientationDimensions(4000, 3000, 6).ShouldBe((3000, 4000));
        ResizeMath.ApplyExifOrientationDimensions(4000, 3000, 8).ShouldBe((3000, 4000));
    }

    [Test]
    public void CalculatePixelBudgetSize_HandlesHugeDimensionsWithoutInt32Overflow()
    {
        // 60,000 x 60,000 = 3.6 billion pixels (> int.MaxValue).
        var (w, h) = ResizeMath.CalculatePixelBudgetSize(60_000, 60_000, 2_500_000_000L);
        ((long)w * h).ShouldBeLessThanOrEqualTo(2_500_000_000L);
        w.ShouldBe(h);
        w.ShouldBeGreaterThan(49_000);
    }
}
