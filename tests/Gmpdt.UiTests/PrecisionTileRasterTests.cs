// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionTileRasterTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ExactInterleavedSamplesAcrossTileBoundariesAndHiddenRgb(int channels)
    {
        const int w = 70, h = 69;
        var samples = new ushort[w * h * channels];
        Fill(0, 0, 0x0101);
        Fill(63, 63, 0x1234);
        Fill(64, 63, 0x1235);
        Fill(63, 64, 0xABCD);
        Fill(64, 64, 0xABCE);
        Fill(w - 1, h - 1, 0xFFFB);
        if (channels == 4) samples[(63 * w + 64) * 4 + 3] = 0; // straight RGB under zero alpha
        var source = PrecisionTileRaster.FromInterleaved(w, h, channels, samples);
        var saved = (ushort[])samples.Clone();
        Array.Clear(samples); // import never aliases a caller-owned array
        var destination = new ushort[5];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                destination[channels] = ushort.MaxValue;
                source.CopyPixelTo(x, y, destination);
                for (int c = 0; c < channels; c++)
                {
                    Assert.Equal(saved[(y * w + x) * channels + c], destination[c]);
                    Assert.Equal(destination[c], source.Get(x, y, c));
                }
                Assert.Equal(ushort.MaxValue, destination[channels]);
            }
        Assert.Equal(w, source.Width);
        Assert.Equal(h, source.Height);
        Assert.Equal(channels, source.Channels);
        Assert.Equal(4, source.SharedTileCount(source));

        void Fill(int x, int y, int value)
        {
            for (int c = 0; c < channels; c++)
                samples[(y * w + x) * channels + c] = (ushort)(value + c);
        }
    }

    [Fact]
    public void MultipleFreezesAndIndependentEditorsShareUntouchedTilesOnly()
    {
        var blank = PrecisionTileRaster.Blank(130, 71, 4);
        Assert.Equal(0, blank.SharedTileCount(blank));
        var editor = blank.Edit();
        editor.Set(64, 0, 0, 0);
        Assert.Same(blank, editor.Freeze());
        editor.Set(1, 1, 0, 0xFFFE);
        editor.Set(1, 1, 1, 0xB6AA);
        editor.Set(68, 1, 2, 0x1234);
        editor.Set(68, 68, 3, 0xABCD);
        var first = editor.Freeze();
        Assert.Equal(0, blank.Get(1, 1, 0));
        Assert.Equal(0xB6AA, first.Get(1, 1, 1));
        Assert.Equal(3, first.SharedTileCount(first));
        Assert.Same(first, editor.Freeze());
        editor.Set(1, 1, 0, 0xFFFF);
        editor.Set(1, 1, 0, 0xFFFE);
        editor.Set(129, 70, 0, 1);
        editor.Set(129, 70, 0, 0);
        Assert.Same(first, editor.Freeze());

        var branch = first.Edit();
        editor.Set(68, 1, 2, 0x1235);
        Assert.Equal(0x1235, editor.Get(68, 1, 2));
        Assert.Equal(0x1234, branch.Get(68, 1, 2));
        var second = editor.Freeze();
        Assert.Equal(2, first.SharedTileCount(second));
        Assert.Equal(0x1234, first.Get(68, 1, 2));
        Assert.Equal(0x1235, second.Get(68, 1, 2));

        editor.Set(68, 1, 2, 0);
        editor.Set(128, 70, 3, 0);
        var third = editor.Freeze();
        Assert.Equal(2, third.SharedTileCount(third));
        Assert.Equal(2, second.SharedTileCount(third));
        Assert.Equal(0, third.Get(68, 1, 2));
        Assert.Equal(0x1235, second.Get(68, 1, 2));

        branch.Set(1, 1, 3, 0x0001);
        var sibling = branch.Freeze();
        Assert.Equal(2, first.SharedTileCount(sibling));
        Assert.Equal(0x0001, sibling.Get(1, 1, 3));
        Assert.Equal(0, first.Get(1, 1, 3));
        Assert.Equal(0xFFFE, sibling.Get(1, 1, 0));
    }

    [Fact]
    public void MemoryAccountingDeduplicatesSharedTilesAndChargesOnlyActualEdgeSamples()
    {
        const int width = 65, height = 67, channels = 4;
        var editor = PrecisionTileRaster.Blank(width, height, channels).Edit();
        editor.Set(0, 0, 0, 5); // full 64×64 tile
        editor.Set(64, 66, 3, 7); // 1×3 edge tile
        var first = editor.Freeze();

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Assert.Equal((64 * 64 + 3) * channels * sizeof(ushort), first.CountNewTileBytes(seen));
        Assert.Equal(0, first.CountNewTileBytes(seen));

        editor.Set(64, 64, 0, 0x0102); // cloned edge, shared full tile
        var second = editor.Freeze();
        Assert.Equal(3 * channels * sizeof(ushort), second.CountNewTileBytes(seen));
        Assert.Equal(1, first.SharedTileCount(second));
        Assert.Equal(0, first.Get(64, 64, 0));
        Assert.Equal(0x0102, second.Get(64, 64, 0));
        Assert.Equal(7, second.Get(64, 66, 3));
    }

    [Fact]
    public void InvalidArgumentsAreRejectedAndSparseIndicesDoNotOverflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PrecisionTileRaster.Blank(0, 1, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => PrecisionTileRaster.Blank(1, -1, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => PrecisionTileRaster.Blank(1, 1, 5));
        Assert.Throws<ArgumentException>(() => PrecisionTileRaster.FromInterleaved(2, 3, 4, new ushort[6]));
        Assert.Throws<ArgumentException>(() => PrecisionTileRaster.FromInterleaved(int.MaxValue, int.MaxValue, 4, Array.Empty<ushort>()));

        var raster = PrecisionTileRaster.Blank(int.MaxValue, int.MaxValue, 2);
        var edit = raster.Edit();
        Assert.Throws<ArgumentOutOfRangeException>(() => edit.Set(-1, 0, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => edit.Get(0, 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => raster.Get(0, int.MaxValue, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => raster.Get(0, 0, 2));
        Assert.Throws<ArgumentException>(() => raster.CopyPixelTo(0, 0, new ushort[1]));

        edit.Set(int.MaxValue - 1, int.MaxValue - 1, 1, 1);
        edit.Set(0, 0, 0, 0xFFFF);
        var frozen = edit.Freeze();
        Assert.Equal(2, frozen.SharedTileCount(frozen));
        Assert.Equal(1, frozen.Get(int.MaxValue - 1, int.MaxValue - 1, 1));
        Assert.Equal(0xFFFF, frozen.Get(0, 0, 0));
        Assert.Equal(0, frozen.Get(64, 0, 0));
    }
}
