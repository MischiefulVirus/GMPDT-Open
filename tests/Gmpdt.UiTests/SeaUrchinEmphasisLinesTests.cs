// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Linq;
using System.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SeaUrchinEmphasisLinesTests
{
    [Fact]
    public void SeededTransparentOutputIsRepeatableAndOpacityDoesNotBuildUpAtOverlaps()
    {
        const int width = 321, height = 257; // also exercises the parallel path
        const int ink = unchecked((int)0xB9442299);
        var options = SeaUrchinEmphasisLines.Options.Default with { Seed = -1234567, InkArgb = ink, Opacity = .6 };
        var first = Overlay(width, height, options);
        var repeated = Overlay(width, height, options);
        Assert.Equal(first, repeated);
        var shiftedSeed = Overlay(width, height, options with { Seed = 1234567 });
        Assert.False(first.SequenceEqual(shiftedSeed));
        Assert.Contains(first, p => p == 0);
        Assert.Contains(first, p => Alpha(p) > 70);
        Assert.All(first, pixel =>
        {
            Assert.InRange(Alpha(pixel), 0, 111);
            if (Alpha(pixel) != 0) Assert.Equal(ink & 0xFFFFFF, pixel & 0xFFFFFF);
        });
    }

    [Fact]
    public void TheClearCircularSubjectOpeningMovesWithTheIndependentCenterControls()
    {
        const int width = 229, height = 151;
        var opt = SeaUrchinEmphasisLines.Options.Default with { CenterX = .27, CenterY = .74, Opening = .55 };
        var moved = Overlay(width, height, opt);
        double cx = (width - 1) * opt.CenterX, cy = (height - 1) * opt.CenterY;
        double radius = height * .5 * opt.Opening;
        int clearCount = 0, inkOutside = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double distance2 = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                if (distance2 <= radius * radius)
                {
                    Assert.Equal(0, moved[y * width + x]);
                    clearCount++;
                }
                else if (Alpha(moved[y * width + x]) > 0) inkOutside++;
            }
        Assert.True(clearCount > 4500);
        Assert.True(inkOutside > 450);
        var centered = Overlay(width, height, opt with { CenterX = .5, CenterY = .5 });
        Assert.False(moved.SequenceEqual(centered));
    }

    [Fact]
    public void TaperLengthVariabilityAndDensityHaveDistinctVisibleEffects()
    {
        const int width = 301, height = 241;
        var options = SeaUrchinEmphasisLines.Options.Default with
        {
            Seed = 517, CenterX = .5, CenterY = .5, WidthPixels = 3.75, Opening = .36,
            Density = 48, Opacity = 1, Taper = 0, LengthVariation = 0,
        };
        var uniform = Overlay(width, height, options);
        var tapered = Overlay(width, height, options with { Taper = 1 });
        var varied = Overlay(width, height, options with { LengthVariation = 1 });
        var denser = Overlay(width, height, options with { Density = 96 });
        double opening = height * .5 * options.Opening;
        long earlyUniform = InkInRing(uniform, opening + 3, opening + 13);
        Assert.True(earlyUniform > 15_000);
        Assert.True(InkInRing(tapered, opening + 3, opening + 13) < earlyUniform * .55);
        Assert.True(InkInRing(varied, opening + 3, opening + 13) < earlyUniform * .55);
        Assert.True(InkInRing(denser, opening + 24, opening + 43) > InkInRing(uniform, opening + 24, opening + 43) * 1.2);
        Assert.False(tapered.SequenceEqual(varied));

        long InkInRing(int[] image, double minimum, double maximum)
        {
            long ink = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double dx = x - (width - 1) * .5, dy = y - (height - 1) * .5;
                    double r2 = dx * dx + dy * dy;
                    if (r2 >= minimum * minimum && r2 <= maximum * maximum)
                        ink += Alpha(image[y * width + x]);
                }
            return ink;
        }
    }

    [Fact]
    public void DrawingOverExistingSourceMatchesStraightAlphaAndDoesNotOverwriteClearRegion()
    {
        const int width = 145, height = 119;
        int backdrop = unchecked((int)0x804027A3), hidden = 0x00FE9BA7;
        var input = Enumerable.Range(0, width * height).Select(i => (i & 1) == 0 ? backdrop : hidden).ToArray();
        var opt = SeaUrchinEmphasisLines.Options.Default with { InkArgb = unchecked((int)0x905EB010), Opacity = .79 };
        var overlay = Overlay(width, height, opt);
        var result = OnSource(input, width, height, opt);
        Assert.NotSame(input, result);
        int covered = 0, blank = 0;
        for (int i = 0; i < result.Length; i++)
        {
            int under = (i & 1) == 0 ? backdrop : hidden;
            Assert.Equal(under, input[i]);
            if (Alpha(overlay[i]) > 0) { covered++; Assert.Equal(ReferenceOver(under, overlay[i]), result[i]); }
            else { blank++; Assert.Equal(under, result[i]); }
        }
        Assert.True(covered > 100);
        Assert.True(blank > 100);
    }

    [Fact]
    public void BoundsAndCancellationAreExplicitAndDegenerateSizesAreSafe()
    {
        var settings = SeaUrchinEmphasisLines.Options.Default;
        Assert.Throws<ArgumentException>(() => Overlay(4097, 4097, settings));
        Assert.Throws<ArgumentException>(() => OnSource(new int[1], 8, 8, settings));
        Assert.Throws<ArgumentOutOfRangeException>(() => Overlay(4, 4, settings with { Density = 257 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Overlay(4, 4, settings with { CenterX = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Overlay(4, 4, settings with { WidthPixels = 0 }));
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        Assert.Throws<OperationCanceledException>(() => SeaUrchinEmphasisLines.RenderOverlay(16, 16, settings, aborted.Token));
        Assert.Equal(new[] { 0 }, Overlay(1, 1, settings));
        Assert.Equal(128, Overlay(1, 128, settings).Length);
        var source = new[] { unchecked((int)0x80CAFA12) };
        Assert.Equal(source, OnSource(source, 1, 1, settings with { Opacity = 0 }));
    }

    private static int[] Overlay(int width, int height, SeaUrchinEmphasisLines.Options options) =>
        SeaUrchinEmphasisLines.RenderOverlay(width, height, options, TestContext.Current.CancellationToken);

    private static int[] OnSource(int[] source, int width, int height, SeaUrchinEmphasisLines.Options options) =>
        SeaUrchinEmphasisLines.RenderOver(source, width, height, options, TestContext.Current.CancellationToken);

    private static int Alpha(int pixel) => (int)((uint)pixel >> 24);

    private static int ReferenceOver(int destination, int source)
    {
        decimal sourceAlpha = Alpha(source) / 255m;
        decimal destinationAlpha = Alpha(destination) / 255m;
        decimal alpha = sourceAlpha + destinationAlpha * (1 - sourceAlpha);
        if (alpha == 0) return destination;
        return (Round(alpha * 255) << 24) | (Sample(16) << 16) | (Sample(8) << 8) | Sample(0);

        int Sample(int shift)
        {
            int sourceSample = (source >> shift) & 255, destSample = (destination >> shift) & 255;
            return Round((sourceSample * sourceAlpha + destSample * destinationAlpha * (1 - sourceAlpha)) / alpha);
        }

        static int Round(decimal value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }
}
