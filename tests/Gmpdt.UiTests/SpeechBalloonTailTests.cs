// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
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
using SD2D = System.Drawing.Drawing2D;

namespace Gmpdt.UiTests;

public sealed class SpeechBalloonTailTests
{
    [AvaloniaFact]
    public void Aim_outside_body_persists_in_ora_and_reediting_is_one_undo()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        var temp = Directory.CreateTempSubdirectory("gmpdt-balloon-");
        try
        {
            Prepare(window);
            int before = doc.HI;
            Drag(window, view, 80, 60, 200, 160);
            Drag(window, view, 116, 160, 245, 100); // Tail only; the body does not move.
            Assert.Equal(before, doc.HI);
            Assert.Single(doc.Layers);
            Commit(window);
            var first = Assert.IsType<ShapeLayerData>(doc.Active.Settings.Shape);
            Assert.Equal(before + 1, doc.HI);
            Assert.Equal(2, doc.Layers.Count);
            Assert.Equal(25, first.Kind);
            Assert.Equal(16, first.Geometry.Length);
            Near(80, first.X); Near(60, first.Y); Near(120, first.W); Near(100, first.H);
            Near(245, first.Geometry[14]); Near(100, first.Geometry[15]);
            var original = Px.Get(doc.Active.Bmp);
            Assert.NotEqual(0, original[100 * doc.W + 220] >>> 24);
            Assert.NotEqual(0, original[100 * doc.W + 140] >>> 24);
            Assert.Equal(0, original[100 * doc.W + 65] >>> 24);

            string file = Path.Combine(temp.FullName, "dialogue.ora");
            DocumentIo.Save(doc, file);
            using var loaded = DocumentIo.Open(file);
            var layer = loaded.Layers.Single(l => l.Settings.Shape != null);
            Assert.Equal(first.Geometry, layer.Settings.Shape!.Geometry);
            Assert.Equal(original, Px.Get(layer.Bmp));

            Assert.True(window.OpenVectorLayer());
            Drag(window, view, 245, 100, 48, 100);
            Commit(window);
            Assert.Equal(2, doc.Layers.Count);
            Assert.Equal(before + 2, doc.HI);
            var second = Assert.IsType<ShapeLayerData>(doc.Active.Settings.Shape);
            Near(48, second.Geometry[14]); Near(100, second.Geometry[15]);
            Near(first.X, second.X); Near(first.W, second.W);
            var left = Px.Get(doc.Active.Bmp);
            Assert.NotEqual(0, left[100 * doc.W + 64] >>> 24);
            Assert.Equal(0, left[100 * doc.W + 220] >>> 24);
            doc.Undo();
            Assert.Equal(first.Geometry, doc.Active.Settings.Shape!.Geometry);
            Assert.Equal(original, Px.Get(doc.Active.Bmp));
        }
        finally { doc.MarkSaved(); window.Close(); temp.Delete(true); }
    }

    [AvaloniaFact]
    public void Unmoved_handle_preserves_archived_pixels_and_legacy_geometry()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            Prepare(window);
            Drag(window, view, 80, 60, 200, 160);
            Commit(window);
            var legacy = Assert.IsType<ShapeLayerData>(doc.Active.Settings.Shape);
            Assert.Equal(14, legacy.Geometry.Length);
            // Independent reference from the archived WinForms Ellipse Callout, not the new
            // builder. Compare every filled pixel, not just the saved shape's bounding box.
            using var reference = Px.Make(doc.W, doc.H);
            using (var path = new SD2D.GraphicsPath())
            using (var g = SD.Graphics.FromImage(reference))
            using (var ink = new SD.SolidBrush(SD.Color.FromArgb(legacy.First)))
            {
                SD.PointF P(float x, float y) => new(legacy.X + x * legacy.W, legacy.Y + y * legacy.H);
                path.AddBezier(P(.5f, 0), P(.8f, 0), P(1, .14f), P(1, .39f));
                path.AddBezier(P(1, .39f), P(1, .62f), P(.85f, .76f), P(.6f, .79f));
                path.AddLines(new[] { P(.6f, .79f), P(.3f, 1), P(.34f, .77f) });
                path.AddBezier(P(.34f, .77f), P(.12f, .72f), P(0, .57f), P(0, .39f));
                path.AddBezier(P(0, .39f), P(0, .14f), P(.21f, 0), P(.5f, 0));
                path.CloseFigure();
                g.SmoothingMode = SD2D.SmoothingMode.None;
                g.PixelOffsetMode = SD2D.PixelOffsetMode.Half;
                g.FillPath(ink, path);
            }
            var original = Px.Get(reference);
            Assert.Equal(original, Px.Get(doc.Active.Bmp));
            Assert.True(window.OpenVectorLayer());
            Drag(window, view, 116, 160, 116, 160); // Clicking the handle alone is not opting in.
            Commit(window);
            var reopened = Assert.IsType<ShapeLayerData>(doc.Active.Settings.Shape);
            Assert.Equal(legacy.Geometry, reopened.Geometry);
            Assert.Equal(original, Px.Get(doc.Active.Bmp));
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public void Moving_and_resizing_body_carries_tail_and_inside_tip_hides_it()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            Prepare(window);
            Drag(window, view, 80, 60, 200, 160);
            Drag(window, view, 116, 160, 224, 100); // Relative position = (1.2, .4).
            Drag(window, view, 145, 100, 165, 110); // Translate body by (20, 10).
            Drag(window, view, 220, 170, 250, 190); // Resize to (150,120), same upper-left.
            Commit(window);
            var moved = Assert.IsType<ShapeLayerData>(doc.Active.Settings.Shape);
            Near(100, moved.X); Near(70, moved.Y); Near(150, moved.W); Near(120, moved.H);
            Near(280, moved.Geometry[14]); Near(118, moved.Geometry[15]);
            Assert.True(window.OpenVectorLayer());
            Drag(window, view, 280, 118, 175, 117);
            Commit(window);
            var hidden = Assert.IsType<ShapeLayerData>(doc.Active.Settings.Shape);
            Near(175, hidden.Geometry[14]); Near(117, hidden.Geometry[15]);
            Assert.NotEqual(0, doc.Active.Bmp.GetPixel(175, 117).A);
            Assert.Equal(0, doc.Active.Bmp.GetPixel(263, 118).A);
            Assert.Equal(0, doc.Active.Bmp.GetPixel(175, 178).A);
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    private static void Prepare(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
        window.FindControl<ToggleButton>("VectorLayerToggle")!.IsChecked = true;
        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        window.FindControl<ComboBox>("ShapePreset")!.SelectedIndex = 25;
        window.FindControl<ComboBox>("ShapeFill")!.SelectedIndex = 1;
        window.FindControl<ToggleButton>("BrushAntialias")!.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(MainWindow window, DocumentView view, int fromX, int fromY, int toX, int toY)
    {
        Point P(int x, int y) =>
            view.TranslatePoint(new Point(view.PanX + view.Zoom * x, view.PanY + view.Zoom * y), window)!.Value;
        window.MouseDown(P(fromX, fromY), MouseButton.Left);
        window.MouseMove(P(toX, toY), RawInputModifiers.LeftMouseButton);
        window.MouseUp(P(toX, toY), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Commit(MainWindow window)
    {
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Near(float expected, float actual) => Assert.InRange(actual, expected - 1f, expected + 1f);
}
