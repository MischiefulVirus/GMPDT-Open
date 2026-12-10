// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class DatamoshMotionVectorTests
{
    [Theory]
    [InlineData(1, 1, 128, 600, -180, 100, 8, 100, 99999)]
    [InlineData(1, 23, 2, 15, 90, 70, 3, 85, 22)]
    [InlineData(31, 1, 16, 43, -170, 25, 8, 67, 42)]
    [InlineData(37, 29, 16, 55, 0, 55, 3, 85, 42)]
    [InlineData(33, 27, 2, 600, 180, 100, 8, 100, 99999)]
    [InlineData(165, 139, 128, 83, 95, 0, 1, 100, 1)]
    [InlineData(317, 263, 8, 32, -173, 77, 8, 51, 6904)]
    [InlineData(40, 37, 16, 0, 62, 40, 4, 85, 114)]
    [InlineData(40, 37, 16, 55, 62, 40, 4, 0, 114)]
    public void DatamoshMatchesOriginalPixelLoop(int width, int height, int block, int distance,
        int angle, int follow, int taps, int amount, int seed)
    {
        var source = Fixture(width * height);
        var original = (int[])source.Clone();
        var expected = Reference(source, width, height, block, distance, angle, follow / 100.0, taps, amount / 100.0, seed);
        var effect = Fx.FindEffect("Datamosh Motion Vectors");
        Assert.NotNull(effect);
        var result = Fx.RenderEffect(effect, source, width, height,
            [block, distance, angle, follow, taps, amount, seed], null, TestContext.Current.CancellationToken);

        Assert.NotSame(source, result);
        Assert.Equal(original, source);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void CancelledDatamoshDoesNotReturnPartialOutputOrWriteSource()
    {
        var source = Fixture(289 * 233);
        var original = (int[])source.Clone();
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var effect = Fx.FindEffect("Datamosh Motion Vectors");
        Assert.Throws<OperationCanceledException>(() => Fx.RenderEffect(effect, source, 289, 233,
            [128, 600, 57, 40, 8, 100, 42], null, stop.Token));
        Assert.Equal(original, source);
    }

    private static int[] Fixture(int area)
    {
        uint state = 0x89988837;
        var pixels = new int[area];
        for (int i = 0; i < pixels.Length; i++)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            // Mix opaque, translucent, and fully transparent pixels with hidden RGB.
            pixels[i] = unchecked((int)(i % 5 == 0 ? state & 0xffffffu : i % 5 == 1 ? state | 0xff000000u : state));
        }
        return pixels;
    }

    // Deliberately keep the original scalar tap math and pixel-index clamping here.
    // The production implementation may cache taps/indexes but must not change the pixels.
    private static int[] Reference(int[] source, int w, int h, int block, double distance,
        double degrees, double follow, int taps, double amount, int seed)
    {
        if (amount == 0 || distance == 0) return (int[])source.Clone();
        var dest = new int[source.Length];
        double angle = degrees * Math.PI / 180, dx = Math.Cos(angle), dy = Math.Sin(angle);
        int columns = (w + block - 1) / block, rows = (h + block - 1) / block;
        for (int by = 0; by < rows; by++)
        for (int bx = 0; bx < columns; bx++)
        {
            int left = bx * block, top = by * block, right = Math.Min(left + block, w), bottom = Math.Min(top + block, h);
            var edge = Sobel(source, w, h, Math.Min(left + block / 2, w - 1), Math.Min(top + block / 2, h - 1));
            double length = Math.Sqrt(edge.X * edge.X + edge.Y * edge.Y);
            double turn = follow * Math.Min(1, length / 45);
            double tangent = edge.X * dy - edge.Y * dx < 0 ? -1 : 1;
            double nx = SignedNoise(seed, bx / 3, by / 2, 1), ny = SignedNoise(seed, bx / 3, by / 2, 2);
            double vx = distance * ((dx * .58 + nx * .75) * (1 - turn) - tangent * turn * edge.Y / Math.Max(1, length));
            double vy = distance * ((dy * .58 + ny * .42) * (1 - turn) + tangent * turn * edge.X / Math.Max(1, length));
            double mix = amount * (.45 + .55 * Chance(seed, bx / 2, by / 2, 5));
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                int pixel = At(source, w, h, x + (int)Math.Round(vx), y + (int)Math.Round(vy));
                for (int tap = 1; tap < taps; tap++)
                {
                    double sweep = 1 - .8 * tap / taps;
                    int echo = At(source, w, h, x + (int)Math.Round(vx * sweep), y + (int)Math.Round(vy * sweep));
                    pixel = Px.Lerp(pixel, echo, 120 / (tap + 1));
                }
                int i = y * w + x;
                dest[i] = Px.Lerp(source[i], pixel, Math.Clamp((int)(255 * mix + .5), 0, 255));
            }
        }
        return dest;
    }

    private static int At(int[] source, int w, int h, int x, int y) =>
        source[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];

    private static float Luma(int c) => .299f * ((c >> 16) & 255) + .587f * ((c >> 8) & 255) + .114f * (c & 255);

    private static (double X, double Y) Sobel(int[] source, int w, int h, int x, int y)
    {
        double tl = Luma(At(source, w, h, x - 1, y - 1)), tr = Luma(At(source, w, h, x + 1, y - 1));
        double bl = Luma(At(source, w, h, x - 1, y + 1)), br = Luma(At(source, w, h, x + 1, y + 1));
        return ((tr + 2 * Luma(At(source, w, h, x + 1, y)) + br - tl - 2 * Luma(At(source, w, h, x - 1, y)) - bl) / 4,
            (bl + 2 * Luma(At(source, w, h, x, y + 1)) + br - tl - 2 * Luma(At(source, w, h, x, y - 1)) - tr) / 4);
    }

    private static float Chance(int seed, int x, int y, int lane)
    {
        unchecked
        {
            uint value = (uint)seed + (uint)x * 0x9e3779b9u + (uint)y * 0x85ebca6bu + (uint)lane * 0xc2b2ae35u;
            value = (value ^ (value >> 16)) * 0x7feb352du;
            value = (value ^ (value >> 15)) * 0x846ca68bu;
            return ((value ^ (value >> 16)) >> 8) / 16777216f;
        }
    }

    private static float SignedNoise(int seed, int x, int y, int lane) => 2 * Chance(seed, x, y, lane) - 1;
}
