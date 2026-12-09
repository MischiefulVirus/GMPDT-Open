// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Diagnostics;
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

public sealed class PrecisionWandPaneTests
{
    private const ushort Full = ushort.MaxValue;
    private static readonly (ushort R, ushort G, ushort B, ushort A) PaintColor = (0xABCD, 0x0211, 0x8899, Full);

    [AvaloniaFact]
    public void NativeWandMatchesOriginalLowCodesOnCoveredLayerAndSupportsDisconnectedMatches()
    {
        var source = HighDepthPng.Blank(30, 20);
        source = Dab(Dab(Dab(source, 3, 0x1234), 4, 0x1235), 12, 0x1234);
        var opaque = new HighDepthPng.PaintStroke(HighDepthPng.Blank(30, 20), (0xDCBA, 0x4321, 0x7878), Full, 1, erase: false);
        opaque.DrawSegment(.5, 7.5, 29.5, 7.5);
        using var ui = new WandUi(new HighDepthProject(source, "Original samples").Add(opaque.Image, "Cover"));
        ui.Named<ComboBox>("Precision layer").SelectedIndex = 0;
        var initial = ui.Project;
        Assert.Equal(initial.Composite().Pixel(3, 7), initial.Composite().Pixel(4, 7));

        ui.Wand(3, tolerance: 0, allMatches: false);
        Assert.Same(initial, ui.Project);
        Assert.False(ui.Pane.HasUnsavedChanges);
        ui.PaintRow();
        Assert.Equal(PaintColor, ui.Pixel(3));
        Assert.Equal(source.Pixel(4, 7), ui.Pixel(4));
        Assert.Equal(source.Pixel(12, 7), ui.Pixel(12));
        Assert.Same(opaque.Image, ui.Project[1].Image);

        ui.Pane.StepHistory(undoing: true);
        Assert.Same(initial, ui.Project);
        ui.Wand(3, tolerance: 1, allMatches: true);
        ui.PaintRow();
        Assert.Equal(PaintColor, ui.Pixel(3));
        Assert.Equal(PaintColor, ui.Pixel(4)); // neighboring 16-bit word is now within tolerance
        Assert.Equal(PaintColor, ui.Pixel(12)); // disconnected match
        Assert.Equal(source.Pixel(5, 7), ui.Pixel(5));
        Assert.Same(opaque.Image, ui.Project[1].Image);
        Assert.Null(ui.Window.FindControl<DocumentView>("View")!.Document);
    }

    [AvaloniaFact]
    public void NativeWandModifierGesturesAndEscapeChangeOnlyTheSelection()
    {
        var source = HighDepthPng.Blank(30, 20);
        source = Dab(Dab(Dab(Dab(source, 3, 0x1234), 4, 0x1234), 8, 0xAB01), 12, 0x1234);
        using var ui = new WandUi(new HighDepthProject(source, "Original samples"));
        var initial = ui.Project;

        ui.Wand(3, tolerance: 0, allMatches: true); // selects 3, 4, 12
        ui.Wand(3, tolerance: 0, allMatches: false, RawInputModifiers.Alt); // subtracts 3, 4
        Assert.Same(initial, ui.Project);
        ui.PaintRow();
        Assert.Equal(source.Pixel(3, 7), ui.Pixel(3));
        Assert.Equal(source.Pixel(4, 7), ui.Pixel(4));
        Assert.Equal(PaintColor, ui.Pixel(12));
        ui.Pane.StepHistory(undoing: true);
        Assert.Same(initial, ui.Project);
        ui.Wand(8, tolerance: 0, allMatches: false, RawInputModifiers.Shift); // adds 8
        ui.Wand(8, tolerance: 0, allMatches: false, RawInputModifiers.Shift | RawInputModifiers.Alt); // keeps 8 only
        Assert.Same(initial, ui.Project);
        Assert.False(ui.Pane.CanUndo); // selection gestures do not create image-history entries

        ui.PaintRow();
        Assert.Equal(source.Pixel(3, 7), ui.Pixel(3));
        Assert.Equal(source.Pixel(4, 7), ui.Pixel(4));
        Assert.Equal(PaintColor, ui.Pixel(8));
        Assert.Equal(source.Pixel(12, 7), ui.Pixel(12));

        var edited = ui.Project;
        ui.Mode("Magic wand");
        ui.Escape();
        Assert.Equal("Click a sample color", ui.SelectionStatus.Text);
        Assert.Same(edited, ui.Project);
        ui.PaintRow();
        Assert.Equal(PaintColor, ui.Pixel(3));
        Assert.Equal(PaintColor, ui.Pixel(4));
        Assert.Equal(PaintColor, ui.Pixel(12));
    }

