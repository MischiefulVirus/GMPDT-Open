// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class IndependentBrushPassTests
{
    [Fact]
    public void Image_And_Round_Overlays_Have_Their_Own_Arc_Length_Spacing()
    {
        var preset = Preset(
            new BrushPass(Width: .5f, OffsetY: -1) { Tip = Material(255, 0, 0), SpacingPercent = 350 },
            new BrushPass(Width: .5f, OffsetY: 1) { SpacingPercent = 180 });
        using var largeEvent = Px.Make(100, 80);
        using var smallEvents = Px.Make(100, 80);
        Draw(largeEvent, preset, 64);
        Draw(smallEvents, preset, 1);
        Assert.Equal(Px.Get(largeEvent), Px.Get(smallEvents));
        Assert.Equal(SD.Color.Red.ToArgb(), largeEvent.GetPixel(10, 28).ToArgb());
        Assert.Equal(0, largeEvent.GetPixel(20, 28).A);
        Assert.Equal(SD.Color.Red.ToArgb(), largeEvent.GetPixel(31, 28).ToArgb());
        Assert.Equal(SD.Color.Orange.ToArgb(), largeEvent.GetPixel(21, 52).ToArgb());
        Assert.Equal(0, largeEvent.GetPixel(26, 52).A);
        Assert.Equal(SD.Color.Blue.ToArgb(), largeEvent.GetPixel(20, 40).ToArgb());
    }

    [Fact]
    public void Own_Textures_Can_Be_Different_Or_Disabled_Without_Changing_Base()
    {
        var preset = Preset(
            new BrushPass(Width: .6f, OffsetY: -1, Secondary: false)
            {
                UseOwnTexture = true, Texture = new BrushPaperTexture(Material(0, 0, 0)),
            },
            new BrushPass(Width: .6f, OffsetY: 1, Secondary: false) { UseOwnTexture = true });
        var paper = new BrushPaperTexture(Material(64, 64, 64), MinimumDepth: .25f);
        preset = preset with { Advanced = preset.Advanced with { PaperTexture = paper } };
        using var bitmap = Px.Make(100, 80);
        Draw(bitmap, preset, 16);
        Assert.InRange(bitmap.GetPixel(25, 40).A, 110, 113);
        Assert.Equal(0, bitmap.GetPixel(25, 28).A);
        Assert.Equal(255, bitmap.GetPixel(25, 52).A);
    }

    [Theory]
    [InlineData(BrushPassMask.KeepOverlap, true)]
    [InlineData(BrushPassMask.CutOverlap, false)]
    public void Mask_Compositing_Only_Affects_The_Same_Stroke(BrushPassMask mask, bool keep)
    {
        var preset = Preset(new BrushPass { Mask = mask, SpacingPercent = 400 });
        using var bitmap = Px.Make(100, 80);
        bitmap.SetPixel(10, 40, SD.Color.Lime);
        bitmap.SetPixel(19, 40, SD.Color.Lime);
        Draw(bitmap, preset, 8);
        Assert.Equal((keep ? SD.Color.Blue : SD.Color.Lime).ToArgb(), bitmap.GetPixel(10, 40).ToArgb());
        Assert.Equal((keep ? SD.Color.Lime : SD.Color.Blue).ToArgb(), bitmap.GetPixel(19, 40).ToArgb());
    }

    [Fact]
    public void Materials_Round_Trip_Through_Presets_And_Packs_And_Invalid_Data_Is_Rejected()
    {
        var preset = Preset(new BrushPass(Blend: BrushPassBlend.Darken, ClipToBase: true)
        {
            Tip = Material(22, 33, 44) with { Tint = true, VectorTip = new BrushSvgTip("M0 0 L4 0 L0 4 Z", 0, 0, 4, 4, 0xFF4382CE) },
            SpacingPercent = 211, Rotation = 29, FollowStroke = true,
            UseOwnTexture = true, Texture = new BrushPaperTexture(Material(64, 128, 255), Scale: 2,
                Blend: BrushTextureBlend.Multiply, RandomOffset: true),
        });
        string folder = Directory.CreateTempSubdirectory("gmpdt-pass-").FullName;
        try
        {
            var source = new CustomBrushLibrary(Path.Combine(folder, "source"));
            var destination = new CustomBrushLibrary(Path.Combine(folder, "target"));
            source.Save(preset);
            Assert.True(BrushAdvancedSettings.Equivalent(preset.Advanced, Assert.Single(source.Load()).Advanced));
            string pack = Path.Combine(folder, "transfer.gmpbrushes");
            BrushCatalog.ExportPack(source, pack);
            Assert.Equal(1, BrushCatalog.ImportPack(destination, pack));
            var loaded = Assert.Single(destination.Load());
            Assert.True(BrushAdvancedSettings.Equivalent(preset.Advanced, loaded.Advanced));
            using var a = Px.Make(100, 80);
            using var b = Px.Make(100, 80);
            Draw(a, preset, 16);
            Draw(b, loaded, 16);
            Assert.Equal(Px.Get(a), Px.Get(b));

            var invalid = Preset(new BrushPass { Tip = new BrushMaterial(2, 2, new byte[] { 42 }) });
            Assert.False(CustomBrushLibrary.TryValidate(invalid, out _, out var error));
            Assert.Contains("RGBA", error);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [AvaloniaFact]
    public void Lab_Controls_Edit_The_Selected_Overlay_Without_Changing_The_Original()
    {
        var original = new BrushPass { Tip = Material(20, 30, 40) };
        var window = new Window { Width = 340, Height = 650 };
        var editor = new BrushLabPassEditor(window, new[] { original });
        var options = Assert.IsType<Expander>(editor.Content);
        options.IsExpanded = true;
        window.Content = new ScrollViewer { Content = editor.Content };
        window.Show();
        try
        {
            Realize();
            Find<NumericUpDown>("Overlay 1 Dab spacing %").Value = 165;
            Find<NumericUpDown>("Overlay 1 Tip rotation °").Value = 37;
            Find<CheckBox>("Overlay 1 tint image with selected swatch").IsChecked = true;
            Find<CheckBox>("Overlay 1 override base paper texture").IsChecked = true;
            Descendants().OfType<Expander>().Single(box => Equals(box.Header, "Overlay 1 paper texture")).IsExpanded = true;
            Realize();
            Descendants().OfType<Button>().Single(button => Equals(button.Content, "Use Subtle Paper"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var updated = Assert.Single(editor.Read());
            Assert.Equal(165, updated.SpacingPercent);
            Assert.Equal(37, updated.Rotation);
            Assert.True(updated.Tip.Tint);
            Assert.True(updated.UseOwnTexture);
            Assert.NotNull(updated.Texture);
            Assert.False(original.Tip.Tint);
            Assert.Null(original.Texture);
        }
        finally { window.Close(); }

        System.Collections.Generic.IEnumerable<Visual> Descendants() => window.GetVisualDescendants();
        T Find<T>(string name) where T : Control => Descendants().OfType<T>().Single(c => AutomationProperties.GetName(c) == name);
        void Realize()
        {
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static BrushMaterial Material(byte r, byte g, byte b) => new(1, 1, new byte[] { r, g, b, 255 });
    private static BrushPreset Preset(params BrushPass[] passes) =>
        new("Overlay materials", DefaultSpacing: 4, Advanced: new BrushAdvancedSettings(Passes: passes));

    private static void Draw(SD.Bitmap bitmap, BrushPreset preset, int step)
    {
        var raster = new BrushPresetRaster(bitmap, bitmap.Width, bitmap.Height, preset, SD.Color.Blue, SD.Color.Orange,
            12, 100, 1, false);
        for (int x = 10; x <= 74; x += step) raster.Add(new SD.PointF(x + .5f, 40.5f));
        raster.Finish();
    }
}
