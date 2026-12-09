// SPDX-License-Identifier: GPL-3.0-or-later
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

public sealed class WetPigmentTests
{
    private const int Width = 140, Height = 32;
    private static readonly SD.Color Paint = SD.Color.FromArgb(227, 49, 36);
    private static readonly SD.Color Underpainting = SD.Color.FromArgb(20, 78, 224);

    [Fact]
    public void CarryOnBlankCanvasDependsOnPickupAndIndependentReplenishment()
    {
        var noPickup = Trace(new BrushWetPigment(Pickup: 0, Replenishment: 0, Dilution: 0));
        var carrying = Trace(new BrushWetPigment(Pickup: 1, Replenishment: 0, Dilution: 0));
        var renewing = Trace(new BrushWetPigment(Pickup: 1, Replenishment: .4f, Dilution: 0));
        Assert.Equal(Paint.ToArgb(), At(noPickup, 82));
        Assert.Equal(Underpainting.ToArgb(), At(carrying, 82));
        Assert.Equal(Paint.ToArgb(), At(renewing, 118));
        Assert.NotEqual(At(renewing, 50), At(renewing, 118));

        // A new stroke cannot inherit the previous stroke's blue charge.
        using var bitmap = new SD.Bitmap(Width, Height);
        var wet = new BrushWetPigment(Pickup: 1, Replenishment: 0, Dilution: 0);
        Raster(bitmap, wet).Add(new SD.PointF(80, 16));
        Assert.Equal(Paint.ToArgb(), bitmap.GetPixel(80, 16).ToArgb());
    }

    [Fact]
    public void EmptyBrushDoesNotPaintUntilItFindsPigmentAndDilutionThinsTheWash()
    {
        var empty = new BrushWetPigment(Pickup: 1, Replenishment: 0, Load: 0, Dilution: 0);
        var smudged = Trace(empty);
        Assert.Equal(0, At(smudged, 4));
        Assert.Equal(Underpainting.ToArgb(), At(smudged, 84));

        var diluted = Trace(empty with { Dilution = .66f });
        Assert.InRange(At(diluted, 84) >>> 24, 95, 110);
        Assert.Equal(At(smudged, 84) & 0xffffff, At(diluted, 84) & 0xffffff);

        // Selection permits the destination but prevents unselected blue from
        // leaking into it through the pickup reservoir.
        var mask = new byte[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 57; x < Width; x++) mask[y * Width + x] = 255;
        Assert.Equal(0, At(Trace(empty, pickupMask: mask), 84));
    }

    [Fact]
    public void EndTaperReplaysFromTheOriginalColorAndResetsTheReservoir()
    {
        var wet = new BrushWetPigment(Pickup: 1, Replenishment: 0, Load: 1, Dilution: .25f);
        var tapered = Trace(wet, taper: .85f);
        // Stroke starts red and is still blue past the original swatch, after
        // the taper pass rewinds the raster to the original image.
        Assert.Equal(Paint.ToArgb() & 0xffffff, At(tapered, 8) & 0xffffff);
        Assert.Equal(Underpainting.ToArgb() & 0xffffff, At(tapered, 84) & 0xffffff);
        Assert.Equal(tapered, Trace(wet, taper: .85f));
        Assert.False(tapered.SequenceEqual(Trace(wet)));
    }

    [AvaloniaFact]
    public void BrushLabEditsPreviewsAndPersistsWetMixControls()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-wet-lab-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(folder) };
        window.Show();
        try
        {
            var edit = window.EditBrushDynamicsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            var sample = Find<BrushLabSurface>(dialog, "Live brush sample");
            var normal = sample.ReadPixels();

            dialog.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
            Realize(dialog);
            Find<CheckBox>(dialog, "Enable advanced dynamics for this preset").IsChecked = true;
            Find<CheckBox>(dialog, "Carry wet pigment").IsChecked = true;
            Realize(dialog);
            Find<NumericUpDown>(dialog, "Pigment pickup %").Value = 84;
            Find<NumericUpDown>(dialog, "Pigment replenishment %").Value = 16;
            Find<NumericUpDown>(dialog, "Fresh paint load %").Value = 35;
            Find<NumericUpDown>(dialog, "Water dilution %").Value = 21;
            Realize(dialog);
            Assert.False(normal.SequenceEqual(sample.ReadPixels()));
            var pad = Find<BrushLabSurface>(dialog, "Brush stroke test pad");
            Assert.All(pad.ReadPixels(), pixel => Assert.Equal(0, pixel >>> 24));
            Click(dialog, "Add test colors");
            Assert.Contains(pad.ReadPixels(), pixel => (pixel >>> 24) == 255);
            Click(dialog, "OK");
            Dispatcher.UIThread.RunJobs();
            Assert.True(edit.IsCompletedSuccessfully);
            var expected = new BrushWetPigment(.84f, .16f, .35f, .21f);
            Assert.Equal(expected, edit.Result.Advanced.WetPigment);
            Assert.Equal(expected, Assert.Single(new CustomBrushLibrary(folder).Load()).Advanced.WetPigment);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static int[] Trace(BrushWetPigment wet, float taper = 0, byte[] pickupMask = null)
    {
        using var target = new SD.Bitmap(Width, Height);
        using (var graphics = SD.Graphics.FromImage(target))
        using (var swatch = new SD.SolidBrush(Underpainting))
            graphics.FillRectangle(swatch, 25, 0, 22, Height);

        var stroke = Raster(target, wet, taper, pickupMask);
        stroke.Add(new SD.PointF(10, 16));
        stroke.Add(new SD.PointF(124, 16));
        stroke.Finish();
        return Px.Get(target);
    }

    private static BrushPresetRaster Raster(SD.Bitmap bitmap, BrushWetPigment wet, float taper = 0, byte[] pickupMask = null) =>
        new(bitmap, Width, Height, new BrushPreset("Wet fixture", DefaultSpacing: 12,
                Advanced: new BrushAdvancedSettings(EndTaper: taper) { WetPigment = wet }),
            Paint, Paint, 12, 100, 1, false, pigmentSelection: pickupMask);

    private static int At(int[] pixels, int x) => pixels[Width * 16 + x];

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Window window, string label) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == label);

    private static void Click(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
