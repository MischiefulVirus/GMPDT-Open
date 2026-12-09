// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.IO;
using System.Linq;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class RibbonBrushTests
{
    private static BrushMaterial Tile()
    {
        // Two independent axes: red/blue phase on one side, green/yellow on the other.
        byte[] pixels =
        {
            255, 0, 0, 255,     255, 0, 0, 255,    0, 0, 255, 255,     0, 0, 255, 255,
            0, 255, 0, 255,     0, 255, 0, 255,    255, 255, 0, 255,   255, 255, 0, 255,
        };
        return new BrushMaterial(4, 2, pixels);
    }

    private static BrushPreset Preset() => new("Test ribbon", DefaultHardness: 100, DefaultSize: 8,
        Advanced: new BrushAdvancedSettings(RepeatRibbon: true), Materials: new[] { Tile() });

    private static SD.Bitmap Render(bool antialias, params SD.PointF[] points)
    {
        var bitmap = Px.Make(64, 64);
        var raster = new BrushPresetRaster(bitmap, 64, 64, Preset(), SD.Color.Black, SD.Color.White,
            8, 100, 1, antialias);
        foreach (var point in points) raster.Add(point);
        raster.Finish();
        return bitmap;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollinearSampleSplitsDoNotIntroduceTextureSeams(bool antialias)
    {
        using var coalesced = Render(antialias, new SD.PointF(8, 16), new SD.PointF(42, 16));
        using var split = Render(antialias, new SD.PointF(8, 16), new SD.PointF(20, 16),
            new SD.PointF(22, 16), new SD.PointF(42, 16));
        Assert.Equal(Px.Get(coalesced), Px.Get(split));
        // Bilinear texture sampling can mix neighboring colors, while the exact
        // pixel-for-pixel assertion above still guarantees no sample-boundary seam.
        int minimum = antialias ? 200 : 255;
        Assert.InRange(coalesced.GetPixel(9, 13).R, minimum, 255);
        Assert.InRange(coalesced.GetPixel(17, 13).B, minimum, 255);
        Assert.InRange(coalesced.GetPixel(25, 13).R, minimum, 255);
    }

    [Fact]
    public void RepeatTurnsAlongArcLengthAndTransposesTheTwoTextureSides()
    {
        using var image = Render(false, new SD.PointF(8, 16), new SD.PointF(36, 16), new SD.PointF(36, 38));
        Assert.Equal(SD.Color.Blue.ToArgb(), image.GetPixel(38, 30).ToArgb());
        Assert.Equal(SD.Color.Yellow.ToArgb(), image.GetPixel(33, 30).ToArgb());
        Assert.Equal(SD.Color.Red.ToArgb(), image.GetPixel(38, 37).ToArgb());
        Assert.Equal(0, image.GetPixel(25, 30).A);
    }

    [Fact]
    public void RibbonIgnoresSingleClickAndHonorsSelectedPixelMask()
    {
        using var bitmap = Px.Make(48, 32);
        var selection = new byte[48 * 32];
        selection[13 * 48 + 9] = 255;
        var raster = new BrushPresetRaster(bitmap, 48, 32, Preset(), SD.Color.Black, SD.Color.White,
            8, 100, 1, false, automation: new BrushPresetRaster.AutomationOptions(1, selection, false, false));
        raster.Add(new SD.PointF(8, 16));
        Assert.False(raster.Modified);
        raster.Add(new SD.PointF(40, 16));
        raster.Finish();
        Assert.True(raster.Modified);
        Assert.Equal(SD.Color.Red.ToArgb(), bitmap.GetPixel(9, 13).ToArgb());
        Assert.Equal(0, bitmap.GetPixel(10, 13).A);
    }

    [AvaloniaFact]
    public void BrushLabMaterialsTabPersistsRibbonSettings()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-ribbon-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(folder) };
        window.Show();
        try
        {
            window.ApplyBrushDynamics(BrushPreset.Builtins[0], BrushDynamicsValues.From(BrushPreset.Builtins[0], 1)
                with { Name = "Ribbon material", EditMaterials = true, Materials = new[] { Tile() } });
            var apply = window.EditBrushDynamicsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            dialog.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 2;
            Realize(dialog);
            ControlByName<CheckBox>(dialog, "Repeat first tip as a ribbon").IsChecked = true;
            ControlByName<NumericUpDown>(dialog, "Ribbon repeat length ×").Value = 1.75m;
            dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals("OK", b.Content))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(apply.IsCompletedSuccessfully);
            Assert.True(apply.Result.Advanced.RepeatRibbon);
            Assert.Equal(1.75f, apply.Result.Advanced.RibbonRepeatScale);
            Assert.True(Assert.Single(new CustomBrushLibrary(folder).Load()).Advanced.RepeatRibbon);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static T ControlByName<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);
}
