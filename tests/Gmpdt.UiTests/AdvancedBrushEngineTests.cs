// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AdvancedBrushEngineTests
{
    private static BrushPresetRaster Raster(SD.Bitmap bitmap, BrushPreset brush, double opacity = 1,
        bool presetPressure = false, PenPressureSettings pen = default) =>
        new(bitmap, bitmap.Width, bitmap.Height, brush, SD.Color.Blue, SD.Color.Orange,
            12, 100, opacity, false, pressure: pen, usePresetPressure: presetPressure);

    [Fact]
    public void Preset_Pressure_Floors_And_Override_Only_Apply_To_Pen_Input()
    {
        var brush = new BrushPreset("Floor", Advanced: new BrushAdvancedSettings(PressureSize: true,
            PressureOpacity: true, PressureCurve: 2, MinimumWidth: .5f, MinimumOpacity: .2f));
        using var pen = Px.Make(32, 32);
        using var mouse = Px.Make(32, 32);
        var at = new SD.PointF(16.5f, 16.5f);
        Raster(pen, brush, presetPressure: true).Add(at, 0);
        Raster(mouse, brush).Add(at, 0);
        Assert.InRange(pen.GetPixel(16, 16).A, 50, 52);
        Assert.Equal(0, pen.GetPixel(21, 16).A);
        Assert.Equal(255, mouse.GetPixel(21, 16).A);
    }

    [Fact]
    public void Speed_Modulates_Width_And_Opacity_Independently()
    {
        var brush = new BrushPreset("Fast", Advanced: new BrushAdvancedSettings(SpeedWidth: -.6f, SpeedOpacity: -.5f));
        using var slow = Px.Make(32, 32);
        using var fast = Px.Make(32, 32);
        var at = new SD.PointF(16.5f, 16.5f);
        Raster(slow, brush).Add(at);
        Raster(fast, brush).Add(at, speed: 1);
        Assert.Equal(255, slow.GetPixel(21, 16).A);
        Assert.Equal(0, fast.GetPixel(21, 16).A);
        Assert.InRange(fast.GetPixel(16, 16).A, 127, 128);
    }

    [Fact]
    public void Flow_Builds_With_Overlapping_Dabs_Without_Exceeding_Stroke_Opacity()
    {
        var brush = new BrushPreset("Flow", Advanced: new BrushAdvancedSettings(Flow: .25f));
        using var bitmap = Px.Make(50, 50);
        var raster = Raster(bitmap, brush, opacity: .5);
        raster.Add(new SD.PointF(20.5f, 20.5f));
        int first = bitmap.GetPixel(20, 20).A;
        Assert.InRange(first, 31, 33);
        raster.Add(new SD.PointF(29.5f, 20.5f));
        raster.Add(new SD.PointF(20.5f, 20.5f));
        Assert.InRange(bitmap.GetPixel(20, 20).A, first + 1, 128);
    }

    [Fact]
    public void End_Taper_Replaces_Live_Pixels_Without_Losing_Preexisting_Pixels()
    {
        var brush = new BrushPreset("Flick", Advanced: new BrushAdvancedSettings(EndTaper: 1, EndTaperLength: 2));
        using var bitmap = Px.Make(90, 32);
        bitmap.SetPixel(73, 19, SD.Color.Lime);
        var raster = Raster(bitmap, brush);
        raster.Add(new SD.PointF(10.5f, 16.5f));
        for (int x = 12; x <= 74; x += 2) raster.Add(new SD.PointF(x + .5f, 16.5f));
        Assert.Equal(SD.Color.Blue.ToArgb(), bitmap.GetPixel(73, 19).ToArgb());
        raster.Finish();
        Assert.Equal(SD.Color.Lime.ToArgb(), bitmap.GetPixel(73, 19).ToArgb());
        Assert.Equal(SD.Color.Blue.ToArgb(), bitmap.GetPixel(24, 19).ToArgb());
    }

    [Fact]
    public void Material_Tips_Are_Full_Color_Ordered_And_Can_Be_Tinted()
    {
        var brush = new BrushPreset("Materials", DefaultSpacing: 100, Materials: new[]
        {
            new BrushMaterial(1, 1, new byte[] { 255, 0, 0, 255 }),
            new BrushMaterial(1, 1, new byte[] { 0, 255, 0, 255 }, Tint: true),
        });
        using var bitmap = Px.Make(60, 28);
        var raster = Raster(bitmap, brush);
        raster.Add(new SD.PointF(12.5f, 12.5f));
        raster.Add(new SD.PointF(36.5f, 12.5f));
        Assert.Equal(SD.Color.Red.ToArgb(), bitmap.GetPixel(12, 12).ToArgb());
        Assert.Equal(SD.Color.Blue.ToArgb(), bitmap.GetPixel(24, 12).ToArgb());
        Assert.Equal(SD.Color.Red.ToArgb(), bitmap.GetPixel(36, 12).ToArgb());
    }

    [Fact]
    public void Seeded_Material_Order_Renders_Identically_After_Preset_Round_Trip()
    {
        var brush = new BrushPreset("Seeded", Seed: 427, DefaultSpacing: 50,
            Materials: new[]
            {
                new BrushMaterial(1, 1, new byte[] { 255, 0, 0, 255 }),
                new BrushMaterial(1, 1, new byte[] { 0, 255, 0, 255 }),
                new BrushMaterial(1, 1, new byte[] { 0, 0, 255, 255 }),
            }, MaterialOrder: BrushMaterialOrder.SeededRandom,
            Advanced: new BrushAdvancedSettings(PressureCurve: 1.5f, SpeedSpacing: .35f));
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-advanced-preset-{Guid.NewGuid():N}.json");
        try
        {
            brush.Save(path);
            var reopened = BrushPreset.Load(path);
            Assert.Equal(brush.Advanced, reopened.Advanced);
            Assert.Equal(brush.MaterialOrder, reopened.MaterialOrder);
            Assert.Equal(Render(brush), Render(reopened));
        }
        finally { File.Delete(path); }

        static int[] Render(BrushPreset preset)
        {
            using var bitmap = Px.Make(120, 40);
            var raster = Raster(bitmap, preset);
            for (int x = 8; x <= 112; x += 2) raster.Add(new SD.PointF(x + .5f, 20.5f), speed: .5f);
            raster.Finish();
            return Px.Get(bitmap);
        }
    }

    [Fact]
    public void Round_Outline_Can_Swap_Colors_And_Keep_The_Stroke_Fill()
    {
        using var bitmap = Px.Make(60, 40);
        var brush = new BrushPreset("Plated Ink",
            Advanced: new BrushAdvancedSettings(Outline: .35f, SwapOutlineColors: true));
        var raster = Raster(bitmap, brush);
        raster.Add(new SD.PointF(12.5f, 20.5f));
        raster.Add(new SD.PointF(47.5f, 20.5f));
        Assert.Equal(SD.Color.Orange.ToArgb(), bitmap.GetPixel(30, 20).ToArgb());
        Assert.Equal(SD.Color.Blue.ToArgb(), bitmap.GetPixel(30, 25).ToArgb());
        Assert.Equal(0, bitmap.GetPixel(30, 27).A);
    }

    [Fact]
    public void Stacked_Passes_Keep_Blend_Order_Clip_And_Overall_Opacity()
    {
        using var bitmap = Px.Make(80, 50);
        var preset = new BrushPreset("Triple", Advanced: new BrushAdvancedSettings(Passes: new[]
        {
            new BrushPass(Width: .6f, OffsetX: .5f), // Orange at x=26.5.
            new BrushPass(Width: 2, OffsetX: .3f, Blend: BrushPassBlend.Screen, ClipToBase: true),
        }));
        var raster = Raster(bitmap, preset, opacity: .5);
        raster.Add(new SD.PointF(20.5f, 25.5f));
        // Clipped screen overlay does not create exterior alpha, and the whole
        // brush retains the same opacity cap after composing three passes.
        var center = bitmap.GetPixel(20, 25);
        Assert.True(center.R > 200 && center.B > 200);
        Assert.InRange(center.A, 127, 128);
        var offset = bitmap.GetPixel(28, 25);
        Assert.Equal(SD.Color.Orange.R, offset.R);
        Assert.Equal(SD.Color.Orange.B, offset.B);
        Assert.Equal(0, bitmap.GetPixel(32, 25).A);
    }

    [Fact]
    public void Oversized_Png_Tip_Is_Rejected_By_Header_Before_Decode()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-large-tip-{Guid.NewGuid():N}.png");
        byte[] header = { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82,
            0, 16, 0, 0, 0, 16, 0, 0 };
        try
        {
            File.WriteAllBytes(path, header);
            Assert.Contains("4096", Assert.Throws<InvalidDataException>(() => BrushMaterial.FromImage(path)).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Malformed_Material_Is_Not_Executable_And_Is_Rejected_As_Data()
    {
        Assert.Throws<InvalidDataException>(() => BrushMaterial.Validate(new[] { new BrushMaterial(2, 2, new byte[12]) }));
        Assert.Throws<InvalidDataException>(() => BrushMaterial.Validate(new BrushMaterial[BrushMaterial.MaxCount + 1]));
    }
}
