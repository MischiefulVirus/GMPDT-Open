// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CanvasDrawingGuidesTests
{
    [Fact]
    public void OrthogonalSnapUsesScreenDistanceAndKeepsGuideForTheStroke()
    {
        var guides = new CanvasDrawingGuides();
        Assert.True(guides.Add(CanvasGuideKind.Horizontal, new SD.PointF(0, 20)));
        Assert.True(guides.Add(CanvasGuideKind.Vertical, new SD.PointF(30, 0)));
        Assert.False(guides.Add(CanvasGuideKind.Horizontal, new SD.PointF(9, 20)));
        var start = new SD.PointF(8, 23);
        Assert.Null(guides.Begin(start, 4));
        var stroke = guides.Begin(start, 2);
        Assert.NotNull(stroke);
        Assert.Equal(new SD.PointF(8, 20), stroke.Map(start));
        Assert.Equal(new SD.PointF(29, 20), stroke.Map(new SD.PointF(29, 54)));

        guides.Snap = false;
        Assert.Null(guides.Begin(start, 2));
        guides.Snap = true;
        guides.Visible = false;
        Assert.Null(guides.Begin(start, 2));
    }

    [Fact]
    public void VanishingPointSnapChoosesAStrokeDirectionOnce()
    {
        var guides = new CanvasDrawingGuides();
        var start = new SD.PointF(0, 0);
        Assert.True(guides.Add(CanvasGuideKind.VanishingPoint, new SD.PointF(0, 100)));
        Assert.True(guides.Add(CanvasGuideKind.VanishingPoint, new SD.PointF(-100, 0)));
        Assert.True(guides.Add(CanvasGuideKind.VanishingPoint, new SD.PointF(-100, -100)));
        Assert.False(guides.Add(CanvasGuideKind.VanishingPoint, new SD.PointF(200, 200)));
        var stroke = guides.Begin(start, 1);
        Assert.NotNull(stroke);
        Assert.Equal(start, stroke.Map(new SD.PointF(1, 1)));
        Assert.Equal(new SD.PointF(7, 0), stroke.Map(new SD.PointF(7, 1)));
        Assert.Equal(new SD.PointF(19, 0), stroke.Map(new SD.PointF(19, 40)));
    }

    [AvaloniaFact]
    public void GuidePlacementDoesNotPaintButFollowingBrushStrokeSnapsAndUndoes()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var canvas = window.FindControl<DocumentView>("View")!;
            var document = canvas.Document;
            int history = document.HI;
            using (window.CaptureRenderedFrame()) { }
            ClickMenu(window, "Place Horizontal Guide");
            var guidePoint = At(window, canvas, 80, 120.5);
            window.MouseDown(guidePoint, MouseButton.Left);
            window.MouseUp(guidePoint, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            var guide = Assert.Single(window.ActiveDrawingGuides!.Items);
            Assert.Equal(CanvasGuideKind.Horizontal, guide.Kind);
            Assert.Equal(120.5f, guide.Position.Y, 1);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.Equal(255, document.Active.Bmp.GetPixel(80, 120).R);

            var start = At(window, canvas, 90.5, 123.5);
            var end = At(window, canvas, 180.5, 157.5);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history + 1, document.HI);
            Assert.InRange(document.Active.Bmp.GetPixel(170, 120).R, 0, 32);
            Assert.Equal(255, document.Active.Bmp.GetPixel(170, 154).R);
            document.Undo();
            Assert.Equal(255, document.Active.Bmp.GetPixel(170, 120).R);
            Assert.Single(window.ActiveDrawingGuides!.Items);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RulerUnitsEnableTheOverlayWithoutChangingTheDocument()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            int history = document.HI;
            var configure = window.ConfigureCanvasRuler();
            var dialog = Assert.Single(window.OwnedWindows);
            Field<ComboBox>(dialog, "Ruler units").SelectedIndex = (int)CanvasRulerUnit.Centimeters;
            Field<NumericUpDown>(dialog, "Pixels per inch").Value = 300;
            dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == "OK")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await configure;
            Assert.True(window.ActiveDrawingGuides!.ShowScale);
            Assert.Equal(CanvasRulerUnit.Centimeters, window.ActiveDrawingGuides.Unit);
            Assert.Equal(300, window.ActiveDrawingGuides.Dpi);
            using WriteableBitmap? screenshot = window.CaptureRenderedFrame();
            Assert.NotNull(screenshot);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void GuidePresetScalesPositionsAndDoesNotOverwriteDuplicateOrCorruptData()
    {
        var path = Path.Combine(Path.GetTempPath(), "gmpdt-guides-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var original = new CanvasDrawingGuides { Snap = false, ShowScale = true, Dpi = 300, Unit = CanvasRulerUnit.Inches };
            original.Add(CanvasGuideKind.Horizontal, new SD.PointF(80, 50));
            original.Add(CanvasGuideKind.Vertical, new SD.PointF(20, 200));
            original.Add(CanvasGuideKind.VanishingPoint, new SD.PointF(-100, 270));
            var store = new DrawingGuideProfileStore(path);
            var preset = DrawingGuideProfile.Capture("Scene A", original, 100, 200);
            store.Add(preset);
            Assert.Throws<InvalidOperationException>(() => store.Add(preset with { Name = "scene a" }));
            var reopened = Assert.Single(new DrawingGuideProfileStore(path).List());
            var other = new CanvasDrawingGuides();
            reopened.ApplyTo(other, 200, 400);
            Assert.False(other.Snap);
            Assert.True(other.ShowScale);
            Assert.Equal(CanvasRulerUnit.Inches, other.Unit);
            Assert.Equal(300, other.Dpi);
            Assert.Equal(new SD.PointF(0, 100), other.Items[0].Position);
            Assert.Equal(new SD.PointF(40, 0), other.Items[1].Position);
            Assert.Equal(new SD.PointF(-200, 540), other.Items[2].Position);
            Assert.True(store.Remove("scene a"));
            Assert.Empty(store.List());
            File.WriteAllText(path, "{not-json}");
            Assert.Throws<System.Text.Json.JsonException>(() => store.Add(preset));
            Assert.Equal("{not-json}", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task GuidePresetDialogSavesAndReappliesWithoutChangingArtworkOrHistory()
    {
        var path = Path.Combine(Path.GetTempPath(), "gmpdt-guides-ui-" + Guid.NewGuid().ToString("N") + ".json");
        var window = new MainWindow { GuideProfileStore = new DrawingGuideProfileStore(path) };
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            var state = window.ActiveDrawingGuides!;
            int history = document.HI;
            state.Add(CanvasGuideKind.Horizontal, new SD.PointF(0, 64));
            var show = window.ShowDrawingGuideProfiles();
            var dialog = Assert.Single(window.OwnedWindows);
            Field<TextBox>(dialog, "Guide preset name").Text = "Thumbnail";
            ClickButton(dialog, "Save Current Guides");
            Assert.Equal("Thumbnail", Field<ListBox>(dialog, "Saved guide presets").SelectedItem);
            ClickButton(dialog, "Close");
            await show;
            state.Items.Clear();
            show = window.ShowDrawingGuideProfiles();
            dialog = Assert.Single(window.OwnedWindows);
            Field<ListBox>(dialog, "Saved guide presets").SelectedItem = "Thumbnail";
            ClickButton(dialog, "Apply");
            await show;
            Assert.Equal(64, Assert.Single(state.Items).Position.Y);
            Assert.False(document.Dirty);
            Assert.Equal(history, document.HI);
        }
        finally { window.Close(); File.Delete(path); }
    }

    private static void ClickButton(Window dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == label)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static T Field<T>(Window dialog, string name) where T : Control =>
        dialog.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);

    private static Point At(Window window, DocumentView canvas, double x, double y) =>
        canvas.TranslatePoint(new Point(canvas.PanX + x * canvas.Zoom, canvas.PanY + y * canvas.Zoom), window)!.Value;

    private static void ClickMenu(Window window, string title)
    {
        var menu = window.FindControl<MenuItem>("DrawingGuidesMenu")!;
        menu.Items.OfType<MenuItem>().Single(item => (item.Header as string)?.Replace("_", "") == title)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}
