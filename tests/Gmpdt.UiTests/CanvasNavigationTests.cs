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
using Avalonia.Media;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Headless coverage for the WinForms-style Zoom and Pan tools: placement after
/// the selection tools, anchored zoom on left/right clicks, tool-driven panning,
/// and a guarantee that navigation never dirties the document or its history.
/// </summary>
public class CanvasNavigationTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }
        public DocumentView View { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View");
            Assert.NotNull(View);
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            int count = State(Window).GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));

    private static JsonElement State(MainWindow window) => Execute(window, "get_state");

    private static string ActiveTool(MainWindow window) =>
        State(window).GetProperty("activeTool").GetString();

    private static void ActivateTool(Window window, string name)
    {
        var box = window.FindControl<ListBox>("ToolBox");
        var item = box.Items.OfType<ListBoxItem>().Single(entry => AutomationProperties.GetName(entry) == name);
        box.SelectedItem = item;
        Dispatcher.UIThread.RunJobs();
    }

    private static Point ToWindow(DocumentView view, Window window, float ix, float iy)
    {
        var rect = view.ImageRect;
        Assert.True(rect.Width > 0, "image rect should be laid out");
        var local = new Point(rect.X + ix * view.Zoom, rect.Y + iy * view.Zoom);
        var translated = view.TranslatePoint(local, window);
        Assert.NotNull(translated);
        return translated.Value;
    }

    [AvaloniaFact]
    public void Zoom_And_Pan_Sit_After_Selection_Tools_Before_Paint_Bucket_With_Vector_Icons()
    {
        using var s = new Session();
        var items = s.Window.FindControl<ListBox>("ToolBox").Items.OfType<ListBoxItem>().ToArray();
        string[] names = items.Select(entry => AutomationProperties.GetName(entry)).ToArray();

        int wand = Array.IndexOf(names, "Magic Wand");
        int zoom = Array.IndexOf(names, "Zoom");
        int pan = Array.IndexOf(names, "Pan");
        int bucket = Array.IndexOf(names, "Paint Bucket");

        Assert.True(wand >= 0 && zoom >= 0 && pan >= 0 && bucket >= 0, "all navigation and adjacent tools should be present");
        Assert.Equal("Move Selected Pixels", names[wand + 1]);
        Assert.Equal("Move Selection", names[wand + 2]);
        Assert.Equal(wand + 3, zoom);
        Assert.Equal(zoom + 1, pan);
        Assert.Equal(pan + 1, bucket);

        foreach (string name in new[] { "Zoom", "Pan" })
        {
            var icon = Assert.IsType<Image>(items.Single(entry => AutomationProperties.GetName(entry) == name).Content);
            Assert.IsType<DrawingImage>(icon.Source);
        }
    }

    [AvaloniaFact]
    public void Zoom_Tool_Anchors_Left_In_And_Right_Out_Without_Touching_Document()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var doc = view.Document;
        Assert.False(doc.Dirty);
        int initialHistory = doc.HI;

        ActivateTool(window, "Zoom");
        Assert.Equal("Zoom", ActiveTool(window));

        var rect = view.ImageRect;
        float ix = 220, iy = 160;
        var local = new Point(rect.X + ix * view.Zoom, rect.Y + iy * view.Zoom);
        var click = view.TranslatePoint(local, window);
        Assert.NotNull(click);

        double startZoom = view.Zoom;
        double expectedIn = Math.Clamp(startZoom * 1.25, 0.02, 64);
        window.MouseDown(click.Value, MouseButton.Left);
        window.MouseUp(click.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(view.Zoom, expectedIn - 1e-6, expectedIn + 1e-6);
        var anchoredIn = view.ToImageUnclamped(local);
        Assert.InRange(anchoredIn.X, ix - 0.01, ix + 0.01);
        Assert.InRange(anchoredIn.Y, iy - 0.01, iy + 0.01);
        Assert.Equal(initialHistory, doc.HI);
        Assert.False(doc.Dirty);

        double beforeOut = view.Zoom;
        double expectedOut = Math.Clamp(beforeOut * 0.8, 0.02, 64);
        window.MouseDown(click.Value, MouseButton.Right);
        window.MouseUp(click.Value, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(view.Zoom, expectedOut - 1e-6, expectedOut + 1e-6);
        var anchoredOut = view.ToImageUnclamped(local);
        Assert.InRange(anchoredOut.X, ix - 0.01, ix + 0.01);
        Assert.InRange(anchoredOut.Y, iy - 0.01, iy + 0.01);
        Assert.Equal(initialHistory, doc.HI);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Pan_Tool_Drag_Pans_Without_Touching_Document()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var doc = view.Document;
        Assert.False(doc.Dirty);
        int initialHistory = doc.HI;

        ActivateTool(window, "Pan");
        Assert.Equal("Pan", ActiveTool(window));

        var rect = view.ImageRect;
        var local = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var start = view.TranslatePoint(local, window);
        Assert.NotNull(start);

        double panX = view.PanX, panY = view.PanY, zoom = view.Zoom;
        const double dx = 60, dy = -40;
        var end = start.Value + new Vector(dx, dy);

        window.MouseDown(start.Value, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(view.PanX, panX + dx - 1e-6, panX + dx + 1e-6);
        Assert.InRange(view.PanY, panY + dy - 1e-6, panY + dy + 1e-6);
        Assert.Equal(zoom, view.Zoom);
        Assert.Equal(initialHistory, doc.HI);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Middle_Button_Pan_Still_Works_While_A_Painting_Tool_Is_Active()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var doc = view.Document;
        Assert.Equal("Brush", ActiveTool(window));
        Assert.False(doc.Dirty);
        int initialHistory = doc.HI;

        var rect = view.ImageRect;
        var local = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var start = view.TranslatePoint(local, window);
        Assert.NotNull(start);

        double panX = view.PanX, panY = view.PanY;
        const double dx = -30, dy = 25;
        var end = start.Value + new Vector(dx, dy);

        window.MouseDown(start.Value, MouseButton.Middle);
        window.MouseMove(end, RawInputModifiers.MiddleMouseButton);
        window.MouseUp(end, MouseButton.Middle);
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(view.PanX, panX + dx - 1e-6, panX + dx + 1e-6);
        Assert.InRange(view.PanY, panY + dy - 1e-6, panY + dy + 1e-6);
        Assert.Equal(initialHistory, doc.HI);
        Assert.False(doc.Dirty);
    }
}
