// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

using Pointer = Avalonia.Input.Pointer;

namespace Gmpdt.UiTests;

public sealed class PrecisionBrushPressureTests
{
    private const int Width = 240, Height = 48, InkY = 23;
    private static readonly (ushort R, ushort G, ushort B) Ink = (0x1235, 0xABCD, 0x6789);
    private static readonly (ushort R, ushort G, ushort B, ushort A) Clear = (0, 0, 0, 0);

    [Fact]
    public void BrushInterpolatesCoverageBetweenPointsUsingAll16BitsAndKeepsPigment()
    {
        var source = HighDepthPng.Blank(140, 38);
        var brush = new HighDepthPng.PaintStroke(source, Ink, 0xC003, 22, false);
        brush.DrawSegment(8.5, 18.5, 120.5, 18.5, (.25, .125), (.75, .875));
        Assert.True(brush.Changed);
        Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)6144), brush.Image.Pixel(8, 18));
        Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)24578), brush.Image.Pixel(64, 18));
        Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)43011), brush.Image.Pixel(120, 18));
        Assert.Equal(Clear, brush.Image.Pixel(24, 24));
        Assert.NotEqual(Clear, brush.Image.Pixel(104, 24));
        Assert.Equal(Clear, source.Pixel(64, 18));

        var eraser = new HighDepthPng.PaintStroke(brush.Image, default, 65535, 1, true);
        eraser.DrawSegment(64.5, 18.5, 64.5, 18.5, (1, .125), (1, .125));
        Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)21506), eraser.Image.Pixel(64, 18));
    }

    [AvaloniaFact]
    public void RoutedPenUsesLiveMainWindowSettingsAndKeepsFinalSegmentAndOneUndo()
    {
        var main = new MainWindow();
        HighDepthPngPane? pane = null;
        try
        {
            main.Show();
            pane = Assert.IsType<HighDepthPngPane>(main.CreatePrecisionTab());
            pane.SetImage(HighDepthPng.Blank(Width, Height), "Pressure.png");
            Realize(main);
            // Apply through the real Settings surface after mounting the precision
            // tab. The test changes only this editor session, not user preferences.
            typeof(MainWindow).GetField("penPressurePath", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(main, null);
            var setting = main.FindControl<MenuItem>("OpenSettingsMenu")!;
            Assert.True(setting.IsEnabled);
            setting.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Realize(main);
            var settings = Assert.Single(main.OwnedWindows);
            var categories = settings.GetLogicalDescendants().OfType<ListBox>().Single(item => item.Name == "SettingsCategories");
            categories.SelectedItem = categories.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, "pen"));
            Realize(settings);
            var controls = settings.GetLogicalDescendants().ToArray();
            foreach (var option in controls.OfType<CheckBox>().Where(item =>
                item.Content is string value && value.StartsWith("Pressure changes")))
                option.IsChecked = true;
            controls.OfType<NumericUpDown>().Single(item => AutomationProperties.GetName(item) == "Pressure curve").Value = 2m;
            controls.OfType<Button>().Single(item => Equals(item.Content, "Apply pen settings"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(new PenPressureSettings(true, true, 2), main.CurrentPenPressureSettings);
            settings.Close();
            Realize(main);
            SetupBrush(pane);
            var preview = Named<Image>(pane, "PNG inspection preview");
            using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, isPrimary: true);
            var baseline = pane.CurrentProject;
            Press(pen, preview, main, 20, .25f);
            Assert.Same(preview, pen.Captured);
            Move(pen, preview, main, 70, .25f, 20);
            Move(pen, preview, main, 170, 1f, 30);
            Move(pen, preview, main, 210, 1f, 40);
            Assert.Same(baseline, pane.CurrentProject);
            Release(pen, preview, main, 231);
            Assert.Null(pen.Captured);

            var painted = Assert.IsType<HighDepthProject>(pane.CurrentProject)[0].Image;
            Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)4096), painted.Pixel(45, InkY));
            Assert.InRange((int)painted.Pixel(120, InkY).A, 31_000, 40_000);
            Assert.Equal((Ink.R, Ink.G, Ink.B, ushort.MaxValue), painted.Pixel(195, InkY));
            Assert.Equal(Clear, painted.Pixel(45, InkY + 8));
            Assert.Equal((Ink.R, Ink.G, Ink.B, ushort.MaxValue), painted.Pixel(195, InkY + 8));
            Assert.Equal((Ink.R, Ink.G, Ink.B, ushort.MaxValue), painted.Pixel(229, InkY));
            Assert.True(pane.CanUndo);
            pane.StepHistory(undoing: true);
            Assert.Same(baseline, pane.CurrentProject);
            Assert.False(pane.CanUndo);
        }
        finally
        {
            pane?.Dispose();
            main.Close();
        }
    }

    [AvaloniaFact]
    public void DetachedPaneSupportsPenButDoesNotUseSyntheticMousePressure()
    {
        var tool = new HighDepthPngWindow(() => new PenPressureSettings(false, true, 1));
        try
        {
            tool.Show();
            tool.SetImage(HighDepthPng.Blank(Width, Height), "Detached.png");
            Realize(tool);
            SetupBrush(tool.Pane);
            var preview = Named<Image>(tool.Pane, "PNG inspection preview");
            using (var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, isPrimary: true))
            {
                Press(pen, preview, tool, 35, .5f);
                Release(pen, preview, tool, 35);
            }
            using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true))
            {
                Press(mouse, preview, tool, 160, .125f);
                Release(mouse, preview, tool, 160);
            }
            var image = Assert.IsType<HighDepthProject>(tool.CurrentProject)[0].Image;
            Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)32768), image.Pixel(35, InkY));
            Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)32768), image.Pixel(35, InkY + 8));
            Assert.Equal((Ink.R, Ink.G, Ink.B, ushort.MaxValue), image.Pixel(160, InkY));
            Assert.Equal((Ink.R, Ink.G, Ink.B, ushort.MaxValue), image.Pixel(160, InkY + 8));
        }
        finally
        {
            tool.Pane.Dispose();
            tool.Close();
        }
    }

    private static void SetupBrush(HighDepthPngPane pane)
    {
        Named<ComboBox>(pane, "16-bit PNG mode").SelectedItem = "Paint";
        Named<TextBox>(pane, "16-bit RGB hex color").Text = "1235ABCD6789";
        Named<NumericUpDown>(pane, "Paint diameter").Value = 24;
        Named<NumericUpDown>(pane, "Paint opacity percent").Value = 100;
    }

    private static T Named<T>(HighDepthPngPane pane, string name) where T : Control =>
        pane.GetLogicalDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private static Point Locate(Image preview, Window window, int x) => preview.TranslatePoint(
        new Point((x + .5) * preview.Bounds.Width / Width, (InkY + .5) * preview.Bounds.Height / Height), window)!.Value;

    private static void Press(Pointer pointer, Image preview, Window window, int x, float pressure) => preview.RaiseEvent(
        new PointerPressedEventArgs(preview, pointer, window, Locate(preview, window, x), 10,
            Properties(PointerUpdateKind.LeftButtonPressed, pressure, true), KeyModifiers.None));

    private static void Move(Pointer pointer, Image preview, Window window, int x, float pressure, ulong timestamp) => preview.RaiseEvent(
        new PointerEventArgs(InputElement.PointerMovedEvent, preview, pointer, window, Locate(preview, window, x), timestamp,
            Properties(PointerUpdateKind.Other, pressure, true), KeyModifiers.None));

    private static void Release(Pointer pointer, Image preview, Window window, int x) => preview.RaiseEvent(
        new PointerReleasedEventArgs(preview, pointer, window, Locate(preview, window, x), 60,
            Properties(PointerUpdateKind.LeftButtonReleased, 0, false), KeyModifiers.None, MouseButton.Left));

    private static PointerPointProperties Properties(PointerUpdateKind kind, float pressure, bool down) =>
        new(down ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None, kind, 0, pressure, 0, 0);
}
