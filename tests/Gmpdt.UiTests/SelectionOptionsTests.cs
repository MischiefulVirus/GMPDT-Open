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

namespace Gmpdt.UiTests;

/// <summary>
/// Headless coverage for the Tolerance, Contiguous/Global, selection Mode and
/// sampling options. These drive the real Avalonia controls and canvas tools;
/// no interactive desktop is involved.
/// </summary>
public class SelectionOptionsTests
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

    private static void DragRectangle(Window window, DocumentView view, float x0, float y0, float x1, float y1)
    {
        window.MouseDown(ToWindow(view, window, x0, y0), MouseButton.Left);
        window.MouseMove(ToWindow(view, window, x1, y1), RawInputModifiers.LeftMouseButton);
        window.MouseUp(ToWindow(view, window, x1, y1), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void SetCombo(Window window, string name, int index)
    {
        window.FindControl<ComboBox>(name).SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
    }

    private static bool Visible(Window window, string name) =>
        window.FindControl<StackPanel>(name).IsVisible;

    private static void SeedRectangle(Document doc, int x0, int y0, int x1, int y1)
    {
        var mask = new byte[doc.W * doc.H];
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                mask[y * doc.W + x] = 255;
        doc.SetSelection(mask, SelMode.Replace);
        doc.Commit("Rectangle Select", pixels: false, selectionOnly: true);
    }

    private static void PaintWandStrip(Document doc)
    {
        const int red = unchecked((int)0xFFFF0000);
        const int blue = unchecked((int)0xFF0000FF);
        const int white = unchecked((int)0xFFFFFFFF);
        var pixels = Px.Get(doc.Active.Bmp);
        Array.Fill(pixels, white);
        for (int x = 100; x < 150; x++) pixels[100 * doc.W + x] = red;
        for (int x = 150; x < 200; x++) pixels[100 * doc.W + x] = blue;
        for (int x = 200; x < 250; x++) pixels[100 * doc.W + x] = red;
        Px.Set(doc.Active.Bmp, pixels);
        doc.Commit("Setup");
        doc.MarkSaved();
    }

    [AvaloniaFact]
    public void Tolerance_Defaults_To_Fifty_And_Clamps_To_Zero_Through_Hundred()
    {
        using var s = new Session();
        var tolerance = s.Window.FindControl<NumericUpDown>("Tolerance");
        Assert.NotNull(tolerance);
        Assert.Equal(50m, tolerance.Value);
        Assert.Equal(0m, tolerance.Minimum);
        Assert.Equal(100m, tolerance.Maximum);
        Assert.True(tolerance.ClipValueToMinMax);
    }

    [AvaloniaFact]
    public void Options_Are_Only_Visible_For_Their_Tools()
    {
        using var s = new Session();
        var window = s.Window;
        string[] panels = { "ToleranceOptions", "SelectionModeOptions", "SamplingOptions" };
        Assert.All(panels, name => Assert.False(Visible(window, name)));

        ClickTool(window, "Magic Wand");
        Assert.Equal("MagicWand", State(window).GetProperty("activeTool").GetString());
        Assert.True(Visible(window, "ToleranceOptions"));
        Assert.True(Visible(window, "SelectionModeOptions"));
        Assert.True(Visible(window, "SamplingOptions"));

        ClickTool(window, "Paint Bucket");
        Assert.True(Visible(window, "ToleranceOptions"));
        Assert.False(Visible(window, "SelectionModeOptions"));
        Assert.False(Visible(window, "SamplingOptions"));

        ClickTool(window, "Color Picker");
        Assert.False(Visible(window, "ToleranceOptions"));
        Assert.False(Visible(window, "SelectionModeOptions"));
        Assert.True(Visible(window, "SamplingOptions"));

        ClickTool(window, "Rectangle Select");
        Assert.False(Visible(window, "ToleranceOptions"));
        Assert.True(Visible(window, "SelectionModeOptions"));
        Assert.False(Visible(window, "SamplingOptions"));
    }

    [AvaloniaFact]
    public void Wand_Contiguous_Option_Selects_Only_The_Connected_Region()
    {
        using var s = new Session();
        var doc = s.View.Document;
        PaintWandStrip(doc);

        ClickTool(s.Window, "Magic Wand");
        SetCombo(s.Window, "ContiguousMode", 0);
        ClickCanvas(s.Window, s.View, 120, 100);

        Assert.NotNull(doc.Mask);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 120]);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 140]);
        Assert.Equal(0, (int)doc.Mask[100 * doc.W + 160]);
        Assert.Equal(0, (int)doc.Mask[100 * doc.W + 220]);
    }

    [AvaloniaFact]
    public void Wand_Global_Option_Selects_All_Matching_Pixels()
    {
        using var s = new Session();
        var doc = s.View.Document;
        PaintWandStrip(doc);

        ClickTool(s.Window, "Magic Wand");
        SetCombo(s.Window, "ContiguousMode", 1);
        ClickCanvas(s.Window, s.View, 120, 100);

        Assert.NotNull(doc.Mask);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 120]);
        Assert.Equal(0, (int)doc.Mask[100 * doc.W + 160]);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 220]);
    }

    [AvaloniaFact]
    public void Marquee_Selection_Mode_Combines_Masks_With_Actual_Pixels()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = s.View.Document;

        ClickTool(window, "Rectangle Select");

        // Union: both the overlap and both exclusive regions remain selected.
        SeedRectangle(doc, 100, 100, 200, 200);
        SetCombo(window, "SelectionMode", 1);
        DragRectangle(window, s.View, 150, 150, 250, 250);
        Assert.Equal(255, (int)doc.Mask[110 * doc.W + 110]);
        Assert.Equal(255, (int)doc.Mask[170 * doc.W + 170]);
        Assert.Equal(255, (int)doc.Mask[230 * doc.W + 230]);

        // Intersect: only the overlap between the old and new rectangles survives.
        SeedRectangle(doc, 100, 100, 200, 200);
        SetCombo(window, "SelectionMode", 3);
        DragRectangle(window, s.View, 150, 150, 250, 250);
        Assert.Equal(0, (int)doc.Mask[110 * doc.W + 110]);
        Assert.Equal(255, (int)doc.Mask[170 * doc.W + 170]);
        Assert.Equal(0, (int)doc.Mask[230 * doc.W + 230]);

        // Xor: the overlap is removed while both exclusive regions stay selected.
        SeedRectangle(doc, 100, 100, 200, 200);
        SetCombo(window, "SelectionMode", 4);
        DragRectangle(window, s.View, 150, 150, 250, 250);
        Assert.Equal(255, (int)doc.Mask[110 * doc.W + 110]);
        Assert.Equal(0, (int)doc.Mask[170 * doc.W + 170]);
        Assert.Equal(255, (int)doc.Mask[230 * doc.W + 230]);
    }

    [AvaloniaFact]
    public void Color_Picker_Samples_The_Active_Layer_Or_The_Composite()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = s.View.Document;

        const int red = unchecked((int)0xFFFF0000);
        const int blue = unchecked((int)0xFF0000FF);
        Px.Set(doc.Active.Bmp, Enumerable.Repeat(blue, doc.W * doc.H).ToArray());
        doc.AddLayer(false);
        var top = Px.Get(doc.Active.Bmp);
        for (int y = 100; y < 200; y++)
            for (int x = 100; x < 200; x++)
                top[y * doc.W + x] = red;
        Px.Set(doc.Active.Bmp, top);
        doc.Cur = 0;
        doc.Touch();
        doc.Commit("Setup");
        doc.MarkSaved();

        var hex = window.FindControl<TextBox>("PrimaryHex");

        ClickTool(window, "Color Picker");
        SetCombo(window, "SamplingMode", 0);
        ClickCanvas(window, s.View, 150, 150);
        Assert.Equal("#0000FF", hex.Text);

        SetCombo(window, "SamplingMode", 1);
        ClickCanvas(window, s.View, 150, 150);
        Assert.Equal("#FF0000", hex.Text);
    }
}
