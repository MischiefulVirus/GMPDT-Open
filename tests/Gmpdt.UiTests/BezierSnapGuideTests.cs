// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class BezierSnapGuideTests
{
    private static readonly BezierSnapGuide Arch = new(
        new SD.PointF(90.5f, 200.5f), new SD.PointF(90.5f, 70.5f),
        new SD.PointF(250.5f, 70.5f), new SD.PointF(250.5f, 200.5f));

    [Fact]
    public void NearestCurveUsesScreenDistanceAndPaintPathVisitsBendInBothDirections()
    {
        var guides = new CanvasDrawingGuides { Curve = Arch };
        var near = new SD.PointF(90.5f, 205.5f);
        Assert.Null(guides.Begin(near, 2));
        var stroke = Assert.IsType<CanvasGuideProjection>(guides.Begin(near, 1));
        var trace = new List<SD.PointF>();
        Assert.True(stroke.TraceCurve(near, trace.Add));
        Assert.True(stroke.TraceCurve(Arch.End, trace.Add));
        Assert.Equal(Arch.Start, trace[0]);
        Assert.Equal(Arch.End, trace[^1]);
        Assert.Contains(trace, p => p.Y < 104 && p.X > 167 && p.X < 174);
        int count = trace.Count;
        stroke.TraceCurve(Arch.Start, trace.Add);
        Assert.Equal(Arch.Start, trace[^1]);
        Assert.Contains(trace.Skip(count), p => p.Y < 104 && p.X > 167 && p.X < 174);

        guides.Add(CanvasGuideKind.Horizontal, new SD.PointF(0, 205));
        var orthogonal = Assert.IsType<CanvasGuideProjection>(guides.Begin(near, 1));
        Assert.False(orthogonal.TraceCurve(near, trace.Add));
        Assert.Equal(205, orthogonal.Map(near).Y);
        guides.Snap = false;
        Assert.Null(guides.Begin(near, 1));
    }

    [AvaloniaFact]
    public void CanvasCanPlaceAndEditCurveWithoutPaintingOrDirtyingDocument()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var document = view.Document;
            using (window.CaptureRenderedFrame()) { }
            int history = document.HI;
            ClickMenu(window, "Place Bézier Guide");
            for (int i = 0; i < 4; i++) ClickAt(window, view, Arch[i]);
            var state = window.ActiveDrawingGuides!;
            var placed = Assert.IsType<BezierSnapGuide>(state.Curve);
            Assert.Equal(Arch.Control1.Y, placed.Control1.Y, 1);

            ClickMenu(window, "Edit Bézier Handles");
            Drag(window, view, placed.Control1, new SD.PointF(placed.Control1.X, 90.5f));
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(placed, state.Curve);

            ClickMenu(window, "Edit Bézier Handles");
            Drag(window, view, placed.Control1, new SD.PointF(placed.Control1.X, 90.5f));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(90.5f, state.Curve!.Value.Control1.Y, 1);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.Equal(255, document.Active.Bmp.GetPixel(90, 90).R);

            ClickMenu(window, "Remove Bézier Guide");
            Assert.Null(state.Curve);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SparseBrushAndEraserGesturesFollowCurveAndUndoAsOneStroke()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var document = view.Document;
            using (window.CaptureRenderedFrame()) { }
            window.ActiveDrawingGuides!.Curve = Arch;
            int history = document.HI;

            // Only endpoints are sent, so a chord-based implementation misses the top of the arch.
            Drag(window, view, Arch.Start, Arch.End, move: false);
            Assert.Equal(history + 1, document.HI);
            Assert.InRange(document.Active.Bmp.GetPixel(170, 103).R, 0, 32);
            Assert.Equal(255, document.Active.Bmp.GetPixel(170, 200).R);

            window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
            Drag(window, view, Arch.Start, Arch.End, move: false);
            Assert.Equal(history + 2, document.HI);
            Assert.Equal(0, document.Active.Bmp.GetPixel(170, 103).A);
            Assert.Equal(255, document.Active.Bmp.GetPixel(170, 200).A);
            document.Undo();
            Assert.InRange(document.Active.Bmp.GetPixel(170, 103).R, 0, 32);
            document.Undo();
            Assert.False(document.Dirty);
            Assert.Equal(255, document.Active.Bmp.GetPixel(170, 103).R);
        }
        finally { window.Close(); }
    }

    private static void ClickMenu(MainWindow window, string name)
    {
        var root = window.FindControl<MenuItem>("DrawingGuidesMenu")!;
        var curve = root.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "Bézier Snap Guide");
        curve.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == name)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static Point At(Window window, DocumentView view, SD.PointF p) =>
        view.TranslatePoint(new Point(view.PanX + p.X * view.Zoom, view.PanY + p.Y * view.Zoom), window)!.Value;

    private static void ClickAt(Window window, DocumentView view, SD.PointF p)
    {
        var at = At(window, view, p);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(Window window, DocumentView view, SD.PointF from, SD.PointF to, bool move = true)
    {
        var start = At(window, view, from);
        var end = At(window, view, to);
        window.MouseDown(start, MouseButton.Left);
        if (move) window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