    private static HighDepthPng Dab(HighDepthPng source, int x, ushort red)
    {
        var stroke = new HighDepthPng.PaintStroke(source, (red, 0x4567, 0x89AB), Full, 1, erase: false);
        stroke.DrawSegment(x + .5, 7.5, x + .5, 7.5);
        return stroke.Image;
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var clock = Stopwatch.StartNew();
        while (!ready() && clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Assert.True(ready(), "The precision wand selection did not complete.");
    }

    private sealed class WandUi : IDisposable
    {
        private readonly Image preview;
        internal MainWindow Window { get; } = new() { Width = 1380, Height = 960 };
        internal HighDepthPngPane Pane { get; }
        internal HighDepthProject Project => Assert.IsType<HighDepthProject>(Pane.CurrentProject);
        internal TextBlock SelectionStatus => Named<TextBlock>("Precision selection status");

        internal WandUi(HighDepthProject project)
        {
            Window.Show();
            Window.OpenPrecisionTab(project, "Magic wand fixture.gmp16");
            var host = Window.FindControl<ContentControl>("PrecisionTabHost")!;
            Assert.True(host.IsVisible);
            Pane = Assert.IsType<HighDepthPngPane>(host.Content);
            preview = Named<Image>("PNG inspection preview");
            Named<NumericUpDown>("Paint diameter").Value = 1;
            Named<TextBox>("16-bit RGB hex color").Text = "ABCD02118899";
        }

        internal T Named<T>(string label) where T : Control =>
            Assert.Single(Pane.GetLogicalDescendants().OfType<T>(), control => AutomationProperties.GetName(control) == label);
        internal void Mode(string value) => Named<ComboBox>("16-bit PNG mode").SelectedItem = value;
        internal (ushort R, ushort G, ushort B, ushort A) Pixel(int x) => Project[0].Image.Pixel(x, 7);

        internal void Wand(int x, int tolerance, bool allMatches, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Mode("Magic wand");
            Named<NumericUpDown>("Precision wand tolerance").Value = tolerance;
            Named<ComboBox>("Precision wand matching").SelectedIndex = allMatches ? 1 : 0;
            Render();
            var point = PointAt(x + .5, 7.5);
            Window.MouseDown(point, MouseButton.Left, modifiers);
            Window.MouseUp(point, MouseButton.Left, modifiers);
            Dispatcher.UIThread.RunJobs();
            PumpUntil(() => !Pane.IsBusy && SelectionStatus.Text == "Selection active");
        }

        internal void PaintRow()
        {
            Mode("Paint");
            Render();
            var from = PointAt(2.5, 7.5);
            var to = PointAt(13.5, 7.5);
            Window.MouseDown(from, MouseButton.Left);
            Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Escape()
        {
            Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        private Point PointAt(double x, double y)
        {
            var local = new Point(x * preview.Bounds.Width / Project.Width, y * preview.Bounds.Height / Project.Height);
            var result = preview.TranslatePoint(local, Window);
            Assert.NotNull(result);
            var hit = Assert.IsAssignableFrom<Visual>(Window.InputHitTest(result.Value));
            Assert.Contains(preview, hit.GetSelfAndVisualAncestors());
            return result.Value;
        }

        private void Render()
        {
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            if (Pane.HasUnsavedChanges) Pane.SetProject(Project, Pane.DisplayName);
            Window.Close();
        }
    }
}
