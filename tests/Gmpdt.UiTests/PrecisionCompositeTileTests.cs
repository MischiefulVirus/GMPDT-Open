// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionCompositeTileTests
{
    [Fact]
    public void SparseCompositeDoesNotAllocateAFullFrame()
    {
        var blank = HighDepthPng.Blank(640, 576);
        var project = new HighDepthProject(blank, "Lower").Add(blank, "Upper");
        // Warm tier-zero initialization and use a generous ceiling below the
        // previous 2.8 MiB dense staging allocation.
        _ = project.Composite();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var result = project.Composite();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 1L, 512 * 1024);
        Assert.Equal(0L, result.CountNewTileBytes(new HashSet<object>()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TilesPreserveExactExportPixelsAndSkipOnlyAllZeroSamples(bool linear)
    {
        const int width = 199, height = 131;
        var blank = HighDepthPng.Blank(width, height);
        var lower = new HighDepthPng.PaintStroke(blank, (0xBD01, 0x3A20, 0x1122), 0xAB91, 5, erase: false);
        lower.DrawSegment(61.5, 62.5, 66.5, 67.5); // internal tile edges
        lower.DrawSegment(196.5, 128.5, 198.5, 130.5); // partial last tile
        var clip = new HighDepthPng.PaintStroke(blank, (0x2217, 0xF7A1, 0x6735), 0x89AB, 4, erase: false);
        clip.DrawSegment(63.5, 63.5, 65.5, 65.5);
        var project = new HighDepthProject(lower.Image, "Base").Add(clip.Image, "Tint")
            .SetClipping(1, true).WithLinearLight(linear);
        var mask = PrecisionTileRaster.Blank(width, height, 1).Edit();
        mask.Set(198, 130, 0, ushort.MaxValue); // hidden nonzero RGB must survive
        project = project.UpdateMask(0, mask.Freeze());
        var expected = project.PreviewLayers(0, null);

        var flattened = project.Composite();
        using var png = new MemoryStream();
        flattened.Write(png);
        png.Position = 0;
        var reopened = HighDepthPng.Read(png);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                Assert.Equal(HighDepthPng.CompositeAt(expected, x, y, linear), reopened.Pixel(x, y));
        Assert.Equal(0, reopened.Pixel(198, 130).A);
        Assert.NotEqual(0, reopened.Pixel(198, 130).R);
        Assert.InRange(flattened.CountNewTileBytes(new HashSet<object>()), 1, width * height * 8 - 1);
    }
}
