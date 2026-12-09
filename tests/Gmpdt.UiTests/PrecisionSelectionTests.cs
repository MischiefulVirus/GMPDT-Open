// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionSelectionTests
{
    private const ushort Full = ushort.MaxValue;
    private static readonly (ushort R, ushort G, ushort B) Initial = (0x0102, 0x4567, 0xABCD);

    [Fact]
    public void ReversedRectangleUsesExactPixelAreaAndClipsToCanvas()
    {
        var rectangle = PrecisionSelection.Rectangle(7, 5, 4.5, 2.75, 0.25, -0.5);
        Assert.False(rectangle.IsEmpty);
        Assert.Equal(49151, rectangle.GetCoverage(0, 0)); // 3/4 horizontal, full vertical
        Assert.Equal(Full, rectangle.GetCoverage(1, 0));
        Assert.Equal(49151, rectangle.GetCoverage(1, 2));
        Assert.Equal(24576, rectangle.GetCoverage(4, 2)); // 1/2 horizontal × 3/4 vertical
        Assert.Equal(0, rectangle.GetCoverage(5, 2));
        Assert.Equal(0, rectangle.GetCoverage(3, 3));

        double tiny = 1d / Full;
        var lowBits = PrecisionSelection.Rectangle(7, 5, 1, 1, 1 + tiny, 2);
        Assert.Equal(1, lowBits.GetCoverage(1, 1));
        Assert.Equal(1, lowBits.ApplyToStrength(1, 1, 0xFEDC));
        Assert.Equal(0, lowBits.GetCoverage(2, 1));
        Assert.False(lowBits.IsEmpty);
        Assert.True(PrecisionSelection.Rectangle(7, 5, double.MinValue, -3, -1, 20).IsEmpty);
        Assert.Throws<ArgumentException>(() => PrecisionSelection.Rectangle(7, 5, 0, 0, double.NaN, 2));
    }

    [Fact]
    public void FeatherIntegratesPartialCellsAndInversionSharesItsRaster()
    {
        var soft = PrecisionSelection.Rectangle(8, 4, 2, -10, 5, 10, feather: 2);
        Assert.Equal(0, soft.GetCoverage(0, 2));
        Assert.Equal(16384, soft.GetCoverage(1, 2));
        Assert.Equal(49151, soft.GetCoverage(2, 2));
        Assert.Equal(Full, soft.GetCoverage(3, 2));
        Assert.Equal(49151, soft.GetCoverage(4, 2));
        Assert.Equal(16384, soft.GetCoverage(5, 2));
        Assert.Equal(0, soft.GetCoverage(6, 2));

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Assert.True(soft.CountNewTileBytes(seen) > 0);
        var inverse = soft.Invert();
        Assert.Equal(0, inverse.CountNewTileBytes(seen));
        Assert.Equal(0, inverse.GetCoverage(3, 2));
        Assert.Equal(Full, inverse.GetCoverage(7, 2));
        Assert.Equal(soft.GetCoverage(4, 2), inverse.Invert().GetCoverage(4, 2));
        Assert.True(PrecisionSelection.Empty(8, 4).Invert().IsFull);
        Assert.True(PrecisionSelection.Empty(8, 4).Invert().Invert().IsEmpty);
        Assert.Throws<ArgumentOutOfRangeException>(() => PrecisionSelection.Rectangle(8, 4, 0, 0, 1, 1, feather: 257));
    }

    [Fact]
    public void CoverageAlgebraDoesNotRoundToBytesAndPreservesEarlierRevision()
    {
        var a = PrecisionSelection.Rectangle(9, 5, 1.25, 1, 3.5, 2);
        var b = PrecisionSelection.Rectangle(9, 5, 3.25, 1, 4.75, 2);
        Assert.Same(b, PrecisionSelection.Combine(a, b, SelMode.Replace));
        Assert.Same(a, PrecisionSelection.Combine(a, a, SelMode.Add));
        Assert.Equal(49151, PrecisionSelection.Combine(a, b, SelMode.Add).GetCoverage(3, 1));
        Assert.Equal(32768, PrecisionSelection.Combine(a, b, SelMode.Intersect).GetCoverage(3, 1));
        Assert.Equal(0, PrecisionSelection.Combine(a, b, SelMode.Subtract).GetCoverage(3, 1));
        Assert.Equal(16383, PrecisionSelection.Combine(a, b, SelMode.Xor).GetCoverage(3, 1));
        Assert.Equal(32768, a.GetCoverage(3, 1));
        Assert.Equal(49151, b.GetCoverage(3, 1));

        var subtract = PrecisionSelection.Combine(a.Invert(), b, SelMode.Subtract);
        Assert.Equal(Full, subtract.GetCoverage(0, 1));
        Assert.Equal(0, subtract.GetCoverage(3, 1));
        Assert.Same(b, PrecisionSelection.Combine(null, b, SelMode.Add));
        Assert.True(PrecisionSelection.Combine(null, b, SelMode.Intersect).IsEmpty);
        Assert.Throws<ArgumentException>(() => PrecisionSelection.Combine(a, PrecisionSelection.Empty(5, 9), SelMode.Add));
    }

    [Fact]
    public void ClippedPaintChangesOnlySelectedSamplesAndLeavesSnapshotForUndo()
    {
        var initial = NewRow(130, 5, 2, Initial, Full);
        var project = new HighDepthProject(initial, "Initial");
        var selection = PrecisionSelection.Rectangle(130, 5, 65.25, 2, 66.5, 3);
        var ink = (R: (ushort)0xABCD, G: (ushort)0x1357, B: (ushort)0x1331);
        var stroke = new HighDepthPng.PaintStroke(initial, ink, Full, 1, erase: false, selection: selection);
        stroke.DrawSegment(.5, 2.5, 129.5, 2.5);
        var changed = stroke.Image;
        Assert.True(stroke.Changed);
        Assert.Equal(2, changed.SharedTileCount(initial)); // only the selected tile gets cloned
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 130; x++)
            {
                var before = initial.Pixel(x, y);
                int coverage = selection.GetCoverage(x, y);
                var expected = (Mix(before.R, ink.R, coverage), Mix(before.G, ink.G, coverage),
                    Mix(before.B, ink.B, coverage), before.A);
                Assert.Equal(expected, changed.Pixel(x, y));
            }
        var next = project.ReplaceImage(0, changed);
        Assert.NotEqual(project[0].Image.Pixel(65, 2), next[0].Image.Pixel(65, 2));
        Assert.Same(initial, project[0].Image);
        Assert.Equal((Initial.R, Initial.G, Initial.B, Full), project[0].Image.Pixel(65, 2));
    }

    [Fact]
    public void EraserAtOneCoverageWordPreservesHiddenRgbAndEmptySelectionDoesNothing()
    {
        var initial = NewRow(40, 5, 3, Initial, Full);
        var oneWord = PrecisionSelection.Rectangle(40, 5, 20, 3, 20 + 1d / Full, 4);
        var stroke = new HighDepthPng.PaintStroke(initial, default, Full, 1, erase: true, selection: oneWord);
        stroke.DrawSegment(.5, 3.5, 39.5, 3.5);
        Assert.Equal((Initial.R, Initial.G, Initial.B, (ushort)(Full - 1)), stroke.Image.Pixel(20, 3));
        Assert.Equal(initial.Pixel(21, 3), stroke.Image.Pixel(21, 3));
        Assert.Equal(Full, initial.Pixel(20, 3).A);

        var empty = new HighDepthPng.PaintStroke(initial, default, Full, 1, erase: true,
            selection: PrecisionSelection.Empty(40, 5));
        empty.DrawSegment(.5, 3.5, 39.5, 3.5);
        Assert.False(empty.Changed);
        var cleared = new HighDepthPng.PaintStroke(initial, default, Full, 1, erase: true);
        cleared.DrawSegment(.5, 3.5, 39.5, 3.5);
        Assert.Equal((Initial.R, Initial.G, Initial.B, (ushort)0), cleared.Image.Pixel(21, 3));

        Assert.Throws<ArgumentException>(() => new HighDepthPng.PaintStroke(initial, default, Full, 1, erase: true,
            selection: PrecisionSelection.Empty(41, 5)));
    }

    private static ushort Mix(ushort a, ushort b, int coverage) =>
        (ushort)(((long)a * (Full - coverage) + (long)b * coverage + Full / 2) / Full);

    private static HighDepthPng NewRow(int w, int h, int row, (ushort R, ushort G, ushort B) color, ushort alpha)
    {
        var stroke = new HighDepthPng.PaintStroke(HighDepthPng.Blank(w, h), color, alpha, 1, erase: false);
        stroke.DrawSegment(.5, row + .5, w - .5, row + .5);
        return stroke.Image;
    }
}
