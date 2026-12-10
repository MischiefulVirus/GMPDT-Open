// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionStrokeBackdropTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReusedBackdropMatchesFullCompositeForImageAndMaskEdits(bool linear)
    {
        var blank = HighDepthPng.Blank(13, 9);
        var basePaint = Paint(blank, (0x1123, 0x4242, 0xD077), 0xABCD, 2);
        var clippedPaint = Paint(blank, (0xF021, 0xCC55, 0x4032), 0x9B71, 3);
        var topPaint = Paint(blank, (0xE542, 0x6612, 0x3278), 0xB234, 4);
        var project = new HighDepthProject(basePaint, "Base").Add(clippedPaint, "Clip").Add(blank, "Top")
            .SetClipping(1, true).WithLinearLight(linear);
        var mask = PrecisionTileRaster.Blank(blank.Width, blank.Height, 1).Edit();
        mask.Set(3, 3, 0, 0xB213);
        mask.Set(7, 3, 0, ushort.MaxValue);
        var layers = project.Update(1, project[1] with { Mode = HighDepthProject.Blend.Screen, Opacity = 0x9ACD })
            .Update(2, project[2] with { Mode = HighDepthProject.Blend.Overlay, Opacity = 0x8123 });
        var backdrop = new PrecisionStrokeBackdrop(layers, 9, 7);
        Assert.True(backdrop.Matches(layers, 9, 7));
        Assert.False(backdrop.Matches(layers, 7, 9));
        Assert.False(backdrop.Matches(layers.SetClipping(1, false), 9, 7));
        CheckFrame(topPaint, null);
        CheckFrame(topPaint, mask.Freeze());
        CheckFrame(blank, mask.Freeze());

        void CheckFrame(HighDepthPng image, PrecisionTileRaster? overrideMask)
        {
            var frame = layers.PreviewLayers(2, image, overrideMask);
            for (int y = 0; y < 7; y++)
                for (int x = 0; x < 9; x++)
                {
                    int sx = x * blank.Width / 9, sy = y * blank.Height / 7;
                    Assert.Equal(HighDepthPng.CompositeAt(frame, sx, sy, linear),
                        backdrop.Pixel(x, y, sx, sy, frame.AsSpan(2)));
                }
            backdrop.FinishFirstFrame();
        }
    }

    [Fact]
    public void ClippedOrNonTopEditsUseTheFullCompositor()
    {
        var blank = HighDepthPng.Blank(2, 2);
        var project = new HighDepthProject(blank, "Base").Add(blank, "Mid").Add(blank, "Top");
        Assert.True(PrecisionStrokeBackdrop.CanReuse(project, 2));
        Assert.False(PrecisionStrokeBackdrop.CanReuse(project, 1));
        Assert.False(PrecisionStrokeBackdrop.CanReuse(project.SetClipping(2, true), 2));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PrecisionStrokeBackdrop(project, PrecisionStrokeBackdrop.MaxWidth + 1, 1));
    }

    private static HighDepthPng Paint(HighDepthPng source, (ushort R, ushort G, ushort B) ink, ushort alpha, int size)
    {
        var stroke = new HighDepthPng.PaintStroke(source, ink, alpha, size, erase: false);
        stroke.DrawSegment(1.5, 3.5, 11.5, 4.5);
        return stroke.Image;
    }
}
