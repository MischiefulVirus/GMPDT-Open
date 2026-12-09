// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class MotionIllustrationEffectTests
{
    [Fact]
    public void RadialChannelSplitMovesRedAndBlueOppositelyAroundIndependentPivot()
    {
        const int w = 17, h = 9;
        var source = Enumerable.Range(0, w * h)
            .Select(i => Argb(128, 10 + (i % w) * 10, 25 + (i % w) * 5, 10 + (i % w) * 10))
            .ToArray();
        var effect = Effect("Radial Chromatic Aberration");
        var output = effect.Run(source, w, h, [6, 25, 75, 0]);
        int pivot = 6 * w + 4, left = pivot - 3, right = pivot + 3;
        Assert.Equal(source[pivot], output[pivot]);
        Assert.True(R(output[right]) < R(source[right]));
        Assert.True(B(output[right]) > B(source[right]));
        Assert.True(R(output[left]) > R(source[left]));
        Assert.True(B(output[left]) < B(source[left]));
        Assert.Equal(source[right] & unchecked((int)0xFF00FF00), output[right] & unchecked((int)0xFF00FF00));
        Assert.Equal(source, effect.Run(source, w, h, [0, 25, 75, 100]));
        var reversed = effect.Run(source, w, h, [-6, 25, 75, 0]);
        Assert.Equal(R(output[right]), B(reversed[right]));
    }

    [Fact]
    public void ArcBlurSpreadsAlongTheArcWithoutPullingFromTheCenterOrTransparentRgb()
    {
        const int w = 25, h = 25;
        var source = Enumerable.Repeat(Argb(0, 0, 200, 250), w * h).ToArray();
        source[12 * w + 20] = Argb(255, 255, 0, 0);
        var effect = Effect("Concentric Blur");
        var output = effect.Run(source, w, h, [100, 50, 50, 33]);
        Assert.Equal(source[12 * w + 12], output[12 * w + 12]);
        Assert.True(A(output[15 * w + 19]) > 0);
        Assert.Equal(Argb(0, 255, 0, 0), output[15 * w + 19] & 0xFFFFFF);
        Assert.Equal(0, A(output[12 * w + 16]));
        Assert.Equal(source, effect.Run(source, w, h, [0, 50, 50, 13]));
    }

    [Fact]
    public void StreakBlurSamplesOutwardWithSelectionAndDoesNotSmearPerpendicular()
    {
        const int w = 21, h = 9;
        var source = new int[w * h];
        int pivot = 4 * w + 5, painted = 4 * w + 13, streak = 4 * w + 10;
        source[painted] = Argb(255, 175, 50, 25);
        var effect = Effect("Radial Streak Blur");
        var values = new double[] { 100, 25, 50, 0, 33 };
        var output = effect.Run(source, w, h, values);
        Assert.True(A(output[streak]) > 0);
        Assert.Equal(0, A(output[streak - w]));
        Assert.Equal(0, A(output[painted + 2]));
        Assert.Equal(source[pivot], output[pivot]);
        var mask = new byte[w * h];
        mask[streak] = 255;
        var selected = Fx.RenderEffect(effect, source, w, h, values, mask, default);
        Assert.Equal(output[streak], selected[streak]);
        Assert.Equal(source[painted], selected[painted]);
        Assert.Equal(2, selected.Count(pixel => A(pixel) > 0));
    }

    [Fact]
    public void SpiralRendersOnEmptyLayerWithClearCenterAndUsesInkAlpha()
    {
        const int w = 64, h = 64;
        var source = new int[w * h];
        var effect = Effect("Spiral Speed Lines");
        Assert.True(effect.DrawsOnEmptyLayer);
        var values = new double[] { 12, 150, 35, 3, 50, 50, 50, Argb(128, 100, 220, 90) };
        var output = effect.Run(source, w, h, values);
        Assert.Equal(0, output[32 * w + 32]);
        Assert.Equal(0, output[38 * w + 37]);
        Assert.Contains(output, c => A(c) == 64);
        Assert.All(output.Where(c => A(c) > 0), c =>
        {
            Assert.InRange(A(c), 1, 64);
            Assert.Equal(Argb(0, 100, 220, 90), c & 0xFFFFFF);
        });
        values[1] = -150;
        Assert.False(output.SequenceEqual(effect.Run(source, w, h, values)));
    }

    private static Effect Effect(string name) => Assert.Single(Fx.Effects, e => e.Name == name);
    private static int Argb(int a, int r, int g, int b) => (a << 24) | (r << 16) | (g << 8) | b;
    private static int A(int argb) => argb >>> 24;
    private static int R(int argb) => (argb >>> 16) & 255;
    private static int B(int argb) => argb & 255;
}
