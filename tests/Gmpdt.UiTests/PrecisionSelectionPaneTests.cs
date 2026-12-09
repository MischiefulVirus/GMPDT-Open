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

public sealed class PrecisionSelectionPaneTests
{
    private static readonly (ushort R, ushort G, ushort B, ushort A) Clear = (0, 0, 0, 0);
    private static readonly (ushort R, ushort G, ushort B, ushort A) Color = (0x1235, 0xABCD, 0x6789, 65535);

    [AvaloniaFact]
    public void MarqueeClipsActualPaintAndEraseAndClearingRestoresAnUnrestrictedStroke()
    {
        var baseImage = HighDepthPng.Blank(40, 32);
        var fixture = new HighDepthPng.PaintStroke(baseImage, (0x2345, 0x0123, 0xCDAB), 65535, 1, erase: false);
        fixture.DrawSegment(3.5, 11.5, 25.5, 11.5);
        using var ui = new PrecisionUi(fixture.Image);
        var initial = ui.Project;

        ui.Mode("Select rectangle");
        ui.Drag(8, 8, 18, 20);
        Assert.Same(initial, ui.Project);
        Assert.False(ui.Pane.HasUnsavedChanges);
        Assert.Equal("Selection active", ui.Named<TextBlock>("Precision selection status").Text);

        ui.Mode("Paint");
        ui.Drag(3.5, 16.5, 25.5, 16.5);
        Assert.Equal(Clear, ui.Pixel(5, 16));
        Assert.Equal(Color, ui.Pixel(9, 16));
        Assert.Equal(Clear, ui.Pixel(22, 16));
        Assert.Equal(Clear, initial[0].Image.Pixel(9, 16));

        ui.Mode("Erase");
        ui.Drag(3.5, 11.5, 25.5, 11.5);
        Assert.Equal(initial[0].Image.Pixel(5, 11), ui.Pixel(5, 11));
        Assert.Equal((ushort)0, ui.Pixel(9, 11).A);
        Assert.Equal(initial[0].Image.Pixel(22, 11), ui.Pixel(22, 11));

        var beforeClear = ui.Project;
        ui.Click(ui.Named<Button>("Precision clear selection"));
        Assert.Same(beforeClear, ui.Project);
        ui.Mode("Paint");
        ui.Drag(3.5, 23.5, 25.5, 23.5);
        Assert.Equal(Color, ui.Pixel(5, 23));
        Assert.Equal(Color, ui.Pixel(22, 23));
    }

    [AvaloniaFact]
    public void ModifierDragsEditRealSelectionAndInvertKeepsTheOldRevisionUntouched()
    {
        using var ui = new PrecisionUi(HighDepthPng.Blank(40, 32));
        var initial = ui.Project;
        ui.Mode("Select rectangle");
        ui.Drag(12, 16, 4, 7); // Reversed drag.
        ui.Drag(17, 7, 25, 16, RawInputModifiers.Shift);
        ui.Drag(7, 7, 10, 16, RawInputModifiers.Alt);
        Assert.Same(initial, ui.Project);

        ui.Mode("Paint");
        ui.Drag(2.5, 10.5, 28.5, 10.5);
        Assert.Equal(Color, ui.Pixel(5, 10));
        Assert.Equal(Clear, ui.Pixel(8, 10)); // Subtracted gap.
        Assert.Equal(Clear, ui.Pixel(14, 10)); // Between the rectangles.
        Assert.Equal(Color, ui.Pixel(20, 10)); // Shift-added rectangle.

        var previous = ui.Project;
        ui.Click(ui.Named<Button>("Precision invert selection"));
        Assert.Same(previous, ui.Project);
        ui.Drag(2.5, 13.5, 28.5, 13.5);
        Assert.Equal(Clear, ui.Pixel(5, 13));
        Assert.Equal(Color, ui.Pixel(8, 13));
        Assert.Equal(Color, ui.Pixel(14, 13));
        Assert.Equal(Clear, ui.Pixel(20, 13));
        Assert.Equal(Clear, previous[0].Image.Pixel(8, 13));
    }

    private sealed class PrecisionUi : IDisposable
    {
        private readonly MainWindow main = new() { Width = 1380, Height = 960 };
        private readonly Image preview;
        internal HighDepthPngPane Pane { get; }
        internal HighDepthProject Project => Assert.IsType<HighDepthProject>(Pane.CurrentProject);

        internal PrecisionUi(HighDepthPng image)
        {
            main.Show();
            main.OpenPrecisionTab(new HighDepthProject(image, "Base"), "Selection fixture.gmp16");
            var host = main.FindControl<ContentControl>("PrecisionTabHost")!;
            Assert.True(host.IsVisible);
            Pane = Assert.IsType<HighDepthPngPane>(host.Content);
            preview = Named<Image>("PNG inspection preview");
            Named<NumericUpDown>("Paint diameter").Value = 1;
            Named<TextBox>("16-bit RGB hex color").Text = "1235ABCD6789";
            Render();
        }

        internal T Named<T>(string label) where T : Control =>
            Assert.Single(Pane.GetLogicalDescendants().OfType<T>(), item => AutomationProperties.GetName(item) == label);

        internal void Mode(string mode) => Named<ComboBox>("16-bit PNG mode").SelectedItem = mode;

        internal (ushort R, ushort G, ushort B, ushort A) Pixel(int x, int y) => Project[0].Image.Pixel(x, y);

        internal void Drag(double x1, double y1, double x2, double y2, RawInputModifiers flags = RawInputModifiers.None)
        {
            Render();
            Point start = Translate(preview, x1 * preview.Bounds.Width / Project.Width, y1 * preview.Bounds.Height / Project.Height);
            Point end = Translate(preview, x2 * preview.Bounds.Width / Project.Width, y2 * preview.Bounds.Height / Project.Height);
            main.MouseDown(start, MouseButton.Left, flags);
            main.MouseMove(end, flags | RawInputModifiers.LeftMouseButton);
            main.MouseUp(end, MouseButton.Left, flags);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Click(Button button)
        {
            Render();
            Assert.True(button.IsEffectivelyVisible);
            Assert.True(button.IsEnabled);
            var point = Translate(button, button.Bounds.Width / 2, button.Bounds.Height / 2);
            main.MouseDown(point, MouseButton.Left);
            main.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        private Point Translate(Control control, double x, double y)
        {
            var point = control.TranslatePoint(new Point(x, y), main);
            Assert.NotNull(point);
            var hit = Assert.IsAssignableFrom<Visual>(main.InputHitTest(point.Value));
            Assert.Contains(control, hit.GetSelfAndVisualAncestors());
            return point.Value;
        }

        private void Render()
        {
            Dispatcher.UIThread.RunJobs();
            using (main.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose() => main.Close();
    }
}
