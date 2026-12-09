// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionViewportTests
{
    [AvaloniaFact]
    public void RealZoomAndScrollKeepPointerAndMarqueeAlignedToExactSourceSamples()
    {
        using var ui = new NativePrecision();
        var image = HighDepthPng.Blank(320, 256);
        var fixture = new HighDepthPng.PaintStroke(image, (0x1235, 0xABCD, 0x6789), 65535, 1, false);
        fixture.DrawSegment(90.5, 75.5, 90.5, 75.5);
        var original = new HighDepthProject(fixture.Image, "Artwork");
        var pane = ui.Open("Zoom test.gmp16", original);
        var zoom = ui.Named<NumericUpDown>("Precision zoom percentage");
        var viewer = ui.Named<ScrollViewer>("Precision canvas viewport");
        var preview = ui.Named<Image>("PNG inspection preview");
        decimal? startingZoom = zoom.Value;
        double fittedWidth = preview.Bounds.Width;
        Assert.InRange(startingZoom.GetValueOrDefault(), .1m, 100);

        var center = viewer.TranslatePoint(new Point(viewer.Bounds.Width / 2, viewer.Bounds.Height / 2), ui.Window)!.Value;
        ui.Window.MouseWheel(center, new Vector(0, 1), RawInputModifiers.Control);
        ui.Render();
        Assert.True(zoom.Value > startingZoom);
        Assert.Same(original, pane.CurrentProject);
        Assert.False(pane.HasUnsavedChanges);

        zoom.Value = 400;
        ui.Render();
        Assert.Equal(1280d, preview.Bounds.Width, precision: 3);
        Assert.Equal(1024d, preview.Bounds.Height, precision: 3);
        viewer.Offset = new Vector(250, 195);
        ui.Render();
        Assert.Equal(250d, viewer.Offset.X, precision: 3);
        Assert.Equal(195d, viewer.Offset.Y, precision: 3);

        ui.Press(preview, 90.5 * 4, 75.5 * 4);
        Assert.Equal("(90, 75)    R 4661    G 43981    B 26505    A 65535", pane.InspectedValues);
        Assert.Same(original, pane.CurrentProject);

        ui.Named<ComboBox>("16-bit PNG mode").SelectedItem = "Select rectangle";
        ui.Drag(preview, (85, 70), (101, 90), scale: 4);
        Assert.Same(original, pane.CurrentProject);
        ui.Named<ComboBox>("16-bit PNG mode").SelectedItem = "Paint";
        ui.Named<NumericUpDown>("Paint diameter").Value = 1;
        ui.Named<TextBox>("16-bit RGB hex color").Text = "1236ABCD6789";
        ui.Press(preview, 79.5 * 4, 65.5 * 4); // Outside the rectangle.
        Assert.Same(original, pane.CurrentProject);
        ui.Press(preview, 91.5 * 4, 76.5 * 4);
        var edited = Assert.IsType<HighDepthProject>(pane.CurrentProject);
        Assert.Equal(((ushort)0x1236, (ushort)0xABCD, (ushort)0x6789, ushort.MaxValue), edited[0].Image.Pixel(91, 76));
        Assert.Equal(((ushort)0x1235, (ushort)0xABCD, (ushort)0x6789, ushort.MaxValue), edited[0].Image.Pixel(90, 75));
        Assert.Equal((ushort)0, original[0].Image.Pixel(91, 76).A);

        var fit = ui.Named<Button>("Fit precision canvas");
        ui.Press(fit, fit.Bounds.Width / 2, fit.Bounds.Height / 2);
        ui.Render();
        Assert.True(preview.Bounds.Width <= fittedWidth);
        Assert.Equal(default, viewer.Offset);
        Assert.Same(edited, pane.CurrentProject);
        Assert.Equal((ushort)0x1236, edited[0].Image.Pixel(91, 76).R);

        // Do not leave a save confirmation open during test cleanup.
        pane.SetProject(edited, pane.DisplayName);
    }

    [AvaloniaFact]
    public void NativeTabsRetainIndependentZoomAndScrollWithoutCreatingEdits()
    {
        using var ui = new NativePrecision();
        var firstSource = new HighDepthProject(HighDepthPng.Blank(320, 256), "First layer");
        var first = ui.Open("First.gmp16", firstSource);

        ui.Named<NumericUpDown>("Precision zoom percentage").Value = 400;
        ui.Render();
        var firstViewer = ui.Named<ScrollViewer>("Precision canvas viewport");
        firstViewer.Offset = new Vector(220, 180);
        ui.Render();
        Assert.Equal(new Vector(220, 180), firstViewer.Offset);

        var secondSource = new HighDepthProject(HighDepthPng.Blank(320, 256), "Second layer");
        var second = ui.Open("Second.gmp16", secondSource);
        var secondZoom = ui.Named<NumericUpDown>("Precision zoom percentage");
        Assert.InRange(secondZoom.Value.GetValueOrDefault(), .1m, 100);
        secondZoom.Value = 350;
        ui.Render();
        var secondViewer = ui.Named<ScrollViewer>("Precision canvas viewport");
        secondViewer.Offset = new Vector(110, 140);
        ui.Render();
        Assert.Equal(new Vector(110, 140), secondViewer.Offset);

        ui.Activate("16-bit · First.gmp16");
        Assert.Same(first, ui.ActivePane);
        Assert.Equal(400m, ui.Named<NumericUpDown>("Precision zoom percentage").Value);
        Assert.Equal(new Vector(220, 180), ui.Named<ScrollViewer>("Precision canvas viewport").Offset);
        ui.Activate("16-bit · Second.gmp16");
        Assert.Same(second, ui.ActivePane);
        Assert.Equal(350m, ui.Named<NumericUpDown>("Precision zoom percentage").Value);
        Assert.Equal(new Vector(110, 140), ui.Named<ScrollViewer>("Precision canvas viewport").Offset);
        Assert.Same(firstSource, first.CurrentProject);
        Assert.Same(secondSource, second.CurrentProject);
        Assert.False(first.HasUnsavedChanges);
        Assert.False(second.HasUnsavedChanges);
        Assert.False(first.CanUndo);
        Assert.False(second.CanUndo);
    }

    private sealed class NativePrecision : IDisposable
    {
        internal MainWindow Window { get; } = new() { Width = 1380, Height = 960 };
        internal HighDepthPngPane ActivePane =>
            Assert.IsType<HighDepthPngPane>(Window.FindControl<ContentControl>("PrecisionTabHost")!.Content);

        internal NativePrecision() => Window.Show();

        internal HighDepthPngPane Open(string name, HighDepthProject source)
        {
            Window.OpenPrecisionTab(source, name);
            Render();
            return ActivePane;
        }

        internal T Named<T>(string label) where T : Control =>
            Assert.Single(ActivePane.GetLogicalDescendants().OfType<T>(), item => AutomationProperties.GetName(item) == label);

        internal void Activate(string tabName)
        {
            Render();
            var strip = Window.FindControl<StackPanel>("DocumentTabs")!;
            var button = Assert.Single(strip.GetVisualDescendants().OfType<Button>(), item =>
                item.IsEffectivelyVisible && AutomationProperties.GetName(item) == tabName);
            Press(button, button.Bounds.Width / 2, button.Bounds.Height / 2);
            Render();
        }

        internal void Press(Control control, double x, double y)
        {
            Render();
            var point = Hit(control, x, y);
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Drag(Image image, (double X, double Y) from, (double X, double Y) to, double scale)
        {
            Render();
            var start = Hit(image, from.X * scale, from.Y * scale);
            var end = Hit(image, to.X * scale, to.Y * scale);
            Window.MouseDown(start, MouseButton.Left);
            Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            Window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        private Point Hit(Control control, double x, double y)
        {
            Point? point = control.TranslatePoint(new Point(x, y), Window);
            Assert.NotNull(point);
            var hit = Assert.IsAssignableFrom<Visual>(Window.InputHitTest(point.Value));
            Assert.Contains(control, hit.GetSelfAndVisualAncestors());
            return point.Value;
        }

        internal void Render()
        {
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            if (Window.FindControl<ContentControl>("PrecisionTabHost")!.Content is HighDepthPngPane pane &&
                pane is { HasUnsavedChanges: true, CurrentProject: { } project }) pane.SetProject(project, pane.DisplayName);
            Window.Close();
        }
    }
}
