// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionFilterPreviewCoreTests
{
    [Fact]
    public void ExactGaussianCropUsesFullHaloOutsideEveryEdgeBeforeMaskingOutput()
    {
        var source = Fixture();
        var plain = PrecisionFilterSettings.Blur(6);
        var selected = PrecisionSelection.Rectangle(source.Width, source.Height, 22.33, 11.6, 60.4, 39.5, 3);
        Assert.Equal((ushort)0, selected.GetCoverage(19, 9));

        var full = plain.Evaluate(source, linear: true);
        var fullSelected = plain.Evaluate(source, linear: true, selected.GetCoverage);
        // Only colored particles and strokes outside this crop's edge should
        // affect some inside pixels. A scaled proxy or a crop without halo
        // would incorrectly omit or clamp those actual original-sample taps.
        Assert.NotEqual(source.Pixel(22, 12), full.Pixel(22, 12));
        Assert.Equal(source.Pixel(52, 8), fullSelected.Pixel(52, 8));
        Compare(source.RenderPrecisionFilterCrop(22, 12, 25, 20, plain, true), full, 22, 12);
        Compare(source.RenderPrecisionFilterCrop(22, 12, 25, 20, plain, true, selected.GetCoverage), fullSelected, 22, 12);

        // At genuine image edges, viewport clamping must match full-image clamping.
        Compare(source.RenderPrecisionFilterCrop(0, 0, 8, 8, plain, false), plain.Evaluate(source, false), 0, 0);
        Compare(source.RenderPrecisionFilterCrop(68, 38, 12, 10, plain, false), plain.Evaluate(source, false), 68, 38);
    }

    [Fact]
    public void LevelsCropUsesGlobalSixteenBitSelectionAndPreservesTheOriginalSource()
    {
        var source = Fixture();
        var snapshot = source.Snapshot();
        var settings = PrecisionFilterSettings.Levels(900, 62_500, .7);
        var selection = PrecisionSelection.Rectangle(source.Width, source.Height, 12.125, 9, 70.5, 36, 2);
        var full = settings.Evaluate(source, false, selection.GetCoverage);
        var crop = source.RenderPrecisionFilterCrop(9, 4, 30, 25, settings, false, selection.GetCoverage);
        Compare(crop, full, 9, 4);
        Assert.Equal(source.Pixel(10, 16), crop.Pixel(1, 12));
        Compare(source, snapshot, 0, 0);
        Assert.Same(source, PrecisionFilterSettings.Levels(0, 65535, 1).Evaluate(source, false));
    }

    [Fact]
    public void CropAndParametersAreStrictlyBoundedBeforeRendering()
    {
        var source = HighDepthPng.Blank(600, 500);
        Assert.Throws<ArgumentException>(() => source.RenderPrecisionFilterCrop(0, 0, 4, 4,
            PrecisionFilterSettings.Levels(2, 2, 1), false));
        Assert.Throws<ArgumentException>(() => source.RenderPrecisionFilterCrop(0, 0, 4, 4,
            PrecisionFilterSettings.Levels(2, 3, double.NaN), false));
        Assert.Throws<ArgumentException>(() => source.RenderPrecisionFilterCrop(0, 0, 4, 4,
            PrecisionFilterSettings.Blur(17), false));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.RenderPrecisionFilterCrop(0, 0,
            HighDepthPng.FilterPreviewMaxWidth + 1, 3, PrecisionFilterSettings.Blur(3), false));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.RenderPrecisionFilterCrop(599, 499,
            2, 2, PrecisionFilterSettings.Blur(3), false));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.RenderPrecisionFilterCrop(int.MaxValue, 0,
            8, 8, PrecisionFilterSettings.Blur(3), false));
    }

    private static HighDepthPng Fixture()
    {
        var basePaint = new HighDepthPng.PaintStroke(HighDepthPng.Blank(80, 48), (0x1123, 0x7571, 0x8211),
            50123, 11, erase: false);
        basePaint.DrawSegment(5.5, 17.5, 66.5, 17.5);
        var highlights = new HighDepthPng.PaintStroke(basePaint.Image, (0xE403, 0x3CBD, 0xA1C0), 65531, 1, erase: false);
        foreach (var (x, y) in new[] { (21, 10), (48, 27), (28, 33), (16, 23), (0, 0), (79, 47), (9, 7) })
            highlights.DrawSegment(x + .5, y + .5, x + .5, y + .5);
        return highlights.Image;
    }

    private static void Compare(HighDepthPng crop, HighDepthPng full, int startX, int startY)
    {
        for (int y = 0; y < crop.Height; y++)
            for (int x = 0; x < crop.Width; x++)
                Assert.Equal(full.Pixel(startX + x, startY + y), crop.Pixel(x, y));
    }
}
