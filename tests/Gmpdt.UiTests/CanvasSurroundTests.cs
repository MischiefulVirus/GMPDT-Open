// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CanvasSurroundTests
{
    [AvaloniaFact]
    public void Routed_Menu_Only_Opens_Outside_And_Persists_Without_Changing_Image_Or_Export()
    {
        string preference = Temp(".txt"), beforeFile = Temp(".png"), afterFile = Temp(".png");
        try
        {
            using (var session = new Session(preference))
            {
                var view = session.View;
                var doc = view.Document;
                Array.Fill(session.Source, 0);
                Px.Set(doc.Active.Bmp, session.Source);
                doc.Commit("Transparent test", preserveLayerAlpha: false);
                doc.MarkSaved();
                view.Refresh();
                session.Render();

                Point inside = view.ImageRect.Center;
                Point outside = new(12, 12);
                Assert.False(view.ImageRect.Contains(outside));
                var innerPixel = session.Pixel(view, inside);
                int history = doc.HI;
                using (var copy = doc.CopyExportComposite()) DocumentIo.Export(copy, beforeFile);
                session.Click(view, inside);
                Assert.Null(session.Menu);
                session.Drag(view, outside, new Point(25, 12));
                Assert.Null(session.Menu);
                session.Click(view, outside);
                Assert.True(session.Menu?.IsOpen);
                session.Pick("Light Gray");
                Assert.Equal(Color.FromRgb(191, 191, 191), session.Window.CanvasSurround.ColorOverride);
                Assert.Equal(0xffbfbfbfu, session.Pixel(view, outside));
                Assert.Equal(innerPixel, session.Pixel(view, inside));

                // Changing themes does not replace an explicit workspace override.
                session.Window.ApplyEditorTheme(EditorThemePalette.Presets[0].Palette);
                Assert.Equal(0xffbfbfbfu, session.Pixel(view, outside));
                using (var copy = doc.CopyExportComposite()) DocumentIo.Export(copy, afterFile);
                Assert.True(File.ReadAllBytes(beforeFile).SequenceEqual(File.ReadAllBytes(afterFile)));
                Assert.Equal(history, doc.HI);
                Assert.False(doc.Dirty);
            }
            using var reopened = new Session(preference);
            Assert.Equal(Color.FromRgb(191, 191, 191), reopened.Window.CanvasSurround.ColorOverride);
            reopened.Click(reopened.View, new Point(12, 12));
            reopened.Pick("Theme Default");
            Assert.Null(reopened.View.SurroundOverride);
            Assert.Null(new CanvasSurroundPreference(preference).Load());
            reopened.Window.ApplyEditorTheme(EditorThemePalette.Presets[1].Palette);
            Assert.Equal(EditorThemePalette.Presets[1].Palette[EditorThemeRole.Canvas],
                Assert.IsType<SolidColorBrush>(reopened.View.CanvasBackground).Color);
        }
        finally
        {
            File.Delete(preference);
            File.Delete(beforeFile);
            File.Delete(afterFile);
        }
    }

    [AvaloniaFact]
    public void Precision_Margin_Shares_Custom_Preference_Without_Tinting_Transparent_Pixels()
    {
        string preference = Temp(".txt");
        try
        {
            using var session = new Session(preference);
            var precision = session.Window.CreatePrecisionTab();
            var project = new HighDepthProject(HighDepthPng.Blank(16, 16), "Artwork");
            precision.SetProject(project, "Test.gmp16");
            session.Render();
            var border = Assert.Single(precision.GetVisualDescendants().OfType<PrecisionCanvasBackdrop>());
            var image = Assert.Single(border.GetVisualDescendants().OfType<Image>());
            Point inside = new(8, 8), outside = new(60, 40);
            uint inner = session.Pixel(image, inside);
            session.Click(image, inside);
            Assert.Null(session.Menu);
            session.Click(border, outside);
            session.Pick("Custom Color…");
            var picker = Assert.Single(session.Window.OwnedWindows.Where(w => w.Title == "Canvas Surround Color"));
            var hex = Assert.Single(picker.GetVisualDescendants().OfType<TextBox>());
            hex.Text = "#285786";
            Assert.Single(picker.GetVisualDescendants().OfType<Button>().Where(button => Equals(button.Content, "OK")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            session.Render();
            Assert.Equal(Color.FromRgb(40, 87, 134), new CanvasSurroundPreference(preference).Load());
            Assert.Equal(0xff285786u, session.Pixel(border, outside));
            Assert.Equal(inner, session.Pixel(image, inside));
            Assert.Same(project, precision.CurrentProject);
            Assert.False(precision.HasUnsavedChanges);
            Assert.Equal(Color.FromRgb(40, 87, 134),
                Assert.IsType<SolidColorBrush>(session.View.SurroundOverride).Color);
        }
        finally { File.Delete(preference); }
    }

    [AvaloniaFact]
    public void Pencil_And_Pan_Keep_Their_Right_Click_Behavior()
    {
        using var session = new Session(null);
        var doc = session.View.Document;
        SetField("tool", PaintTool.Pencil);
        SetField("secondary", SD.Color.Red);
        var at = session.View.ImageRect.Center;
        session.Click(session.View, at);
        Assert.Null(session.Menu);
        var image = session.View.ToImage(at).Value;
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Active.Bmp.GetPixel((int)image.X, (int)image.Y).ToArgb());
        double pan = session.View.PanX;
        SetField("tool", PaintTool.Pan);
        session.Drag(session.View, new Point(12, 12), new Point(32, 12));
        Assert.Null(session.Menu);
        Assert.Equal(pan + 20, session.View.PanX, 3);

        void SetField(string fieldName, object value) =>
            typeof(MainWindow).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(session.Window, value);
    }

    [Fact]
    public void Invalid_Or_Large_Preferences_Fall_Back_To_Theme()
    {
        var path = Temp(".txt");
        try
        {
            File.WriteAllText(path, "#12FF00" + new string(' ', 200));
            Assert.Null(new CanvasSurroundPreference(path).Load());
            File.WriteAllText(path, "#GGGGGG");
            Assert.Null(new CanvasSurroundPreference(path).Load());
        }
        finally { File.Delete(path); }
    }

    private static string Temp(string extension) => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; }
        internal DocumentView View { get; }
        internal int[] Source { get; }
        internal ContextMenu Menu => Window.CanvasSurround.OpenMenu;

        internal Session(string path)
        {
            Window = new MainWindow(path) { Width = 1260, Height = 1000 };
            Window.Show();
            Render();
            View = Window.FindControl<DocumentView>("View");
            Source = Px.Get(View.Document.Active.Bmp);
        }

        internal void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
            Dispatcher.UIThread.RunJobs();
        }

        internal void Click(Control control, Point target) => Drag(control, target, target);

        internal void Drag(Control control, Point from, Point to)
        {
            var a = control.TranslatePoint(from, Window)!.Value;
            var b = control.TranslatePoint(to, Window)!.Value;
            Window.MouseDown(a, MouseButton.Right);
            if (a != b) Window.MouseMove(b, RawInputModifiers.RightMouseButton);
            Window.MouseUp(b, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Pick(string label)
        {
            var menu = Assert.IsType<ContextMenu>(Menu);
            Assert.Single(menu.Items.OfType<MenuItem>().Where(item => Equals(item.Header, label)))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        internal uint Pixel(Control control, Point target)
        {
            Render();
            using var frame = Window.CaptureRenderedFrame();
            using var stream = new MemoryStream();
            frame.Save(stream);
            stream.Position = 0;
            using var pixels = SKBitmap.Decode(stream);
            var point = control.TranslatePoint(target, Window)!.Value;
            return (uint)pixels.GetPixel((int)Math.Round(point.X), (int)Math.Round(point.Y));
        }

        public void Dispose()
        {
            Menu?.Close();
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            if (View.Document is { HI: >= 0 } document) document.MarkSaved();
            if (Window.IsVisible) Window.Close();
        }
    }
}
