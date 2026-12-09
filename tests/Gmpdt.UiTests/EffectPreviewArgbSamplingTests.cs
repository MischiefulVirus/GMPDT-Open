// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Diagnostics;
using System.Drawing;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EffectPreviewArgbSamplingTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(17, 9, 0, 0, 17, 9, 17, 9)]  // complete 1:1
    [InlineData(27, 13, 3, 4, 17, 5, 17, 5)] // cropped 1:1, odd stride
    [InlineData(29, 19, 3, 5, 21, 13, 6, 4)] // fractional downscale
    [InlineData(35, 21, 11, 7, 24, 14, 15, 5)] // touching source bounds
    [InlineData(123, 33, 98, 21, 25, 12, 1, 1)] // smallest destination
    [InlineData(32, 16, 0, 0, 32, 16, 16, 8)] // nearest-neighbor tie
    [InlineData(13, 9, 1, 2, 7, 5, 18, 11)] // stretched
    public void BorrowedSamplingMatchesExactLegacyNearestPixelsAndDoesNotWriteTheSource(
        int w, int h, int left, int top, int rw, int rh, int dw, int dh)
    {
        var pixels = Fixture(w, h);
        var before = (int[])pixels.Clone();
        var bounds = new Rectangle(left, top, rw, rh);
        var size = new Size(dw, dh);
        using var expected = EffectPreviewArgbSampler.Sample(pixels, w, h, bounds, size, allowBorrow: false);
        using var borrowed = EffectPreviewArgbSampler.TryBorrow(pixels, w, h, bounds, size);
        if (BitConverter.IsLittleEndian)
            Assert.Equal(Px.Get(expected), Px.Get(Assert.IsType<Bitmap>(borrowed)));
        else Assert.Null(borrowed);
        Assert.Equal(before, pixels);
    }

    [Fact]
    public void BorrowedStorageCannotEscapeAndInvalidRequestsDeclineTheFastPath()
    {
        var bounds = new Rectangle(2, 2, 8, 5);
        var size = new Size(5, 4);
        int[] pixels = Fixture(12, 8);
        using var expected = EffectPreviewArgbSampler.Sample(pixels, 12, 8, bounds, size, allowBorrow: false);
        using var actual = EffectPreviewArgbSampler.Sample(pixels, 12, 8, bounds, size);
        Array.Clear(pixels);
        Assert.Equal(Px.Get(expected), Px.Get(actual));
        Assert.Null(EffectPreviewArgbSampler.TryBorrow(pixels, 11, 8, bounds, size));
        Assert.Null(EffectPreviewArgbSampler.TryBorrow(pixels, 12, 8, new Rectangle(11, 0, 2, 2), size));
    }

    [Fact]
    public void ResultStillCompositesAgainstMaskAndClippingWithExactSameOutput()
    {
        const int width = 23, height = 13;
        var bounds = new Rectangle(5, 3, 13, 9);
        var size = new Size(11, 5);
        using var basisBitmap = Px.Make(width, height);
        using var brushBitmap = Px.Make(width, height);
        using var topBitmap = Px.Make(width, height);
        Px.Set(basisBitmap, Fixture(width, height));
        var topPixels = Fixture(width, height);
        for (int i = 0; i < topPixels.Length; i++) topPixels[i] ^= 0x00485389;
        Px.Set(topBitmap, topPixels);
        Layer basis = new(basisBitmap, "Base") { Opacity = .69f };
        Layer brush = new(brushBitmap, "Paint")
        {
            Settings = new LayerSettings { Clipped = true },
            RasterMask = Enumerable.Range(0, width * height).Select(i => (byte)(i * 31)).ToArray(),
            Blend = BlendMode.Multiply,
        };
        Layer top = new(topBitmap, "Top") { Opacity = .5f, Blend = BlendMode.Screen };
        int[] exact = Fixture(width, height);
        for (int i = 0; i < exact.Length; i++) exact[i] ^= 0x734cf084;
        using var baseline = Render(false);
        using var candidate = Render(true);
        Assert.Equal(Px.Get(baseline), Px.Get(candidate));

        Bitmap Render(bool borrow)
        {
            using var sampledBase = CanvasViewport.Sample(basisBitmap, bounds, size);
            using var sampledBrush = EffectPreviewArgbSampler.Sample(exact, width, height, bounds, size, borrow);
            using var sampledTop = CanvasViewport.Sample(topBitmap, bounds, size);
            return Document.Compose(new[] { basis.View(sampledBase, bounds), brush.View(sampledBrush, bounds),
                top.View(sampledTop, bounds) }, size.Width, size.Height);
        }
    }

    [Fact]
    [Trait("Category", "OptInPerformance")]
    public void BenchmarkPreviewHandoffWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("GMPDT_BENCH_PREVIEW_ARGB") != "1" || !BitConverter.IsLittleEndian) return;
        const int w = 4096, h = 2304, count = 11;
        int[] exact = Fixture(w, h);
        using (var warmed = EffectPreviewArgbSampler.TryBorrow(exact, w, h, new Rectangle(0, 0, w, h), new Size(512, 288)))
            Assert.NotNull(warmed);

        foreach (var (name, bounds, size) in new[]
        {
            ("zoomed ROI", new Rectangle(1990, 700, 800, 600), new Size(512, 384)),
            ("fit", new Rectangle(0, 0, w, h), new Size(512, 288)),
        })
        {
            var baseline = new double[count + 2];
            var optimized = new double[count + 2];
            for (int j = 0; j < baseline.Length; j++)
            {
                // Alternate order so allocator warm-up favors neither path.
                if ((j & 1) == 0) { baseline[j] = Measure(false); optimized[j] = Measure(true); }
                else { optimized[j] = Measure(true); baseline[j] = Measure(false); }
            }
            double old = baseline.Skip(2).OrderBy(t => t).ElementAt(count / 2);
            double faster = optimized.Skip(2).OrderBy(t => t).ElementAt(count / 2);
            output.WriteLine($"{w}×{h} {name}, {size.Width}×{size.Height} viewport, {count} serial-frame median: "
                + $"legacy {old:F3} ms, borrowed {faster:F3} ms ({old / faster:F2}×).");
            output.WriteLine($"Eliminated {w * (long)h * 4:N0} bytes of full-size native staging per frame; "
                + "does not include filter computation, GPU readback, or layer compositing.");

            double Measure(bool allowBorrow)
            {
                long start = Stopwatch.GetTimestamp();
                using var image = EffectPreviewArgbSampler.Sample(exact, w, h, bounds, size, allowBorrow);
                return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
        }
    }

    private static int[] Fixture(int w, int h)
    {
        var values = new int[w * h];
        for (int i = 0; i < values.Length; i++)
        {
            uint x = unchecked((uint)(i + 1) * 0x9e3779b9u);
            // Explicitly include fully transparent hidden colors, one-code
            // opacity, ordinary partial alpha and fully opaque colors.
            uint alpha = (i % 5) switch { 0 => 0u, 1 => 0x01000000u, 2 => 0xff000000u, _ => x & 0xff000000u };
            values[i] = unchecked((int)(alpha | (x & 0x00ffffffu)));
        }
        return values;
    }
}
