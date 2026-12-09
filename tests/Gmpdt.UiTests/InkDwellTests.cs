// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class InkDwellTests
{
    private static BrushPreset RoundPool(float taper = 0) => new("Ink pool",
        Advanced: new BrushAdvancedSettings(EndTaper: taper) { InkPool = new BrushInkPool(1, 120) });

    [Fact]
    public void InkWideningWaitsForTheDelayRespectsItsLimitAndReplaysWithTaper()
    {
        using var image = new SD.Bitmap(120, 38);
        var raster = new BrushPresetRaster(image, 120, 38, RoundPool(.8f),
            SD.Color.Black, SD.Color.Black, 18, 100, 1, false);
        raster.Add(new SD.PointF(20, 19));
        Assert.False(raster.ApplyInkDwell(100));
        Assert.Equal(0, image.GetPixel(20, 30).A);
        Assert.True(raster.ApplyInkDwell(raster.InkDwellLimit));
        Assert.Equal(255, image.GetPixel(20, 30).A);
        var capped = Px.Get(image);
        Assert.True(raster.ApplyInkDwell(2000));
        Assert.Equal(capped, Px.Get(image));
        raster.Add(new SD.PointF(98, 19));
        raster.Finish();
        Assert.Equal(255, image.GetPixel(20, 30).A);
        Assert.Equal(0, image.GetPixel(97, 26).A);

        var wetPool = RoundPool() with { Advanced = RoundPool().Advanced with { WetPigment = new BrushWetPigment() } };
        var incompatible = new BrushPresetRaster(image, 120, 38, wetPool, SD.Color.Black, SD.Color.Black, 18, 100, 1, false);
        Assert.False(incompatible.UsesInkDwell);
        Assert.False(incompatible.ApplyInkDwell(2000));
    }

    [AvaloniaFact]
    public async Task AStationaryPointerPoolsOnCanvasAndReleaseMakesOneUndoStep()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var document = view.Document;
            view.Fit();
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Set("tool", PaintTool.Brush);
            Set("brushPreset", RoundPool() with { Advanced = new BrushAdvancedSettings { InkPool = new BrushInkPool(1, 50) } });
            Set("brushSize", 30d);
            Set("brushHardness", 100d);
            Set("primary", SD.Color.Black);

            const int x = 400, y = 300;
            var rect = view.ImageRect;
            var target = view.TranslatePoint(new Point(rect.X + x * view.Zoom, rect.Y + y * view.Zoom), window)!.Value;
            int before = document.Active.Bmp.GetPixel(x, y + 19).ToArgb();
            int history = document.HI;
            window.MouseDown(target, MouseButton.Left);
            Assert.NotEqual(before, document.Active.Bmp.GetPixel(x, y).ToArgb());
            Assert.Equal(before, document.Active.Bmp.GetPixel(x, y + 19).ToArgb());
            Assert.Equal(history, document.HI);
            await Task.Delay(450, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(before, document.Active.Bmp.GetPixel(x, y + 19).ToArgb());
            Assert.Equal(history, document.HI);
            window.MouseUp(target, MouseButton.Left);
            Assert.Equal(history + 1, document.HI);
            document.Undo();
            Assert.Equal(before, document.Active.Bmp.GetPixel(x, y + 19).ToArgb());
        }
        finally { window.Close(); }

        void Set(string name, object value) =>
            typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);
    }
}
