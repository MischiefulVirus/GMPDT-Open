// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class QuickShapeTests
{
    [Fact]
    public void RecognizerRejectsTapsCornersOpenArcsAndTracedBackLines()
    {
        Assert.Null(Fit(new[] { new SD.PointF(1, 1), new SD.PointF(1, 1) }));
        Assert.Null(Fit(new[] { new SD.PointF(0, 0), new SD.PointF(100, 0), new SD.PointF(100, 120) }));
        Assert.Null(Fit(Outline(Math.PI).ToArray()));
        Assert.Null(Fit(new[] { new SD.PointF(0, 0), new SD.PointF(120, 0), new SD.PointF(90, 0), new SD.PointF(200, 0) }));
        Assert.Equal(PaintTool.Ellipse, Fit(Outline(Math.Tau).ToArray())!.Value.Tool);
        Assert.Equal(PaintTool.Line, Fit(new[] { new SD.PointF(0, 0), new SD.PointF(100, 3), new SD.PointF(200, 0) })!.Value.Tool);
    }

    [AvaloniaFact]
    public async Task HoldingARoughEllipseSnapsAndLeavesEditableHandlesUntilFinished()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            Prepare(window, view);
            Assert.True(window.FindControl<ToggleButton>("QuickShapeToggle")!.IsVisible);
            window.FindControl<ToggleButton>("QuickShapeToggle")!.IsChecked = true;
            int history = view.Document.HI;
            var rough = Outline(Math.Tau).ToArray();
            window.MouseDown(At(window, view, rough[0]), MouseButton.Left);
            foreach (var point in rough.Skip(1))
                window.MouseMove(At(window, view, point), RawInputModifiers.LeftMouseButton);
            // Exercise the real dispatcher timer while the mouse is still captured.
            for (int i = 0; i < 20 && Draft(window).GetProperty("name").GetString() != "Ellipse"; i++)
                await Task.Delay(75, TestContext.Current.CancellationToken);
           Assert.Equal("Ellipse", Draft(window).GetProperty("name").GetString());
            window.MouseUp(At(window, view, rough[^1]), MouseButton.Left);
            var draft = Draft(window);
            float width = draft.GetProperty("width").GetSingle();
            float height = draft.GetProperty("height").GetSingle();
            float x = draft.GetProperty("x").GetSingle(), y = draft.GetProperty("y").GetSingle();
            var corner = new SD.PointF(x + width, y + height);
            window.MouseDown(At(window, view, corner), MouseButton.Left);
            window.MouseMove(At(window, view, new SD.PointF(corner.X + 50, corner.Y + 45)), RawInputModifiers.LeftMouseButton);
            window.MouseUp(At(window, view, new SD.PointF(corner.X + 50, corner.Y + 45)), MouseButton.Left);
            Assert.True(Draft(window).GetProperty("width").GetSingle() > width + 30);
            Assert.Equal(history, view.Document.HI);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(history + 1, view.Document.HI);
            Assert.Equal("Ellipse", view.Document.Hist[view.Document.HI].Name);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Equal(history, view.Document.HI);
        }
        finally
        {
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReleasingEarlyOrDisablingGestureKeepsFreeformAndEscapeCancels()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            Prepare(window, view);
            var toggle = window.FindControl<ToggleButton>("QuickShapeToggle")!;
            int history = view.Document.HI;
            var first = At(window, view, new SD.PointF(200, 220));
            var last = At(window, view, new SD.PointF(420, 245));
            Assert.False(toggle.IsChecked == true);
            window.MouseDown(first, MouseButton.Left);
            window.MouseMove(last, RawInputModifiers.LeftMouseButton);
            Assert.False(window.TrySnapQuickShapeOnHold());
            window.MouseUp(last, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            toggle.IsChecked = true;
            window.MouseDown(first, MouseButton.Left);
            window.MouseMove(last, RawInputModifiers.LeftMouseButton);
            window.MouseUp(last, MouseButton.Left);
            Assert.False(window.TrySnapQuickShapeOnHold());
            Assert.NotEqual("Line", Draft(window).GetProperty("name").GetString());
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(JsonValueKind.Null, Draft(window).ValueKind);
            Assert.Equal(history, view.Document.HI);

            window.FindControl<ToggleButton>("VectorLayerToggle")!.IsChecked = true;
            window.FindControl<ComboBox>("LineMode")!.SelectedIndex = 1;
            window.MouseDown(first, MouseButton.Left);
            window.MouseMove(last, RawInputModifiers.LeftMouseButton);
            Assert.True(window.TrySnapQuickShapeOnHold());
            Assert.Equal("Line", Draft(window).GetProperty("name").GetString());
            window.MouseUp(last, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(history + 1, view.Document.HI);
            Assert.Equal(0, view.Document.Active.Settings.Shape.Kind);
            Assert.False(view.Document.Active.Settings.Shape.Curve);
            Assert.True(window.OpenVectorLayer());
            Assert.Equal("Line", Draft(window).GetProperty("name").GetString());
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(history + 1, view.Document.HI);
        }
        finally
        {
            view.Document.MarkSaved();
            window.Close();
        }
    }

    private static QuickShapeFit.Fit? Fit(SD.PointF[] points)
    {
        var bounds = SD.RectangleF.FromLTRB(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
        return QuickShapeFit.Recognize(points, bounds, 1);
    }

    private static IEnumerable<SD.PointF> Outline(double sweep)
    {
        for (int i = 0; i <= 24; i++)
        {
            double angle = sweep * i / 24;
            yield return new SD.PointF(335 + 115 * (float)Math.Cos(angle), 325 + 82 * (float)Math.Sin(angle));
        }
    }

    private static void Prepare(MainWindow window, DocumentView view)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        view.Fit();
        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        window.FindControl<ComboBox>("ShapePreset")!.SelectedIndex = 4;
        Dispatcher.UIThread.RunJobs();
    }

    private static Point At(Window window, DocumentView view, SD.PointF p)
        => view.TranslatePoint(new Point(view.ImageRect.X + p.X * view.Zoom, view.ImageRect.Y + p.Y * view.Zoom), window)!.Value;

    private static JsonElement Draft(MainWindow window)
        => JsonSerializer.SerializeToElement(window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { }))).GetProperty("pendingEdit");
}