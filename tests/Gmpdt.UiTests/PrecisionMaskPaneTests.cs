// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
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

public sealed class PrecisionMaskPaneTests
{
    private const ushort VisibleCoverage = 0x1235;
    private static readonly (ushort R, ushort G, ushort B, ushort A) Ink = (0x1235, 0xABCD, 0x6789, 65535);

    [AvaloniaFact]
    public void NativeTabCanPaintExactMaskValuesWithoutChangingLayerRgbaAndUndoAsOneStroke()
    {
        var main = new MainWindow();
        var source = OpaqueFixture();
        HighDepthPngPane? pane = null;
        try
        {
            main.Show();
            main.OpenPrecisionTab(new HighDepthProject(source, "Bottom"), "Mask.gmp16");
            pane = Assert.IsType<HighDepthPngPane>(main.FindControl<ContentControl>("PrecisionTabHost")!.Content);
            Realize(main);

            Click(main, Button(pane, "Add Mask"));
            var added = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.True(added[0].HasEnabledMask);
            Assert.Equal(0, added[0].Mask!.Get(24, 30, 0));
            Assert.Same(source, added[0].Image);
            Assert.True(Button(pane, "Mirror Horizontally").IsEnabled);

            var enable = NamedContent<CheckBox>(pane, "Enable Mask");
            var edit = NamedContent<CheckBox>(pane, "Edit Mask");
            Click(main, edit);
            Assert.True(edit.IsChecked);
            Assert.False(Button(pane, "Mirror Horizontally").IsEnabled);
            Assert.False(Named<ComboBox>(pane, "16-bit PNG mode").IsEnabled);
            Assert.False(Named<TextBox>(pane, "16-bit RGB hex color").IsEnabled);
            Assert.False(Button(pane, "Apply Levels").IsEnabled);
            Named<NumericUpDown>(pane, "Precision mask value").Value = VisibleCoverage;
            Named<NumericUpDown>(pane, "Paint diameter").Value = 1;

            var preview = Named<Image>(pane, "PNG inspection preview");
            var first = Position(main, preview, 20.5, 30.5);
            var far = Position(main, preview, 32.5, 30.5);
            main.MouseDown(first, MouseButton.Left, RawInputModifiers.None);
            Assert.True(pane.IsBusy);
            main.MouseMove(far, RawInputModifiers.LeftMouseButton);
            main.MouseMove(first, RawInputModifiers.LeftMouseButton);
            main.MouseUp(first, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(pane.IsBusy);
            var painted = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.Same(source, painted[0].Image);
            Assert.Equal(Ink, painted[0].Image.Pixel(24, 30));
            Assert.Equal(65535 - VisibleCoverage, painted[0].Mask!.Get(24, 30, 0));
            Assert.Equal(0, painted[0].Mask!.Get(24, 24, 0));
            Assert.Equal(VisibleCoverage, painted.Composite().Pixel(24, 30).A);
            pane.InspectPixel(24, 30);
            Assert.Equal("(24, 30)    R 4661    G 43981    B 26505    A 65535    Mask 4661", pane.InspectedValues);

            using (var archive = new MemoryStream())
            {
                painted.Write(archive);
                archive.Position = 0;
                var reopened = HighDepthProject.Read(archive);
                Assert.Equal(65535 - VisibleCoverage, reopened[0].Mask!.Get(24, 30, 0));
                Assert.Equal(Ink, reopened[0].Image.Pixel(24, 30));
            }

            Click(main, Button(pane, "Undo"));
            Assert.Same(added, pane.CurrentProject); // One gesture, not one history entry per dab.
            Click(main, Button(pane, "Redo"));
            Assert.Same(painted, pane.CurrentProject);
            Click(main, enable);
            var disabled = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.False(disabled[0].HasEnabledMask);
            Assert.Same(painted[0].Mask, disabled[0].Mask);
            Assert.Equal(ushort.MaxValue, disabled.Composite().Pixel(24, 30).A);
            Assert.False(edit.IsChecked);
            Assert.False(edit.IsEnabled);
            pane.InspectPixel(24, 30);
            Assert.EndsWith("Mask 4661 (disabled)", pane.InspectedValues);

            Click(main, enable);
            Assert.True(pane.CurrentProject![0].HasEnabledMask);
            Click(main, Button(pane, "Remove Mask"));
            Assert.Null(pane.CurrentProject![0].Mask);
            Assert.Same(source, pane.CurrentProject![0].Image);
            Click(main, Button(pane, "Undo"));
            Assert.Equal(VisibleCoverage, pane.CurrentProject!.Composite().Pixel(24, 30).A);
        }
        finally
        {
            if (pane is { IsDisposed: false }) pane.SetProject(new HighDepthProject(source, "Cleanup"), "Clean.gmp16");
            foreach (var dialog in main.OwnedWindows.ToArray()) dialog.Close();
            main.Close();
        }
    }

    [AvaloniaFact]
    public void FloatingWrapperCanApplyAndInspectMaskWhileOrdinaryBrushStillTargetsOnlyImage()
    {
        var tool = new HighDepthPngWindow();
        tool.Show();
        try
        {
            var source = OpaqueFixture();
            tool.SetImage(source, "Floating");
            var pane = tool.Pane;
            Click(tool, Button(pane, "Add Mask"));
            var edit = NamedContent<CheckBox>(pane, "Edit Mask");
            Click(tool, edit);
            Named<NumericUpDown>(pane, "Precision mask value").Value = 0;
            Named<NumericUpDown>(pane, "Paint diameter").Value = 1;
            var preview = Named<Image>(pane, "PNG inspection preview");
            Tap(tool, Position(tool, preview, 25.5, 31.5));
            tool.InspectPixel(25, 31);
            Assert.EndsWith("Mask 0", tool.InspectedValues);
            var masked = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.Same(source, masked[0].Image);

            Click(tool, edit);
            Named<ComboBox>(pane, "16-bit PNG mode").SelectedItem = "Paint";
            Named<TextBox>(pane, "16-bit RGB hex color").Text = "1236ABCD6789";
            Tap(tool, Position(tool, preview, 25.5, 31.5));
            var recolored = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.Equal(0x1236, recolored[0].Image.Pixel(25, 31).R);
            Assert.Same(masked[0].Mask, recolored[0].Mask);
            Assert.Equal(0, recolored.Composite().Pixel(25, 31).A);
        }
        finally { tool.Close(); }
    }

    [Fact]
    public void NonOpaqueStrokeKeepsMaximumCoverageAndPublishedMaskTilesRemainImmutable()
    {
        var source = PrecisionTileRaster.Blank(112, 67, 1);
        var stroke = new PrecisionMaskStroke(source, targetCoverage: 0, opacity: 32768, diameter: 1);
        stroke.DrawSegment(8.5, 10.5, 22.5, 10.5);
        var first = stroke.Freeze();
        stroke.DrawSegment(22.5, 10.5, 8.5, 10.5);
        Assert.Same(first, stroke.Freeze()); // Revisiting a pixel in one stroke does not compound the effect.
        Assert.Equal(32767, stroke.CoverageAt(17, 10));
        stroke.DrawSegment(96.5, 10.5, 96.5, 10.5);
        var both = stroke.Freeze();
        Assert.Equal(0, first.Get(96, 10, 0));
        Assert.Equal(32768, both.Get(96, 10, 0));
        Assert.Equal(1, first.SharedTileCount(both));

        var reveal = new PrecisionMaskStroke(both, targetCoverage: ushort.MaxValue, opacity: ushort.MaxValue, diameter: 1);
        reveal.DrawSegment(96.5, 10.5, 96.5, 10.5);
        var result = reveal.Freeze();
        Assert.Equal(0, result.Get(96, 10, 0));
        Assert.Equal(32768, both.Get(96, 10, 0));
    }

    private static HighDepthPng OpaqueFixture()
    {
        var canvas = HighDepthPng.Blank(76, 64);
        var fill = new HighDepthPng.PaintStroke(canvas, (Ink.R, Ink.G, Ink.B), Ink.A, 128, erase: false);
        fill.DrawSegment(38, 32, 38, 32);
        return fill.Image;
    }

    private static T Named<T>(Control ancestor, string name) where T : Control =>
        ancestor.GetLogicalDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);

    private static T NamedContent<T>(Control ancestor, string name) where T : ContentControl =>
        ancestor.GetLogicalDescendants().OfType<T>().Single(control => Equals(control.Content, name));

    private static Button Button(Control ancestor, string name) =>
        NamedContent<Button>(ancestor, name);

    private static void Click(Window window, Control control)
    {
        Realize(window);
        Tap(window, Position(window, control, control.Bounds.Width / 2, control.Bounds.Height / 2));
    }

    private static Point Position(Window owner, Control target, double x, double y)
    {
        var point = target.TranslatePoint(new Point(x, y), owner);
        Assert.NotNull(point);
        var hit = Assert.IsAssignableFrom<Visual>(owner.InputHitTest(point.Value));
        Assert.Contains(target, hit.GetSelfAndVisualAncestors());
        return point.Value;
    }

    private static void Tap(Window owner, Point point)
    {
        owner.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        owner.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Realize(Window owner)
    {
        Dispatcher.UIThread.RunJobs();
        using (owner.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }
}
