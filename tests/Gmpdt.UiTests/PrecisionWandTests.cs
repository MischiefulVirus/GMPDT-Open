// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionWandTests
{
    private const ushort Full = ushort.MaxValue;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly (ushort R, ushort G, ushort B) Color = (0x1234, 0xABCD, 0x53E7);
    private static readonly (ushort R, ushort G, ushort B) Nearby = (0x1235, 0xABCD, 0x53E7);
    private static readonly (ushort R, ushort G, ushort B) Boundary = (0x1236, 0xABCD, 0x53E7);

    [Fact]
    public void ContiguousAndAllMatchingRespectAOneCodeDifferenceWithoutCrossingCorners()
    {
        var source = HighDepthPng.Blank(5, 3);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
            {
                var pigment = (x, y) switch
                {
                    (0, 0) or (0, 1) or (1, 2) or (4, 0) => Color,
                    (1, 0) => Nearby,
                    _ => Boundary,
                };
                source = PaintCell(source, x, y, pigment, Full);
            }
        var exact = source.SelectMatching(0, 0, cancellationToken: Token);
        Assert.Equal(Full, exact.GetCoverage(0, 1));
        Assert.Equal(0, exact.GetCoverage(1, 0));

        var adjacent = source.SelectMatching(0, 0, tolerance: 1, contiguous: true, cancellationToken: Token);
        Assert.Equal(Full, adjacent.GetCoverage(1, 0));
        Assert.Equal(0, adjacent.GetCoverage(2, 0));
        Assert.Equal(0, adjacent.GetCoverage(1, 2));
        Assert.Equal(0, adjacent.GetCoverage(4, 0));

        var all = source.SelectMatching(0, 0, tolerance: 1, contiguous: false, cancellationToken: Token);
        Assert.Equal(Full, all.GetCoverage(1, 0));
        Assert.Equal(0, all.GetCoverage(2, 0));
        Assert.Equal(Full, all.GetCoverage(1, 2));
        Assert.Equal(Full, all.GetCoverage(4, 0));
        Assert.False(all.IsFull);
    }

    [Fact]
    public void TransparentSeedMatchesByHiddenRgbAndOneWordAlpha()
    {
        var hidden = PaintCell(HighDepthPng.Blank(4, 1), 0, 0, Color, Full);
        hidden = PaintCell(hidden, 1, 0, Nearby, Full);
        hidden = PaintCell(hidden, 2, 0, Color, 1);
        hidden = PaintCell(hidden, 3, 0, Color, Full);
        foreach (int x in new[] { 0, 1, 3 })
        {
            var eraser = new HighDepthPng.PaintStroke(hidden, default, Full, 1, erase: true);
            eraser.DrawSegment(x + .5, .5, x + .5, .5);
            hidden = eraser.Image;
        }
        Assert.Equal((Color.R, Color.G, Color.B, (ushort)0), hidden.Pixel(0, 0));
        Assert.Equal((Nearby.R, Nearby.G, Nearby.B, (ushort)0), hidden.Pixel(1, 0));

        var exact = hidden.SelectMatching(0, 0, contiguous: false, cancellationToken: Token);
        Assert.Equal(Full, exact.GetCoverage(0, 0));
        Assert.Equal(0, exact.GetCoverage(1, 0));
        Assert.Equal(0, exact.GetCoverage(2, 0));
        Assert.Equal(Full, exact.GetCoverage(3, 0));
        var tolerant = hidden.SelectMatching(0, 0, tolerance: 1, cancellationToken: Token);
        Assert.True(tolerant.IsFull); // unit differences join this entire four-connected strip
    }

    [Fact]
    public void ResultUsesOrdinarySelectionAlgebraIncludingPartialPreviousCoverage()
    {
        var source = PaintCell(HighDepthPng.Blank(6, 1), 0, 0, Color, Full);
        source = PaintCell(source, 2, 0, Color, Full);
        var wand = source.SelectMatching(0, 0, contiguous: false, cancellationToken: Token);
        var prior = PrecisionSelection.Rectangle(6, 1, .5, 0, 1.5, 1);
        Assert.Same(wand, PrecisionSelection.Combine(prior, wand, SelMode.Replace));
        Assert.Equal(Full, PrecisionSelection.Combine(prior, wand, SelMode.Add).GetCoverage(0, 0));
        Assert.Equal(32768, PrecisionSelection.Combine(prior, wand, SelMode.Add).GetCoverage(1, 0));
        Assert.Equal(0, PrecisionSelection.Combine(prior, wand, SelMode.Subtract).GetCoverage(0, 0));
        Assert.Equal(32768, PrecisionSelection.Combine(prior, wand, SelMode.Intersect).GetCoverage(0, 0));
        Assert.Equal(0, PrecisionSelection.Combine(prior, wand, SelMode.Intersect).GetCoverage(2, 0));
        Assert.Equal(32767, PrecisionSelection.Combine(prior, wand, SelMode.Xor).GetCoverage(0, 0));
        Assert.Equal(32768, prior.GetCoverage(0, 0));
    }

    [Fact]
    public void WandAndUnclippedBucketUseTheSameMatchAndConnectedTraversal()
    {
        var random = new Random(2097);
        var source = HighDepthPng.Blank(41, 3);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
                source = PaintCell(source, x, y, x == 0 && y == 0 ? Color :
                    random.Next(5) < 4 ? Nearby : Boundary, Full);
        var selection = source.SelectMatching(0, 0, tolerance: 1, cancellationToken: Token);
        var bucket = source.FloodFill(0, 0, (0xFEDC, 0x13D1, 0xA420, 0xFFFA), tolerance: 1,
            cancellationToken: Token);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
                Assert.Equal(selection.GetCoverage(x, y) == Full, bucket.Pixel(x, y) != source.Pixel(x, y));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundsCancellationAndMaxToleranceAvoidDenseFullSelection(bool contiguous)
    {
        var source = HighDepthPng.Blank(HighDepthPng.MaxSide, HighDepthPng.MaxPixels / HighDepthPng.MaxSide);
        var selection = source.SelectMatching(source.Width - 1, source.Height - 1, tolerance: Full,
            contiguous: contiguous, cancellationToken: Token);
        Assert.True(selection.IsFull);
        Assert.Equal(Full, selection.GetCoverage(0, 0));
        Assert.Equal(0, selection.CountNewTileBytes(new HashSet<object>(ReferenceEqualityComparer.Instance)));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.SelectMatching(-1, 0, cancellationToken: Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.SelectMatching(0, source.Height, cancellationToken: Token));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => source.SelectMatching(0, 0, cancellationToken: canceled.Token));
    }

    private static HighDepthPng PaintCell(HighDepthPng source, int x, int y,
        (ushort R, ushort G, ushort B) pigment, ushort alpha)
    {
        var stroke = new HighDepthPng.PaintStroke(source, pigment, alpha, 1, erase: false);
        stroke.DrawSegment(x + .5, y + .5, x + .5, y + .5);
        return stroke.Image;
    }
}
