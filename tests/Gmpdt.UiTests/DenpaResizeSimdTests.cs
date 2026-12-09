// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class DenpaResizeSimdTests
{
    [Theory]
    [InlineData(59, 31, 97, 89)]
    [InlineData(15, 19, 65, 45)]
    [InlineData(1, 7, 61, 17)]
    [InlineData(7, 1, 19, 87)]
    [InlineData(327, 221, 644, 483)] // exercises parallel and non-dyadic resizing
    public void CpuPathsMatchPackedPixelsAcrossDimensionsAndAlpha(int sw, int sh, int dw, int dh)
    {
        var source = new int[sw * sh];
        var random = new Random(82711);
        for (int i = 0; i < source.Length; i++)
        {
            int rgb = random.Next(1 << 24);
            int alpha = i % 7 == 0 ? 0 : i % 13 == 0 ? 1 : random.Next(256);
            source[i] = unchecked(rgb | (alpha << 24));
        }

        int[] original = (int[])source.Clone();
        int[] scalar = Fx.PsychResizePremultipliedCpu(source, sw, sh, dw, dh, allowSimd: false);
        int[] fast = Fx.PsychResizePremultipliedCpu(source, sw, sh, dw, dh);
        Assert.Equal(scalar, fast);
        Assert.Equal(original, source);
        Assert.NotSame(source, fast);
    }

    [Theory]
    [InlineData(0x01ff0000u, 0x000000ffu, 0u)]
    [InlineData(0xfffe00ffu, 0xffff00ffu, 0xffff00ffu)]
    [InlineData(0xffff0000u, 0x0000ffffu, 0x80ff0000u)]
    [InlineData(0xffffffffu, 0xffffffffu, 0xffffffffu)]
    public void ThresholdTiesAndTransparencyUseTheReferenceRules(uint first, uint second, uint expected)
    {
        int[] source = [unchecked((int)first), unchecked((int)second)];
        int[] fast = Fx.PsychResizePremultipliedCpu(source, 2, 1, 1, 1);
        Assert.Equal(unchecked((int)expected), fast[0]);
        Assert.Equal(Fx.PsychResizePremultipliedCpu(source, 2, 1, 1, 1, allowSimd: false), fast);
    }

    [Fact]
    public void IdentityClonesHiddenRgbAndLeavesSourceAlone()
    {
        int[] source = [0x000000ff, 0x007f3300, -1];
        int[] fast = Fx.PsychResizePremultipliedCpu(source, 3, 1, 3, 1);
        Assert.Equal(source, fast);
        Assert.NotSame(source, fast);
        fast[0] = 0;
        Assert.Equal(255, source[0]);
    }
    [Fact]
    public void RegisteredEffectStillResizesAndPreservesSelectionAndOriginalAlpha()
    {
        const int width = 272, height = 155;
        var effect = Assert.Single(Fx.Effects, item => item.Name == "Contradictory Illumination");
        double[] values = effect.Ps.Select(parameter => parameter.Def).ToArray();
        var mask = new byte[width * height];
        var source = new int[mask.Length];
        for (int i = 0; i < source.Length; i++)
        {
            int x = i % width, y = i / width;
            mask[i] = x < width / 2 ? (byte)0 : (byte)255;
            source[i] = unchecked(((i % 19 == 0 ? 0 : 0xa0) << 24) | ((x & 255) << 16) |
                ((y & 255) << 8) | ((x * y) & 255));
        }
        int[] original = (int[])source.Clone();
        int[] result = Fx.RenderEffect(effect, source, width, height, values, mask, default);
        Assert.Equal(original, source);
        Assert.Equal(source.Length, result.Length);
        bool changed = false;
        for (int i = 0; i < source.Length; i++)
        {
            Assert.Equal((uint)source[i] >> 24, (uint)result[i] >> 24);
            if (mask[i] == 0 || ((uint)source[i] >> 24) == 0)
                Assert.Equal(source[i], result[i]);
            else
                changed |= source[i] != result[i];
        }
        Assert.True(changed);
    }
}
