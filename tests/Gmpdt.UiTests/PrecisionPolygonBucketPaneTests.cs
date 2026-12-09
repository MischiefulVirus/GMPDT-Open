// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading;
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

public sealed class PrecisionPolygonBucketPaneTests
{
    private static readonly (ushort R, ushort G, ushort B, ushort A) Clear = (0, 0, 0, 0);
    private static readonly (ushort R, ushort G, ushort B, ushort A) Fill = (0xABCD, 0x0211, 0x8899, 0x8001);

    [AvaloniaFact]
    public void PolygonThenBucketFillsOnlyTheActualShapeOnTheVisiblePrecisionTab()
    {
        using var ui = new NativeTools(HighDepthPng.Blank(40, 32));
        var source = ui.Project;
        int rasterHistory = ui.RasterHistory;
        ui.SetMode("Select polygon");
        ui.ClickImage(6, 5);
        ui.ClickImage(26, 5);
        ui.ClickImage(6, 26);
        ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        ui.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        PumpUntil(() => ui.Named<TextBlock>("Precision selection status").Text == "Selection active" && !ui.Pane.IsBusy);
        Assert.Same(source, ui.Project);
        Assert.False(ui.Pane.HasUnsavedChanges);

        // Canceling another draft must preserve the already committed triangle.
        ui.ClickImage(36, 27);
        ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        ui.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal("Selection active", ui.Named<TextBlock>("Precision selection status").Text);
        Assert.Same(source, ui.Project);

        ui.SelectFill();
        ui.ClickImage(8.5, 8.5);
        PumpUntil(() => !ui.Pane.IsBusy && !ReferenceEquals(source, ui.Project));
        Assert.Equal(Fill, ui.Pixel(8, 8));
        Assert.Equal(Clear, ui.Pixel(21, 20)); // Inside the triangle's bounds, but outside the triangle.
        Assert.Equal(Clear, ui.Pixel(32, 8)); // Outside the entire polygon.
        Assert.Equal(Clear, source[0].Image.Pixel(8, 8));
        Assert.Null(ui.Window.FindControl<DocumentView>("View")!.Document);
        Assert.Equal(rasterHistory, ui.RasterHistory);
        Assert.False(ui.RasterDirty);

        ui.Pane.StepHistory(undoing: true);
        Assert.Same(source, ui.Project);
        Assert.Equal(Clear, ui.Pixel(8, 8));
        Assert.False(ui.Pane.HasUnsavedChanges);
    }

    [AvaloniaFact]
    public void ActualBucketToleranceDistinguishesNeighboringSixteenBitCodesAndPreservesRegionBounds()
    {
        static HighDepthPng Dab(HighDepthPng source, int x, ushort red)
        {
            var stroke = new HighDepthPng.PaintStroke(source, (red, 0x4567, 0x89AB), 65535, 1, false);
            stroke.DrawSegment(x + .5, 7.5, x + .5, 7.5);
            return stroke.Image;
        }
        var canvas = HighDepthPng.Blank(30, 20);
        canvas = Dab(Dab(Dab(canvas, 3, 0x1234), 4, 0x1235), 12, 0x1234);
        using var ui = new NativeTools(canvas);
        var initial = ui.Project;

        ui.SelectFill();
        ui.Named<NumericUpDown>("Precision bucket tolerance").Value = 0;
        ui.ClickImage(3.5, 7.5);
        PumpUntil(() => !ui.Pane.IsBusy && !ReferenceEquals(initial, ui.Project));
        var zeroTolerance = ui.Project;
        Assert.Equal(Fill, ui.Pixel(3, 7));
        Assert.Equal((ushort)0x1235, ui.Pixel(4, 7).R);
        Assert.Equal((ushort)0x1234, ui.Pixel(12, 7).R); // Matching, but disconnected.

        ui.Pane.StepHistory(undoing: true);
        Assert.Same(initial, ui.Project);
        ui.Named<NumericUpDown>("Precision bucket tolerance").Value = 1;
        ui.ClickImage(3.5, 7.5);
        PumpUntil(() => !ui.Pane.IsBusy && !ReferenceEquals(initial, ui.Project));
        Assert.Equal(Fill, ui.Pixel(3, 7));
        Assert.Equal(Fill, ui.Pixel(4, 7));
        Assert.Equal(Clear, ui.Pixel(5, 7));
        Assert.Equal((ushort)0x1234, ui.Pixel(12, 7).R);
        Assert.Equal((ushort)0x1235, zeroTolerance[0].Image.Pixel(4, 7).R);
        Assert.False(ui.Pane.CanRedo);
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Assert.True(ready(), "The precision operation did not complete.");
    }

    private sealed class NativeTools : IDisposable
    {
        private readonly Document raster;
        private readonly Image preview;
        internal MainWindow Window { get; } = new() { Width = 1380, Height = 960 };
        internal HighDepthPngPane Pane { get; }
        internal HighDepthProject Project => Assert.IsType<HighDepthProject>(Pane.CurrentProject);
        internal int RasterHistory => raster.HI;
        internal bool RasterDirty => raster.Dirty;

        internal NativeTools(HighDepthPng image)
        {
            Window.Show();
            raster = Window.FindControl<DocumentView>("View")!.Document;
            Window.OpenPrecisionTab(new HighDepthProject(image, "Active layer"), "Tool fixture.gmp16");
            var host = Window.FindControl<ContentControl>("PrecisionTabHost")!;
            Assert.True(host.IsVisible);
            Pane = Assert.IsType<HighDepthPngPane>(host.Content);
            preview = Named<Image>("PNG inspection preview");
        }

        internal T Named<T>(string label) where T : Control =>
            Assert.Single(Pane.GetLogicalDescendants().OfType<T>(), control => AutomationProperties.GetName(control) == label);

        internal void SetMode(string label) => Named<ComboBox>("16-bit PNG mode").SelectedItem = label;

        internal void SelectFill()
        {
            SetMode("Bucket fill");
            Named<TextBox>("16-bit RGB hex color").Text = "ABCD02118899";
            Named<NumericUpDown>("Precision bucket alpha").Value = 0x8001;
        }

        internal (ushort R, ushort G, ushort B, ushort A) Pixel(int x, int y) => Project[0].Image.Pixel(x, y);

        internal void ClickImage(double x, double y)
        {
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
            var local = new Point(x * preview.Bounds.Width / Project.Width, y * preview.Bounds.Height / Project.Height);
            var point = preview.TranslatePoint(local, Window);
            Assert.NotNull(point);
            var hit = Assert.IsAssignableFrom<Visual>(Window.InputHitTest(point.Value));
            Assert.Contains(preview, hit.GetSelfAndVisualAncestors());
            Window.MouseDown(point.Value, MouseButton.Left);
            Window.MouseUp(point.Value, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            if (Pane.HasUnsavedChanges) Pane.SetProject(Project, Pane.DisplayName);
            Window.Close();
        }
    }
}
