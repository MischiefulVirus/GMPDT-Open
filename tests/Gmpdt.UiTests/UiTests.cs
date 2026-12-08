using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class UiTests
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

        public void Dispose() => Window.Close();
    }

    private static Point ToWindow(DocumentView view, Window window, float ix, float iy)
    {
        var rect = view.ImageRect;
        Assert.True(rect.Width > 0, "image rect should be laid out");
        var local = new Point(rect.X + ix * view.Zoom, rect.Y + iy * view.Zoom);
        var p = view.TranslatePoint(local, window);
        Assert.NotNull(p);
        return p.Value;
    }

    private static (float X, float Y) CenterOf(DocumentView view) =>
        (view.Document.W / 2f, view.Document.H / 2f);

    private static int PixelAt(DocumentView view, int x, int y)
    {
        var bmp = view.Document.Composite();
        var data = Px.Get(bmp);
        return data[y * bmp.Width + x];
    }

    private static void ClickButton(Window window, string content)
    {
        var button = window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => Equals(b.Content, content));
        Assert.NotNull(button);
        var p = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
        Assert.NotNull(p);
        window.MouseDown(p.Value, MouseButton.Left);
        window.MouseUp(p.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Window_Shows_Document_With_Layout()
    {
        using var s = new Session();
        var view = s.View;
        Assert.Equal(1024, view.Document.W);
        Assert.Equal(768, view.Document.H);
        Assert.Single(view.Document.Layers);
        Assert.True(view.Zoom > 0.1 && view.Zoom < 4, $"unexpected fit zoom {view.Zoom}");
        s.Window.CaptureRenderedFrame();
        Assert.True(view.ImageRect.Width > 0);
    }

    [AvaloniaFact]
    public void Brush_Stroke_Paints_Pixels_And_Undo_Restores()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var center = CenterOf(view);
        int cx = (int)center.X, cy = (int)center.Y;
        int before = PixelAt(view, cx, cy);

        var p1 = ToWindow(view, window, center.X - 40, center.Y);
        var p2 = ToWindow(view, window, center.X + 40, center.Y);
        window.MouseDown(p1, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(new Point((p1.X + p2.X) / 2, p1.Y), RawInputModifiers.LeftMouseButton);
        window.MouseMove(p2, RawInputModifiers.LeftMouseButton);
        window.MouseUp(p2, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        int painted = PixelAt(view, cx, cy);
        Assert.NotEqual(before, painted);
        Assert.Equal(255, (painted >> 24) & 255);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, PixelAt(view, cx, cy));

        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(painted, PixelAt(view, cx, cy));
    }

    [AvaloniaFact]
    public void Keyboard_Shortcuts_Switch_Tools()
    {
        using var s = new Session();
        var window = s.Window;
        var combo = window.FindControl<ComboBox>("ToolBox");
        Assert.NotNull(combo);
        Assert.Equal(0, combo.SelectedIndex);

        window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, combo.SelectedIndex);

        window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, combo.SelectedIndex);

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, combo.SelectedIndex);

        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, combo.SelectedIndex);
    }

    [AvaloniaFact]
    public void Layer_Buttons_Add_Duplicate_And_Delete()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        Assert.Single(view.Document.Layers);

        ClickButton(window, "Add");
        Assert.Equal(2, view.Document.Layers.Count);

        ClickButton(window, "Duplicate");
        Assert.Equal(3, view.Document.Layers.Count);

        ClickButton(window, "Delete");
        Assert.Equal(2, view.Document.Layers.Count);

        ClickButton(window, "Merge");
        Assert.Single(view.Document.Layers);
    }

    [AvaloniaFact]
    public void Rectangle_Select_Then_Deselect_Keyboard()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        window.KeyPressQwerty(PhysicalKey.R, RawInputModifiers.None);
        var c = CenterOf(view);
        var p1 = ToWindow(view, window, c.X - 100, c.Y - 80);
        var p2 = ToWindow(view, window, c.X + 100, c.Y + 80);
        window.MouseDown(p1, MouseButton.Left);
        window.MouseMove(p2, RawInputModifiers.LeftMouseButton);
        window.MouseUp(p2, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(view.Document.Mask);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(view.Document.Mask);
    }

    [AvaloniaFact]
    public void Clipboard_Copy_And_Paste_Adds_Cropped_Layer()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        window.KeyPressQwerty(PhysicalKey.R, RawInputModifiers.None);
        var c = CenterOf(view);
        var p1 = ToWindow(view, window, c.X - 100, c.Y - 60);
        var p2 = ToWindow(view, window, c.X + 100, c.Y + 60);
        window.MouseDown(p1, MouseButton.Left);
        window.MouseMove(p2, RawInputModifiers.LeftMouseButton);
        window.MouseUp(p2, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(view.Document.Mask);

        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        var doc = view.Document;
        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal("Pasted", doc.Active.Name);
        var pasted = Px.Get(doc.Active.Bmp);
        int inside = ((int)c.Y * doc.W) + (int)c.X;
        Assert.Equal(255, (pasted[inside] >> 24) & 255);
        Assert.Equal(0, (pasted[5] >> 24) & 255);
    }

    [Fact]
    public void Ora_RoundTrip_Preserves_Layers_And_Pixels()
    {
        using var doc = new Document(48, 40, true);
        doc.Layers.Add(new Layer(Px.Make(48, 40), "Ink"));
        doc.Cur = doc.Layers.Count - 1;
        var px = Px.Get(doc.Active.Bmp);
        px[20 * 48 + 21] = unchecked((int)0xFF3366CC);
        Px.Set(doc.Active.Bmp, px);
        doc.Commit("Test");

        string path = Path.Combine(Path.GetTempPath(), "gmpdt-test-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            DocumentIo.Save(doc, path);
            Assert.True(File.Exists(path));

            using var reopened = DocumentIo.Open(path);
            Assert.Equal(2, reopened.Layers.Count);
            var data = Px.Get(reopened.Composite());
            Assert.Equal(unchecked((int)0xFF3366CC), data[20 * 48 + 21]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Png_Export_Round_Trip()
    {
        using var doc = new Document(32, 24, true);
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-test-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            DocumentIo.Export(doc.Composite(), path);
            using var loaded = DocumentIo.Open(path);
            Assert.Equal(32, loaded.W);
            Assert.Equal(24, loaded.H);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
