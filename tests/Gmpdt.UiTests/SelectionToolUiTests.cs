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
/// Headless coverage for the visible Lasso Select and Magic Wand tools: real
/// tool activation, polygon selection pixels, and selection-only history that
/// never dirties the document.
/// </summary>
public class SelectionToolUiTests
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

    private static Point ToWindow(DocumentView view, Window window, float ix, float iy)
    {
        var rect = view.ImageRect;
        Assert.True(rect.Width > 0, "image rect should be laid out");
        var local = new Point(rect.X + ix * view.Zoom, rect.Y + iy * view.Zoom);
        var p = view.TranslatePoint(local, window);
        Assert.NotNull(p);
        return p.Value;
    }

    private static void ClickControl(Window window, Control control)
    {
        var p = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(p);
        window.MouseDown(p.Value, MouseButton.Left);
        window.MouseUp(p.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickTool(Window window, string name)
    {
        var item = window.FindControl<ListBox>("ToolBox").Items.OfType<ListBoxItem>()
            .Single(entry => AutomationProperties.GetName(entry) == name);
        ClickControl(window, item);
    }

    private static void ClickCanvas(Window window, DocumentView view, float ix, float iy)
    {
        var p = ToWindow(view, window, ix, iy);
        window.MouseDown(p, MouseButton.Left);
        window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void DragLasso(Window window, DocumentView view, MouseButton button,
        RawInputModifiers modifiers, params (float X, float Y)[] points)
    {
        var pressed = button == MouseButton.Right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton;
        window.MouseDown(ToWindow(view, window, points[0].X, points[0].Y), button, modifiers);
        for (int index = 1; index < points.Length; index++)
            window.MouseMove(ToWindow(view, window, points[index].X, points[index].Y), pressed | modifiers);
        window.MouseUp(ToWindow(view, window, points[^1].X, points[^1].Y), button, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Lasso_And_Wand_Appear_After_The_Marquee_Tools_With_Vector_Icons()
    {
        using var s = new Session();
        var items = s.Window.FindControl<ListBox>("ToolBox").Items.OfType<ListBoxItem>().ToArray();
        string[] names = items.Select(entry => AutomationProperties.GetName(entry)).ToArray();
        int rectangle = Array.IndexOf(names, "Rectangle Select");
        int ellipse = Array.IndexOf(names, "Ellipse Select");
        int lasso = Array.IndexOf(names, "Lasso Select");
        int wand = Array.IndexOf(names, "Magic Wand");

        Assert.Equal(ellipse, rectangle + 1);
        Assert.Equal(lasso, ellipse + 1);
        Assert.Equal(wand, lasso + 1);
        Assert.True(lasso >= 0 && wand >= 0, "both tools should be present");

        foreach (string name in new[] { "Lasso Select", "Magic Wand" })
        {
            var icon = Assert.IsType<Image>(items.Single(entry => AutomationProperties.GetName(entry) == name).Content);
            Assert.IsType<DrawingImage>(icon.Source);
        }
    }

    [AvaloniaFact]
    public void S_Key_Cycles_All_Four_Selection_Tools_In_WinForms_Order()
    {
        using var s = new Session();
        Assert.Equal("Brush", ActiveTool(s.Window));

        foreach (string expected in new[] { "RectSelect", "EllipseSelect", "LassoSelect", "MagicWand", "RectSelect" })
        {
            s.Window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(expected, ActiveTool(s.Window));
        }
    }

    [AvaloniaFact]
    public void Lasso_Commits_A_Polygon_Selection_Only_And_Undoes_Without_Dirtying()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var doc = view.Document;
        Assert.False(doc.Dirty);
        int initialHistory = doc.HI;

        ClickTool(window, "Lasso Select");
        Assert.Equal("LassoSelect", ActiveTool(window));

        int cx = doc.W / 2, cy = doc.H / 2;
        DragLasso(window, view, MouseButton.Left, RawInputModifiers.None,
            (cx - 100, cy + 60), (cx, cy - 90), (cx + 100, cy + 60));

        Assert.True(doc.HasSel);
        Assert.Equal(initialHistory + 1, doc.HI);
        Assert.Equal("Lasso Select", doc.Hist[doc.HI].Name);
        Assert.False(doc.Dirty);

        var mask = doc.Mask;
        Assert.Equal(255, (int)mask[cy * doc.W + cx]);
        // Inside the triangle's bounding box but outside the polygon: proves the
        // committed shape is the dragged polygon, not its rectangle.
        Assert.Equal(0, (int)mask[(cy - 70) * doc.W + (cx - 80)]);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(initialHistory, doc.HI);
        Assert.False(doc.HasSel);
        Assert.False(doc.Dirty);

        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.True(doc.HasSel);
        Assert.False(doc.Dirty);
        Assert.Equal(255, (int)doc.Mask[cy * doc.W + cx]);
    }

    [AvaloniaFact]
    public void Wand_Selects_The_Contiguous_Active_Layer_Region_And_Preserves_Saved_State()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var doc = view.Document;

        var pixels = Px.Get(doc.Active.Bmp);
        for (int y = 250; y < 350; y++)
            for (int x = 300; x < 400; x++)
                pixels[y * doc.W + x] = unchecked((int)0xFF000000);
        Px.Set(doc.Active.Bmp, pixels);
        doc.Commit("Setup");
        doc.MarkSaved();
        Assert.False(doc.Dirty);
        int initialHistory = doc.HI;

        ClickTool(window, "Magic Wand");
        Assert.Equal("MagicWand", ActiveTool(window));
        ClickCanvas(window, view, 350, 300);

        Assert.True(doc.HasSel);
        Assert.Equal(initialHistory + 1, doc.HI);
        Assert.Equal("Magic Wand", doc.Hist[doc.HI].Name);
        Assert.False(doc.Dirty);

        var mask = doc.Mask;
        Assert.Equal(255, (int)mask[300 * doc.W + 350]);
        Assert.Equal(0, (int)mask[240 * doc.W + 350]);
        Assert.Equal(0, (int)mask[300 * doc.W + 550]);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(initialHistory, doc.HI);
        Assert.False(doc.HasSel);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Right_Drag_Lasso_Subtracts_From_An_Existing_Selection()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var doc = view.Document;

        Execute(window, "select_rectangle", new { x = 200, y = 200, width = 400, height = 200 });
        Assert.True(doc.HasSel);
        Assert.False(doc.Dirty);

        ClickTool(window, "Lasso Select");
        DragLasso(window, view, MouseButton.Right, RawInputModifiers.None,
            (340, 270), (400, 210), (460, 270));

        Assert.True(doc.HasSel);
        Assert.Equal("Lasso Select", doc.Hist[doc.HI].Name);
        Assert.False(doc.Dirty);
        // The lasso interior is removed from the rectangle; untouched rectangle
        // pixels below the triangle stay selected.
        Assert.Equal(0, (int)doc.Mask[250 * doc.W + 400]);
        Assert.Equal(255, (int)doc.Mask[350 * doc.W + 400]);
    }
}
