// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionFilterPreviewPaneTests
{
    [AvaloniaFact]
    public void NativeDialogsRejectInvalidInputsCancelSafelyAndApplyBeyondCropInOneUndo()
    {
        var main = new MainWindow();
        HighDepthPngPane? pane = null;
        try
        {
            main.Show();
            var brush = new HighDepthPng.PaintStroke(HighDepthPng.Blank(420, 32), (0x4321, 0x8765, 0xABC7),
                48801, 64, erase: false);
            brush.DrawSegment(3.5, 9.5, 415.5, 9.5);
            var source = brush.Image;
            pane = Assert.IsType<HighDepthPngPane>(main.CreatePrecisionTab());
            pane.SetImage(source, "Unscaled.png");
            var starting = pane.CurrentProject;
            Realize(main);

            var blur = Open("Preview precision Gaussian Blur");
            var radius = Control<TextBox>(blur, "Precision preview radius");
            var applyBlur = Button(blur, "Apply");
            var picture = Control<Image>(blur, "Precision filter crop preview");
            radius.Text = "2.5";
            PumpUntil(() => !applyBlur.IsEnabled && picture.Source == null);
            radius.Text = "6";
            PumpUntil(() => applyBlur.IsEnabled && picture.Source != null);
            Assert.Same(starting, pane.CurrentProject);
            Assert.False(pane.HasUnsavedChanges);
            Button(blur, "Cancel").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            PumpUntil(() => !main.OwnedWindows.Contains(blur) && !pane.IsBusy);
            Assert.Same(starting, pane.CurrentProject);
            Assert.False(pane.CanUndo);

            var dialog = Open("Preview precision Levels");
            var black = Control<TextBox>(dialog, "Precision preview black");
            var white = Control<TextBox>(dialog, "Precision preview white");
            var gamma = Control<TextBox>(dialog, "Precision preview gamma");
            var x = Control<TextBox>(dialog, "Precision preview crop X");
            var apply = Button(dialog, "Apply");
            black.Text = "400";
            white.Text = "128";
            PumpUntil(() => !apply.IsEnabled);
            apply.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Assert.Contains(dialog, main.OwnedWindows);
            white.Text = "63000";
            gamma.Text = "not-a-number";
            Assert.False(apply.IsEnabled);
            gamma.Text = "1";
            x.Text = "99999";
            Assert.False(apply.IsEnabled);
            x.Text = "130";
            PumpUntil(() => apply.IsEnabled);
            Assert.Same(starting, pane.CurrentProject);
            Assert.False(pane.HasUnsavedChanges);
            apply.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            PumpUntil(() => !main.OwnedWindows.Contains(dialog) && !pane.IsBusy && pane.CanUndo);

            var output = Assert.IsType<HighDepthProject>(pane.CurrentProject)[0].Image;
            var expected = source.WithLevels(400, 63000, 1);
            // Outside the crop (130–385) as well as inside it.
            Assert.NotEqual(source.Pixel(3, 9), output.Pixel(3, 9));
            Assert.Equal(expected.Pixel(3, 9), output.Pixel(3, 9));
            Assert.Equal(expected.Pixel(182, 9), output.Pixel(182, 9));
            Assert.Equal(expected.Pixel(412, 9), output.Pixel(412, 9));
            pane.StepHistory(undoing: true);
            Assert.Same(starting, pane.CurrentProject);
            Assert.False(pane.CanUndo);

            Window Open(string automationName)
            {
                Control<Button>(pane!, automationName).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                PumpUntil(() => main.OwnedWindows.Any(child => child.IsVisible));
                var window = main.OwnedWindows.Single(child => child.IsVisible);
                Realize(window);
                return window;
            }
        }
        finally
        {
            foreach (var child in main.OwnedWindows.ToArray()) child.Close();
            pane?.Dispose();
            main.Close();
        }
    }

    private static T Control<T>(ILogical root, string name) where T : Avalonia.Controls.Control =>
        root.GetLogicalDescendants().OfType<T>().Single(item => AutomationProperties.GetName(item) == name);
    private static Button Button(Window window, string content) =>
        window.GetLogicalDescendants().OfType<Button>().Single(item => Equals(item.Content, content));

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private static void PumpUntil(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.ElapsedMilliseconds < 8000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Timed out waiting for the bounded precision preview.");
    }
}
