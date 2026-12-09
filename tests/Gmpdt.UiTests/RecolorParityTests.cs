// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class RecolorParityTests
{
    [Fact]
    public void RecolorUsesPerChannelToleranceAndPreservesOriginalAlpha()
    {
        using var bitmap = new SD.Bitmap(8, 8);
        var replacement = SD.Color.FromArgb(7, 210, 50, 20);
        var target = SD.Color.FromArgb(1, 10, 20, 30);
        var within = SD.Color.FromArgb(91, 35, 45, 55);
        var outside = SD.Color.FromArgb(172, 36, 45, 55);
        bitmap.SetPixel(2, 3, within);
        bitmap.SetPixel(3, 3, outside);
        var transparent = SD.Color.FromArgb(0, 10, 20, 30);
        bitmap.SetPixel(4, 3, transparent);
        var transparentBefore = bitmap.GetPixel(4, 3).ToArgb();
        var raster = new BrushPresetRaster(bitmap, 8, 8, BrushPreset.Builtins[0], replacement, target, 8, 100, 1,
            false, new BrushPresetRaster.RecolorOptions(10, null, false));

        raster.Add(new SD.PointF(3.5f, 3.5f));

        Assert.True(raster.Modified);
        Assert.Equal(SD.Color.FromArgb(91, 210, 50, 20).ToArgb(), bitmap.GetPixel(2, 3).ToArgb());
        Assert.Equal(outside.ToArgb(), bitmap.GetPixel(3, 3).ToArgb());
        Assert.Equal(transparentBefore, bitmap.GetPixel(4, 3).ToArgb());
    }

    [Theory]
    [InlineData(false, 127, 128)]
    [InlineData(true, 0, 255)]
    public void RecolorAccumulatesStrongestCoverageFromOriginalUnderSelection(bool binary, int first, int second)
    {
        using var bitmap = new SD.Bitmap(8, 8);
        var target = SD.Color.FromArgb(191, 0, 0, 0);
        var white = SD.Color.White;
        var mask = new byte[8 * 8];
        mask[3 * 8 + 2] = 127;
        mask[3 * 8 + 3] = 128;
        for (int x = 2; x <= 4; x++) bitmap.SetPixel(x, 3, target);
        var raster = new BrushPresetRaster(bitmap, 8, 8, BrushPreset.Builtins[0], white, target, 8, 100, 1,
            false, new BrushPresetRaster.RecolorOptions(0, mask, binary));

        raster.Add(new SD.PointF(3.5f, 3.5f));
        raster.Add(new SD.PointF(2.5f, 3.5f));
        raster.Add(new SD.PointF(4.5f, 3.5f));

        Assert.Equal(SD.Color.FromArgb(191, first, first, first).ToArgb(), bitmap.GetPixel(2, 3).ToArgb());
        Assert.Equal(SD.Color.FromArgb(191, second, second, second).ToArgb(), bitmap.GetPixel(3, 3).ToArgb());
        Assert.Equal(target.ToArgb(), bitmap.GetPixel(4, 3).ToArgb());
    }

    [AvaloniaFact]
    public void RecolorShortcutSwapsSwatchesOnRightAndOnlyRecordsChangedStrokes()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var canvas = window.FindControl<DocumentView>("View")!;
            canvas.Focus();
            using (window.CaptureRenderedFrame()) { }
            var document = canvas.Document;
            // Black extends through the tested dab. Adjacent white would be
            // legitimately recolored even if its center sample is a mismatch.
            for (int y = 56; y <= 60; y++)
                for (int x = 79; x <= 83; x++)
                    document.Active.Bmp.SetPixel(x, y, SD.Color.Black);
            document.Touch();
            document.Commit("Fixture");
            document.MarkSaved();
            int history = document.HI;
            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
            Assert.Equal("Recolor", window.FindControl<TextBlock>("CurrentTool")!.Text);
            Assert.True(window.FindControl<ContentControl>("RecolorOptionsHost")!.IsVisible);
            window.FindControl<NumericUpDown>("Tolerance")!.Value = 0;
            canvas.Focus();
            Click(81, MouseButton.Left); // Black does not match the white secondary swatch.
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Click(81, MouseButton.Right);
            Assert.Equal(history + 1, document.HI);
            Assert.Equal(SD.Color.White.ToArgb(), document.Active.Bmp.GetPixel(81, 58).ToArgb());
            Assert.Equal("Recolor", document.Hist[document.HI].Name);
            Click(85, MouseButton.Left);
            Assert.Equal(history + 2, document.HI);
            Assert.Equal(SD.Color.Black.ToArgb(), document.Active.Bmp.GetPixel(85, 58).ToArgb());
            document.Undo();
            document.Undo();
            Assert.Equal(SD.Color.Black.ToArgb(), document.Active.Bmp.GetPixel(81, 58).ToArgb());

            void Click(double x, MouseButton button)
            {
                var position = canvas.TranslatePoint(new Point(canvas.PanX + (x + .5) * canvas.Zoom,
                    canvas.PanY + 58.5 * canvas.Zoom), window)!.Value;
                window.MouseDown(position, button);
                window.MouseUp(position, button);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            window.FindControl<DocumentView>("View")?.Document?.MarkSaved();
            window.Close();
        }
    }
}
