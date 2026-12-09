// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AreaPaintingToolsTests
{
    [AvaloniaFact]
    public void SelectionBrush_AddsAndSubtractsContinuousStrokes_WithoutDirtyingPixels()
    {
        using var s = new Session("Selection Brush");
        var doc = s.Document;
        s.Window.FindControl<NumericUpDown>("BrushSize")!.Value = 12;
        var prior = doc.HI;

        s.Down(100, 100);
        s.Move(125, 100);
        Assert.Equal(255, At(doc, 113, 100));
        Assert.Equal(prior, doc.HI);
        s.Up(150, 100);
        Assert.Equal(255, At(doc, 145, 100)); // includes the release segment
        Assert.Equal(0, At(doc, 120, 112));
        Assert.Equal(prior + 1, doc.HI);
        Assert.Equal("Selection Brush", doc.Hist[doc.HI].Name);
        Assert.False(doc.Dirty);

        s.Down(122, 100, MouseButton.Right);
        s.Up(122, 100, MouseButton.Right);
        Assert.Equal(0, At(doc, 122, 100));
        Assert.Equal(255, At(doc, 138, 100));
        s.Down(138, 100, modifiers: RawInputModifiers.Alt);
        s.Up(138, 100, modifiers: RawInputModifiers.Alt);
        Assert.Equal(0, At(doc, 138, 100));
        Assert.Equal(prior + 3, doc.HI);
        Assert.False(doc.Dirty);

        doc.Undo();
        Assert.Equal(255, At(doc, 138, 100));
        Assert.Equal(0, At(doc, 122, 100));
        doc.Undo();
        Assert.Equal(255, At(doc, 122, 100));
        doc.Undo();
        Assert.Null(doc.Mask);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void SelectionBrush_ToolSwitchRestoresTheOriginalMaskWithoutAHistoryEntry()
    {
        using var s = new Session("Selection Brush");
        var doc = s.Document;
        var original = new byte[doc.W * doc.H];
        original[110 * doc.W + 110] = 255;
        doc.Mask = original;
        var prior = doc.HI;
        s.Down(125, 120);
        s.Move(140, 120);
        Assert.NotSame(original, doc.Mask);
        Assert.Equal(255, At(doc, 135, 120));

        s.Activate("Paintbrush");
        s.Up(140, 120);
        Assert.Same(original, doc.Mask);
        Assert.Equal(prior, doc.HI);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void LassoFill_UsesButtonColorAndSelection_CapturesOutlineBeforeCommit()
    {
        using var s = new Session("Lasso Fill");
        var doc = s.Document;
        doc.AddLayer();
        var mask = new byte[doc.W * doc.H];
        for (int y = 105; y < 125; y++)
            for (int x = 105; x < 125; x++)
                mask[y * doc.W + x] = 255;
        doc.Mask = mask;
        var prior = doc.HI;

        s.Down(100, 100, MouseButton.Right);
        s.Move(130, 100, MouseButton.Right);
        s.Move(130, 130, MouseButton.Right);
        Assert.Equal(3, s.View.AreaPaintingPath?.Length ?? 0);
        Assert.Equal(0, Pixel(doc, 110, 110).A);
        Assert.Equal(prior, doc.HI);
        s.Up(100, 130, MouseButton.Right);
        Assert.Equal(SD.Color.White.ToArgb(), Pixel(doc, 110, 110).ToArgb());
        Assert.Equal(0, Pixel(doc, 102, 110).A);
        Assert.Null(s.View.AreaPaintingPath);
        Assert.Equal(prior + 1, doc.HI);
        Assert.Equal("Lasso Fill", doc.Hist[doc.HI].Name);
        doc.Undo();
        Assert.Equal(0, Pixel(doc, 110, 110).A);
    }

    [AvaloniaFact]
    public void LassoEraser_RespectsAlphaLock_AndAllowsOneUndo()
    {
        using var s = new Session("Lasso Eraser");
        var doc = s.Document;

        doc.Active.Settings = doc.Active.Settings with { AlphaLock = true };
        doc.Commit("Lock alpha", pixels: false);
        s.Polygon();
        Assert.Equal(255, Pixel(doc, 110, 110).A);

        doc.Active.Settings = doc.Active.Settings with { AlphaLock = false };
        doc.Commit("Unlock alpha", pixels: false);
        int prior = doc.HI;
        s.Polygon();
        Assert.Equal(0, Pixel(doc, 110, 110).A);
        Assert.Equal(255, Pixel(doc, 90, 110).A);
        Assert.Equal(prior + 1, doc.HI);
        Assert.Equal("Lasso Eraser", doc.Hist[doc.HI].Name);
        doc.Undo();
        Assert.Equal(255, Pixel(doc, 110, 110).A);
    }

    private static int At(Document document, int x, int y) => document.Mask?[y * document.W + x] ?? 0;
    private static SD.Color Pixel(Document document, int x, int y) => document.Active.Bmp.GetPixel(x, y);

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; } = new();
        public DocumentView View { get; }
        public Document Document => View.Document;

        public Session(string name)
        {
            Window.Show();
            View = Window.FindControl<DocumentView>("View")!;
            Activate(name);
            Window.FindControl<ToggleButton>("BrushAntialias")!.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            View.Focus();
        }

        public void Activate(string name)
        {
            var tools = Window.FindControl<ListBox>("ToolBox")!;
            tools.SelectedItem = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == name);
            Dispatcher.UIThread.RunJobs();
        }

        private Point At(float x, float y) => View.TranslatePoint(new Point(
            View.PanX + x * View.Zoom, View.PanY + y * View.Zoom), Window)!.Value;

        public void Down(float x, float y, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None) =>
            Window.MouseDown(At(x, y), button, modifiers);

        public void Move(float x, float y, MouseButton button = MouseButton.Left) =>
            Window.MouseMove(At(x, y), button == MouseButton.Right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton);

        public void Up(float x, float y, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.MouseUp(At(x, y), button, modifiers);
            Dispatcher.UIThread.RunJobs();
        }

        public void Polygon()
        {
            Down(100, 100);
            Move(130, 100);
            Move(130, 130);
            Up(100, 130);
        }

        public void Dispose()
        {
            Document.MarkSaved();
            Window.Close();
        }
    }
}
