// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class DrawingRulerTests
{
    [Fact]
    public void GuidesProjectOnTheWindowsStrokeOriginsAndForwardRadialRay()
    {
        var defaults = DrawingRulerSettings.Default;
        Assert.Equal(new SD.PointF(50.5f, 40.5f), defaults.Center(101, 81));
        var settings = defaults with { Anchor = new SD.PointF(5, 5), Aspect = .5f };
        var start = new SD.PointF(15, 5);
        var forward = new SD.PointF(5, 20);
        AssertProjection(settings, RulerKind.Off, forward, forward);
        AssertProjection(settings, RulerKind.Straight, forward, new SD.PointF(5, 5));
        AssertProjection(settings, RulerKind.Circular, forward, new SD.PointF(5, 15));
        AssertProjection(settings, RulerKind.Elliptical, forward, new SD.PointF(5, 10));
        AssertProjection(settings, RulerKind.Radial, new SD.PointF(1, 10), new SD.PointF(5, 5));
        AssertProjection(settings, RulerKind.Radial, new SD.PointF(20, 15), new SD.PointF(20, 5));

        void AssertProjection(DrawingRulerSettings options, RulerKind mode, SD.PointF raw, SD.PointF expected)
        {
            var stroke = new DrawingRulerStroke(options with { Kind = mode }, 100, 80, start);
            Assert.Equal(1, stroke.Passes);
            EqualPoint(expected, stroke.Point(raw, 0));
        }
    }

    [Fact]
    public void ReplicationUsesTheOriginalMirrorKaleidoscopeAndArrayTransforms()
    {
        var settings = DrawingRulerSettings.Default with { Anchor = new SD.PointF(5, 5), Copies = 4 };
        var point = new SD.PointF(8, 7);

        var mirror = new DrawingRulerStroke(settings with { Kind = RulerKind.Mirror }, 100, 80, point);
        Assert.Equal(2, mirror.Passes);
        EqualPoint(point, mirror.Point(point, 0));
        EqualPoint(new SD.PointF(8, 3), mirror.Point(point, 1));

        var kaleidoscope = new DrawingRulerStroke(settings with { Kind = RulerKind.Kaleidoscope }, 100, 80, point);
        Assert.Equal(4, kaleidoscope.Passes);
        EqualPoint(point, kaleidoscope.Point(point, 0));
        EqualPoint(new SD.PointF(7, 8), kaleidoscope.Point(point, 1));
        EqualPoint(new SD.PointF(2, 3), kaleidoscope.Point(point, 2));
        EqualPoint(new SD.PointF(3, 2), kaleidoscope.Point(point, 3));

        var array = new DrawingRulerStroke(settings with { Kind = RulerKind.Array, Angle = 90 }, 100, 80, point);
        Assert.Equal(4, array.Passes);
        EqualPoint(point, array.Point(point, 0));
        EqualPoint(new SD.PointF(8, 107), array.Point(point, 2));

        var perspective = new DrawingRulerStroke(settings with { Kind = RulerKind.PerspectiveArray, Spacing = 180 }, 100, 80, point);
        Assert.Equal(4, perspective.Passes);
        EqualPoint(point, perspective.Point(point, 0));
        EqualPoint(new SD.PointF(6.5f, 6), perspective.Point(point, 1));
        EqualPoint(new SD.PointF(6, 5 + 2f / 3), perspective.Point(point, 2));
    }

    [AvaloniaFact]
    public async Task DialogPreservesSettingsOnCancelAndCommitDoesNotEditTheDocument()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var canvas = window.FindControl<DocumentView>("View")!;
            var document = canvas.Document;
            int history = document.HI;
            var original = window.CurrentDrawingRuler;

            var first = window.ConfigureDrawingRuler();
            var cancelDialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("Drawing ruler", cancelDialog.Title);
            var mode = Field<ComboBox>(cancelDialog, "Mode");
            Assert.Equal(new[] { "Off", "Straight", "Circular", "Elliptical", "Radial", "Mirror",
                "Kaleidoscope", "Array", "Perspective array", "Tile", "Half-drop" }, mode.Items.Cast<string>());
            Assert.Equal(0, mode.SelectedIndex);
            AssertNumber(cancelDialog, "Angle", 0, 0, 360);
            AssertNumber(cancelDialog, "Copies", 6, 2, 12);
            AssertNumber(cancelDialog, "Spacing", 50, 1, 2000);
            AssertNumber(cancelDialog, "Ellipse ratio", .65m, .10m, 5);
            mode.SelectedIndex = (int)RulerKind.Circular;
            ClickButton(cancelDialog, "Cancel");
            await first;
            Assert.Equal(original, window.CurrentDrawingRuler);

            var second = window.ConfigureDrawingRuler();
            var acceptDialog = Assert.Single(window.OwnedWindows);
            Field<ComboBox>(acceptDialog, "Mode").SelectedIndex = (int)RulerKind.Elliptical;
            Field<NumericUpDown>(acceptDialog, "Angle").Value = 127;
            Field<NumericUpDown>(acceptDialog, "Copies").Value = 9;
            Field<NumericUpDown>(acceptDialog, "Spacing").Value = 61;
            Field<NumericUpDown>(acceptDialog, "Ellipse ratio").Value = 1.24m;
            ClickButton(acceptDialog, "OK");
            await second;
            Assert.Equal(new DrawingRulerSettings(RulerKind.Elliptical, 127, 9, 61, 1.24f, null), window.CurrentDrawingRuler);

            var tools = window.FindControl<ListBox>("ToolBox")!;
            tools.SelectedItem = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Ruler Anchor");
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            var at = canvas.TranslatePoint(new Point(canvas.PanX + 40 * canvas.Zoom, canvas.PanY + 50 * canvas.Zoom), window)!.Value;
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Paintbrush", AutomationProperties.GetName(Assert.IsType<ListBoxItem>(tools.SelectedItem)));
            EqualPoint(new SD.PointF(40, 50), Assert.IsType<SD.PointF>(window.CurrentDrawingRuler.Anchor));

            var clear = window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(item => (item.Header as string)?.Replace("_", "") == "Clear Ruler");
            clear.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(RulerKind.Off, window.CurrentDrawingRuler.Kind);
            Assert.NotNull(window.CurrentDrawingRuler.Anchor);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MirrorRulerRoutesPaintbrushToBothPassesInOneUndo()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var canvas = window.FindControl<DocumentView>("View")!;
            var document = canvas.Document;
            int history = document.HI;
            var configure = window.ConfigureDrawingRuler();
            var dialog = Assert.Single(window.OwnedWindows);
            Field<ComboBox>(dialog, "Mode").SelectedIndex = (int)RulerKind.Mirror;
            ClickButton(dialog, "OK");
            await configure;
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }

            var at = canvas.TranslatePoint(new Point(canvas.PanX + 145.5 * canvas.Zoom,
                canvas.PanY + 130.5 * canvas.Zoom), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history + 1, document.HI);
            Assert.InRange(document.Active.Bmp.GetPixel(145, 130).R, 0, 32);
            Assert.InRange(document.Active.Bmp.GetPixel(145, document.H - 131).R, 0, 32);

            document.Undo();
            Assert.Equal(history, document.HI);
            Assert.Equal(255, document.Active.Bmp.GetPixel(145, 130).R);
            Assert.Equal(255, document.Active.Bmp.GetPixel(145, document.H - 131).R);
            Assert.False(document.Dirty);
        }
        finally { window.Close(); }
    }

    private static T Field<T>(Window dialog, string name) where T : Control =>
        dialog.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);

    private static void AssertNumber(Window dialog, string name, decimal expected, decimal min, decimal max)
    {
        var field = Field<NumericUpDown>(dialog, name);
        Assert.Equal(expected, field.Value);
        Assert.Equal(min, field.Minimum);
        Assert.Equal(max, field.Maximum);
    }

    private static void ClickButton(Window dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == label)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void EqualPoint(SD.PointF expected, SD.PointF actual)
    {
        Assert.Equal(expected.X, actual.X, 3);
        Assert.Equal(expected.Y, actual.Y, 3);
    }
}
