// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class RetouchToolsTests
{
    [Theory]
    [InlineData(0, 153)]
    [InlineData(1, 51)]
    [InlineData(2, 255)]
    public void CoreSamplingMatchesWinFormsReference(int mode, int expected)
    {
        using var doc = new Document(24, 24, true);
        var layer = doc.Active;
        for (int y = 0; y < doc.H; y++)
            for (int x = 0; x < doc.W; x++)
                layer.Bmp.SetPixel(x, y, x < 10 ? SD.Color.White : SD.Color.Black);
        // At pixel (10,10), 60% Smudge samples x=8, Blur sees three white
        // neighbours in its 3x3 grid, and Liquify fully samples x=7.96.
        var start = new SD.PointF(8.5f, 10.5f);
        var center = new SD.PointF(10.5f, 10.5f);
        Assert.True(MainWindow.RetouchDab(doc, layer, mode, start, center, 8, 60));
        var centerColor = layer.Bmp.GetPixel(10, 10);
        Assert.Equal(expected, centerColor.R);
        Assert.Equal(expected, centerColor.G);
        Assert.Equal(expected, centerColor.B);
        Assert.Equal(255, centerColor.A);
        Assert.Equal(SD.Color.Black.ToArgb(), layer.Bmp.GetPixel(23, 23).ToArgb());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RetouchHonorsSelectionAndAlphaLock(int mode)
    {
        using var doc = new Document(24, 24, false);
        var layer = doc.Active;
        for (int y = 0; y < doc.H; y++)
            for (int x = 0; x < doc.W; x++)
                layer.Bmp.SetPixel(x, y, x < 10 ? SD.Color.White : SD.Color.FromArgb(48, 0, 0, 0));
        var mask = new byte[doc.W * doc.H];
        mask[10 * doc.W + 10] = 128;
        doc.SetSelection(mask, SelMode.Replace);
        layer.Settings = layer.Settings with { AlphaLock = true };
        var start = new SD.PointF(8.5f, 10.5f);
        var center = new SD.PointF(10.5f, 10.5f);
        int original = layer.Bmp.GetPixel(10, 10).ToArgb();
        Assert.False(MainWindow.RetouchDab(doc, layer, mode, start, center, 8, 0));
        Assert.Equal(original, layer.Bmp.GetPixel(10, 10).ToArgb());
        Assert.True(MainWindow.RetouchDab(doc, layer, mode, start, center, 8, 60));
        var covered = layer.Bmp.GetPixel(10, 10);
        Assert.InRange(covered.R, 1, 254);
        Assert.Equal(48, covered.A);
        Assert.Equal(original, layer.Bmp.GetPixel(10, 11).ToArgb());
    }

    [AvaloniaTheory]
    [InlineData("Smudge Brush", MouseButton.Left)]
    [InlineData("Blur Brush", MouseButton.Left)]
    [InlineData("Liquify Push", MouseButton.Right)]
    public void ToolboxGestureCommitsOnceAndUndoRestoresAllPixels(string name, MouseButton button)
    {
        using var test = new Session(name);
        var history = test.Document.HI;
        Assert.NotNull(test.Window.FindControl<NumericUpDown>("RetouchStrength"));
        Assert.Equal(60m, test.Window.FindControl<NumericUpDown>("RetouchStrength")!.Value);
        var original = Px.Get(test.Document.Active.Bmp);
        var start = test.PointAt(125.5, 130.5);
        var end = test.PointAt(140.5, 130.5);
        test.Window.MouseDown(start, button);
        if (name == "Blur Brush")
            Assert.NotEqual(original, Px.Get(test.Document.Active.Bmp));
        else
            Assert.Equal(original, Px.Get(test.Document.Active.Bmp));
        Assert.Equal(history, test.Document.HI);
        // No MouseMove sent: release coordinates must still feed the stroke,
        // including a right-button Liquify gesture.
        test.Window.MouseUp(name == "Blur Brush" ? start : end, button);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history + 1, test.Document.HI);
        Assert.Equal(name, test.Document.Hist[test.Document.HI].Name);
        Assert.NotEqual(original, Px.Get(test.Document.Active.Bmp));
        test.Document.Undo();
        Assert.Equal(history, test.Document.HI);
        Assert.Equal(original, Px.Get(test.Document.Active.Bmp));
        Assert.False(test.Document.Dirty);
    }

    [AvaloniaTheory]
    [InlineData(1, "Liquify Expand")]
    [InlineData(2, "Liquify Contract")]
    [InlineData(3, "Liquify Rotate Clockwise")]
    [InlineData(4, "Liquify Rotate Counterclockwise")]
    public void NewLiquifyModeWarpsOnClickAndUndoesAsOneStroke(int index, string name)
    {
        using var test = new Session("Liquify Push");
        test.Window.FindControl<ComboBox>("LiquifyMode")!.SelectedIndex = index;
        test.Window.FindControl<NumericUpDown>("BrushSize")!.Value = 24;
        test.Window.FindControl<NumericUpDown>("RetouchStrength")!.Value = 90;
        var doc = test.Document;
        var before = Px.Get(doc.Active.Bmp);
        var history = doc.HI;
        // Put the sharp edge off-center so a radial warp visibly moves it in either direction.
        var at = test.PointAt(122.5, 130.5);
        test.Window.MouseDown(at, MouseButton.Left);
        test.Window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual(before, Px.Get(doc.Active.Bmp));
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(name, doc.Hist[doc.HI].Name);
        doc.Undo();
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
    }

    [AvaloniaFact]
    public void ToolSwitchFinishesAChangedStrokeOnce()
    {
        using var test = new Session("Blur Brush");
        var history = test.Document.HI;
        var start = test.PointAt(125.5, 130.5);
        test.Window.MouseDown(start, MouseButton.Left);
        Assert.Equal(history, test.Document.HI);
        // Releasing the physical press after capture loss must not add a second entry.
        // Moving focus alone does not guarantee capture loss in the headless backend;
        // switch tools to exercise the editor's explicit finish-and-release path.
        test.Activate("Pencil");
        test.Window.MouseUp(start, MouseButton.Left);
        Assert.Equal(history + 1, test.Document.HI);
        Assert.Equal("Blur Brush", test.Document.Hist[test.Document.HI].Name);
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new();
        internal DocumentView View { get; }
        internal Document Document => View.Document;

        internal Session(string name)
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View")!;
            var pixels = new int[Document.W * Document.H];
            for (int y = 0; y < Document.H; y++)
                for (int x = 0; x < Document.W; x++)
                    pixels[y * Document.W + x] = x < 125 ? SD.Color.White.ToArgb() : SD.Color.Black.ToArgb();
            Px.Set(Document.Active.Bmp, pixels);
            Document.Commit("Fixture");
            Document.MarkSaved();
            Activate(name);
            View.Fit();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        internal void Activate(string name)
        {
            var tools = Window.FindControl<ListBox>("ToolBox")!;
            tools.SelectedItem = tools.Items.OfType<ListBoxItem>()
                .Single(item => AutomationProperties.GetName(item) == name);
            Dispatcher.UIThread.RunJobs();
        }

        internal Point PointAt(double x, double y) => View.TranslatePoint(
            new Point(View.PanX + x * View.Zoom, View.PanY + y * View.Zoom), Window)!.Value;

        public void Dispose()
        {
            Window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            if (Window.IsVisible) Window.Close();
        }
    }
}
