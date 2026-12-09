// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PackedArgbBoxBlurTests
{
    [Theory]
    [InlineData(1, 1, 20)]
    [InlineData(1, 41, 3)]
    [InlineData(53, 1, 20)]
    [InlineData(3, 5, 20)]
    [InlineData(29, 37, 1)]
    [InlineData(128, 17, 20)]
    [InlineData(129, 19, 3)]
    [InlineData(257, 13, 20)]
    [InlineData(131, 27, 127)]
    public void RollingWindowMatchesOriginalTwoPassPixels(int width, int height, int radius)
    {
        var source = new int[width * height];
        var random = new Random(0x901d);
        for (int i = 0; i < source.Length; i++)
        {
            source[i] = unchecked((int)random.NextInt64(0, 1L << 32));
            if (i % 3 == 0) source[i] &= 0x00ffffff; // deliberately retain hidden RGB
        }
        var original = (int[])source.Clone();
        var result = PackedArgbBoxBlur.Apply(source, width, height, radius, TestContext.Current.CancellationToken);
        Assert.Equal(Reference(source, width, height, radius), result);
        Assert.Equal(original, source);
        Assert.NotSame(source, result);
    }

    [Fact]
    public void ClampedEdgesMixHiddenStraightColorInsteadOfPaddingWithZerosOrPremultiplying()
    {
        int[] src = { 0x00010203, unchecked((int)0xff9cacbc) };
        var isolated = PackedArgbBoxBlur.Apply(src, 1, 2, 1, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 0x55343a40, unchecked((int)0xaa68737e) }, isolated);
        int[] transparent = { 0x00ff0080 };
        Assert.Equal(transparent, PackedArgbBoxBlur.Apply(transparent, 1, 1, 20, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void TruncatesEachPassRatherThanOnceAfterFullSquareAverage()
    {
        // The center sees row sums 2, 2, 5. A full-square average would be 9/9 = 1,
        // but the original horizontal values are 0, 0, 1 then vertical yields 1/3 = 0.
        int[] source = { 0,0,2, 0,0,2, 0,0,5 };
        var result = PackedArgbBoxBlur.Apply(source, 3, 3, 1, TestContext.Current.CancellationToken);
        Assert.Equal(0, result[4]);
        Assert.Equal(Reference(source, 3, 3, 1), result);
    }

    [Fact]
    public void CancellationAndGeometryGuardsDoNotMutateSource()
    {
        int[] source = { 1,2,3,4 };
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => PackedArgbBoxBlur.Apply(source, 2, 2, 1, cancel.Token));
        Assert.Throws<ArgumentException>(() => PackedArgbBoxBlur.Apply(source, 3, 2, 1, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentOutOfRangeException>(() => PackedArgbBoxBlur.Apply(source, 2, 2, 128, TestContext.Current.CancellationToken));
        Assert.Empty(PackedArgbBoxBlur.Apply(Array.Empty<int>(), 0, 4, 1, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { 1,2,3,4 }, source);
    }

    // Independent dense reference for the pre-optimization Core.cs kernel.
    private static int[] Reference(int[] source, int width, int height, int radius)
    {
        int[] tmp = new int[source.Length], result = new int[source.Length];
        Pass(source, tmp, vertical: false);
        Pass(tmp, result, vertical: true);
        return result;

        void Pass(int[] input, int[] output, bool vertical)
        {
            int count = radius * 2 + 1;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int r = 0, g = 0, b = 0, a = 0;
                for (int tap = -radius; tap <= radius; tap++)
                {
                    int sx = vertical ? x : Math.Clamp(x + tap, 0, width - 1);
                    int sy = vertical ? Math.Clamp(y + tap, 0, height - 1) : y;
                    uint p = unchecked((uint)input[sy * width + sx]);
                    b += (int)(p & 255);
                    g += (int)((p >> 8) & 255);
                    r += (int)((p >> 16) & 255);
                    a += (int)(p >> 24);
                }
                output[y * width + x] = (a / count) << 24 | (r / count) << 16 | (g / count) << 8 | b / count;
            }
        }
    }
}
