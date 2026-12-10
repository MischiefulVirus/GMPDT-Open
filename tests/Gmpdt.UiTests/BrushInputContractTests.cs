// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class BrushInputContractTests
{
    private static readonly BrushResponseCurve Descending = new(1, .75f, .5f, .25f, 0);

    [Fact]
    public void StationaryPressureReleaseCanIncreaseOpacityWithoutAddingFlowOnIdenticalSamples()
    {
        using var bitmap = Px.Make(32, 32);
        var preset = new BrushPreset("Inverse opacity", Advanced: new BrushAdvancedSettings(
            Flow: .5f, InputCurves: new(PressureOpacity: Descending)));
        var brush = new BrushPresetRaster(bitmap, 32, 32, preset, SD.Color.Black, SD.Color.White,
            16, 100, 1, false, usePresetPressure: true);
        var at = new SD.PointF(16.5f, 16.5f);

        brush.Add(at, 1);
        Assert.Equal(0, bitmap.GetPixel(16, 16).A);
        brush.Add(at, .25f);
        var alpha = bitmap.GetPixel(16, 16).A;
        Assert.InRange((int)alpha, 95, 97); // One half-flow dab at 75% opacity.
        brush.Add(at, .25f);
        Assert.Equal(alpha, bitmap.GetPixel(16, 16).A);
    }

    [Fact]
    public void StationaryPressureReleaseCanWidenAnInverseNib()
    {
        using var bitmap = Px.Make(32, 32);
        var preset = new BrushPreset("Inverse width", Advanced: new BrushAdvancedSettings(
            InputCurves: new(PressureSize: Descending)));
        var brush = new BrushPresetRaster(bitmap, 32, 32, preset, SD.Color.Red, SD.Color.White,
            20, 100, 1, false, usePresetPressure: true);
        var at = new SD.PointF(16.5f, 16.5f);

        brush.Add(at, 1);
        Assert.Equal(0, bitmap.GetPixel(21, 16).A);
        brush.Add(at, .25f);
        Assert.Equal(255, bitmap.GetPixel(21, 16).A);
    }

    [Theory]
    [InlineData(255, 128)]
    [InlineData(128, 64)]
    [InlineData(0, 0)]
    public void AutomationColorStampUsesTipCoverageAndForegroundAlphaExactlyOnce(int inkAlpha, int expected)
    {
        using var bitmap = Px.Make(32, 32);
        var material = new BrushMaterial(1, 1, new byte[] { 0, 255, 0, 128 }, Tint: false);
        var preset = new BrushPreset("Color stamp", Materials: new[] { material });
        var brush = new BrushPresetRaster(bitmap, 32, 32, preset, SD.Color.FromArgb(inkAlpha, 255, 0, 0),
            SD.Color.White, 10, 100, 1, false, automation: new(1, null, false, false));

        brush.Add(new SD.PointF(16.5f, 16.5f));
        brush.Finish();
        var pixel = bitmap.GetPixel(16, 16);
        Assert.Equal(expected, (int)pixel.A);
        if (expected != 0)
            Assert.Equal(0x00ff00, pixel.ToArgb() & 0xffffff); // Color comes from the untinted tip.
    }
}
