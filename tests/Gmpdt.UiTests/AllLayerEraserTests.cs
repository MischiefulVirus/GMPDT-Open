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
using Avalonia.Input.Raw;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AllLayerEraserTests
{
    [AvaloniaFact]
    public void ThroughLayerStrokeRespectsVisibilityAlphaLockMaskAndFeatheredSelection()
    {
        using var s = new Session();
        var doc = s.Document;
        var bottom = doc.Active;
        PaintFixture(doc, bottom, SD.Color.Blue);
        bottom.RasterMask = Enumerable.Repeat((byte)173, doc.W * doc.H).ToArray();

        doc.AddLayer();
        var locked = doc.Active;
        PaintFixture(doc, locked, SD.Color.Green);
        locked.Settings = locked.Settings with { AlphaLock = true };

        doc.AddLayer();
        var hidden = doc.Active;
        PaintFixture(doc, hidden, SD.Color.Red);
        hidden.Visible = false;

        doc.AddLayer();
        var top = doc.Active;
        PaintFixture(doc, top, SD.Color.Magenta);
        doc.Commit("Raster fixture", pixels: false);
        int historyBefore = doc.HI;

        var selection = new byte[doc.W * doc.H];
        selection[100 * doc.W + 100] = 255;
        selection[100 * doc.W + 120] = 128;
        selection[100 * doc.W + 140] = 255;
        doc.SetSelection(selection, SelMode.Replace);
        s.AllLayers.IsChecked = true;

        s.Down(100.5f, 100.5f);
        Assert.Equal((byte)0, bottom.Bmp.GetPixel(100, 100).A);
        Assert.Equal((byte)0, top.Bmp.GetPixel(100, 100).A);
        Assert.Equal(historyBefore, doc.HI);
        s.Move(125.5f, 100.5f);
        s.Up(141.5f, 100.5f);

        Assert.Same(top, doc.Active);
        Assert.Equal(historyBefore + 1, doc.HI);
        Assert.Equal("Erase Across Layers", doc.Hist[doc.HI].Name);
        Assert.Equal((byte)0, bottom.Bmp.GetPixel(140, 100).A);
        Assert.Equal((byte)0, top.Bmp.GetPixel(140, 100).A);
        Assert.Equal(127, bottom.Bmp.GetPixel(120, 100).A);
        Assert.Equal(127, top.Bmp.GetPixel(120, 100).A);
        Assert.Equal(255, top.Bmp.GetPixel(110, 100).A); // Not in the selection.
        Assert.Equal(255, locked.Bmp.GetPixel(100, 100).A);
        Assert.Equal(255, hidden.Bmp.GetPixel(100, 100).A);
        Assert.Equal(173, bottom.RasterMask[100 * doc.W + 100]);

        doc.Undo();
        Assert.Equal(historyBefore, doc.HI);
        Assert.Equal(SD.Color.Blue.ToArgb(), doc.Layers[0].Bmp.GetPixel(100, 100).ToArgb());
        Assert.Equal(SD.Color.Magenta.ToArgb(), doc.Active.Bmp.GetPixel(140, 100).ToArgb());
        doc.Redo();
        Assert.Equal(0, doc.Layers[0].Bmp.GetPixel(100, 100).A);
        Assert.Equal(0, doc.Active.Bmp.GetPixel(140, 100).A);
    }

    [AvaloniaFact]
    public void OrdinaryEraserRemainsLayerLocalAndEmptyThroughStrokeDoesNotCommit()
    {
        using var s = new Session();
        var doc = s.Document;
        var bottom = doc.Active;
        PaintFixture(doc, bottom, SD.Color.Blue);
        doc.AddLayer();
        var top = doc.Active;
        PaintFixture(doc, top, SD.Color.Magenta);
        doc.Commit("Raster fixture", pixels: false);
        Assert.True(s.AllLayers.IsVisible);
        Assert.False(s.AllLayers.IsChecked);
        int prior = doc.HI;

        s.Down(100.5f, 100.5f);
        s.Up(100.5f, 100.5f);
        Assert.Equal(prior + 1, doc.HI);
        Assert.Equal((byte)255, bottom.Bmp.GetPixel(100, 100).A);
        Assert.Equal((byte)0, top.Bmp.GetPixel(100, 100).A);

        s.AllLayers.IsChecked = true;
        var outsideStroke = new byte[doc.W * doc.H];
        outsideStroke[0] = 255;
        doc.SetSelection(outsideStroke, SelMode.Replace);
        s.Down(120.5f, 100.5f);
        s.Up(120.5f, 100.5f);
        Assert.Equal(prior + 1, doc.HI);
    }

    [AvaloniaFact]
    public void ThroughLayerStrokeRepacksInkCoverageAndUndoRestoresTheOriginal()
    {
        using var s = new Session();
        var doc = s.Document;
        var ink = doc.Active;
        PaintFixture(doc, ink, SD.Color.Blue);
        ink.Ink = CompactInkRaster.FromProjection(ink.Bmp, 8, 0x554433);
        doc.Commit("Compact ink fixture", pixels: false);
        doc.AddLayer();
        int history = doc.HI;
        s.AllLayers.IsChecked = true;

        s.Down(100.5f, 100.5f);
        s.Up(100.5f, 100.5f);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(8, ink.Ink.Depth);
        Assert.Equal(0x554433, ink.Ink.InkRgb);
        Assert.Equal(0, ink.Ink.CoverageAt(100 * doc.W + 100));
        Assert.Equal(255, ink.Ink.CoverageAt(100 * doc.W + 130));
        Assert.Null(ink.Frozen);
        Assert.Null(doc.Hist[doc.HI].Ls[0].Img);

        doc.Undo();
        Assert.Equal(255, doc.Layers[0].Ink.CoverageAt(100 * doc.W + 100));
    }

    private static void PaintFixture(Document document, Layer layer, SD.Color color)
    {
        using var graphics = SD.Graphics.FromImage(layer.Bmp);
        using var brush = new SD.SolidBrush(color);
        graphics.FillRectangle(brush, 90, 90, 70, 20);
        document.Touch();
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new();
        private DocumentView View { get; }
        internal Document Document => View.Document;
        internal CheckBox AllLayers => Window.FindControl<CheckBox>("EraseAllLayers")!;

        internal Session()
        {
            Window.Show();
            View = Window.FindControl<DocumentView>("View")!;
            var tools = Window.FindControl<ListBox>("ToolBox")!;
            tools.SelectedItem = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Eraser");
            Window.FindControl<NumericUpDown>("BrushSize")!.Value = 12;
            Window.FindControl<ToggleButton>("BrushAntialias")!.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            View.Focus();
        }

        private Point At(float x, float y) => View.TranslatePoint(new Point(
            View.PanX + x * View.Zoom, View.PanY + y * View.Zoom), Window)!.Value;

        internal void Down(float x, float y) => Window.MouseDown(At(x, y), MouseButton.Left);

        internal void Move(float x, float y) =>
            Window.MouseMove(At(x, y), RawInputModifiers.LeftMouseButton);

        internal void Up(float x, float y)
        {
            Window.MouseUp(At(x, y), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            Document.MarkSaved();
            Window.Close();
        }
    }
}
