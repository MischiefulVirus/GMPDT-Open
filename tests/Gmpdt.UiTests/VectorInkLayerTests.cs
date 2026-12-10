// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia;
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

public sealed class VectorInkLayerTests
{
    [Fact]
    public void TrimsOnlyBetweenCrossingsAndLeavesOtherStrokesUntouched()
    {
        VectorInkStroke Line(params InkNode[] points) => new(unchecked((int)0xFF0033DD), 4, true, points);
        var horizontal = Line(new(10, 40), new(50, 40), new(110, 40));
        var firstCross = Line(new(30, 15), new(30, 70));
        var secondCross = Line(new(80, 15), new(80, 70));
        var original = new VectorInkLayerData(1, [horizontal, firstCross, secondCross]);

        Assert.Equal((0, .875), original.Hit(new InkNode(45, 40), 0));
        var erased = original.EraseToIntersections(0, .875);
        Assert.Equal(4, erased.Strokes.Length);
        Assert.Equal(new InkNode[] { new(10, 40), new(30, 40) }, erased.Strokes[0].Points);
        Assert.Equal(new InkNode[] { new(80, 40), new(110, 40) }, erased.Strokes[1].Points);
        Assert.Same(firstCross, erased.Strokes[2]);
        Assert.Same(secondCross, erased.Strokes[3]);
        Assert.Equal(3, original.Strokes.Length);
        Assert.Same(horizontal, original.Strokes[0]);

        // A point without another centerline crossing it removes the whole stroke.
        Assert.Empty(VectorInkLayerData.Empty.Add(Line(new InkNode(1, 1))).EraseToIntersections(0, 0).Strokes);
        Assert.False((original with { Version = 2 }).IsValid());
        Assert.False((original with { Strokes = [Line(new InkNode(float.NaN, 1))] }).IsValid());
    }

    [AvaloniaFact]
    public void BrushWidthAndIntersectionEraserDriveEditableHistoryAndOraRoundTrip()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        var path = Path.Combine(Path.GetTempPath(), $"gmpdt-vector-ink-{Guid.NewGuid():N}.ora");
        try
        {
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
            window.FindControl<ToggleButton>("VectorInkBrush")!.IsChecked = true;
            var start = ImagePoint(window, view, 20, 100);
            var end = ImagePoint(window, view, 200, 100);
            var initialHistory = document.HI;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(document.Layers);
            Assert.Equal(initialHistory, document.HI);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, document.Layers.Count);
            Assert.Equal(initialHistory + 1, document.HI);
            Assert.Equal("Editable Ink", document.Active.Name);
            Assert.Single(document.Active.Settings.VectorInk.Strokes);

            DrawLine(window, view, 60, 50, 60, 150);
            DrawLine(window, view, 155, 50, 155, 150);
            var layer = document.Active;
            var beforeWidth = layer.Settings.VectorInk;
            Assert.Equal(3, beforeWidth.Strokes.Length);

            window.FindControl<NumericUpDown>("BrushSize")!.Value = 12;
            var widthMode = window.FindControl<ToggleButton>("VectorInkWidthPicker")!;
            Assert.True(widthMode.IsVisible);
            widthMode.IsChecked = true;
            Click(window, ImagePoint(window, view, 110, 100));
            Assert.Equal(12, layer.Settings.VectorInk.Strokes[0].Width);
            Assert.Equal(beforeWidth.Strokes[0].Points, layer.Settings.VectorInk.Strokes[0].Points);
            var beforeErase = layer.Settings.VectorInk;
            Assert.True(Alpha(layer, 110, 100) > 0);

            window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
            Click(window, ImagePoint(window, view, 110, 100));
            Assert.Equal(4, layer.Settings.VectorInk.Strokes.Length);
            Assert.Equal(0, Alpha(layer, 110, 100));
            Assert.True(Alpha(layer, 30, 100) > 0);
            Assert.True(Alpha(layer, 60, 60) > 0);
            Assert.True(Alpha(layer, 175, 100) > 0);
            Assert.Equal(initialHistory + 5, document.HI);

            document.Undo();
            Assert.Same(beforeErase, document.Active.Settings.VectorInk);
            Assert.True(Alpha(document.Active, 110, 100) > 0);
            document.Redo();
            Assert.Equal(0, Alpha(document.Active, 110, 100));

            Ora.Save(document, path, includeTimelapse: false);
            using var reopened = Ora.Load(path);
            Assert.Equal(4, reopened.Active.Settings.VectorInk.Strokes.Length);
            Assert.Equal(12, reopened.Active.Settings.VectorInk.Strokes[0].Width);
            Assert.Equal(document.Active.Settings.VectorInk.Strokes[0].Points, reopened.Active.Settings.VectorInk.Strokes[0].Points);
            Assert.Equal(Px.Get(document.Active.Bmp), Px.Get(reopened.Active.Bmp));

            // A normal destructive edit may bake the vector metadata, but undo restores it.
            var savedModel = reopened.Active.Settings.VectorInk;
            reopened.FlipLayer(true);
            Assert.Null(reopened.Active.Settings.VectorInk);
            reopened.Undo();
            Assert.Same(savedModel, reopened.Active.Settings.VectorInk);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void CancellingGestureLeavesRasterUntouchedAndOrdinaryBrushStillPaints()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp)) graphics.Clear(SD.Color.Transparent);
            document.Commit("Transparent fixture");
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
            var brush = window.FindControl<ToggleButton>("VectorInkBrush")!;
            brush.IsChecked = true;
            var start = ImagePoint(window, view, 20, 60);
            var end = ImagePoint(window, view, 160, 60);
            int before = document.HI;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, document.HI);
            Assert.Null(document.Active.Settings.VectorInk);
            Assert.Equal(0, Alpha(document.Active, 100, 60));

            brush.IsChecked = false;
            DrawLine(window, view, 20, 60, 160, 60);
            Assert.Single(document.Layers);
            Assert.Null(document.Active.Settings.VectorInk);
            Assert.True(Alpha(document.Active, 100, 60) > 0);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    private static int Alpha(Layer layer, int x, int y) => layer.Bmp.GetPixel(x, y).A;

    private static void DrawLine(MainWindow window, DocumentView view, int startX, int startY, int endX, int endY)
    {
        var end = ImagePoint(window, view, endX, endY);
        window.MouseDown(ImagePoint(window, view, startX, startY), MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(MainWindow window, Point at)
    {
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static Point ImagePoint(Window window, DocumentView view, int x, int y) =>
        view.TranslatePoint(new Point(view.PanX + x * view.Zoom, view.PanY + y * view.Zoom), window)!.Value;
}
