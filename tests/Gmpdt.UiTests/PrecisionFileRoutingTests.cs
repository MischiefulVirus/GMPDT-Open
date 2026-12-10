// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionFileRoutingTests
{
    [AvaloniaFact]
    public async Task MainOpenRoutesPrecisePngAndProjectWithoutReplacingOtherDocuments()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gmpdt-precision-open-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var main = new MainWindow();
        main.Show();
        try
        {
            var ordinary = main.FindControl<DocumentView>("View")!.Document;
            var source = HighDepthPng.Blank(4, 4);
            var stroke = new HighDepthPng.PaintStroke(source, (0x1235, 0xABCD, 0x6789), 65535, 1, erase: false);
            stroke.DrawSegment(1.5, 2.5, 1.5, 2.5);
            string png = Path.Combine(dir, "depth.PNG");
            stroke.Image.SaveNewFile(png);
            string layered = Path.Combine(dir, "depth.gmp16");
            using (var file = File.Create(layered)) new HighDepthProject(stroke.Image, "Precise").Write(file);

            Assert.Contains("will not convert", Assert.Throws<NotSupportedException>(() => DocumentIo.Open(png)).Message);
            Assert.Throws<NotSupportedException>(() => DocumentIo.Open(layered));
            var automation = Assert.Throws<NotSupportedException>(() =>
                main.ExecuteAutomation("open_image", JsonSerializer.SerializeToElement(new { path = png })));
            Assert.Contains("will not convert", automation.Message);
            Assert.True(await main.TryOpenPrecisionPathAsync(png));
            var host = main.FindControl<ContentControl>("PrecisionTabHost")!;
            var pngPane = Assert.IsType<HighDepthPngPane>(host.Content);
            pngPane.InspectPixel(1, 2);
            Assert.Equal("(1, 2)    R 4661    G 43981    B 26505    A 65535", pngPane.InspectedValues);
            Assert.Null(main.FindControl<DocumentView>("View")!.Document);
            var state = JsonSerializer.SerializeToElement(main.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })));
            Assert.Equal(16, state.GetProperty("activePrecision").GetProperty("bitDepth").GetInt32());
            Assert.Throws<NotSupportedException>(() =>
                main.ExecuteAutomation("add_layer", JsonSerializer.SerializeToElement(new { })));
            Assert.Single(ordinary.Layers);

            Assert.True(await main.TryOpenPrecisionPathAsync(layered));
            var projectPane = Assert.IsType<HighDepthPngPane>(host.Content);
            Assert.NotSame(pngPane, projectPane);
            projectPane.InspectPixel(1, 2);
            Assert.Equal(pngPane.InspectedValues, projectPane.InspectedValues);
            Assert.Empty(main.OwnedWindows);

            var inputBlack = projectPane.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Input black");
            inputBlack.Value = 200;
            await projectPane.ApplyLevels();
            Assert.NotEqual((ushort)4661, projectPane.CurrentProject![0].Image.Pixel(1, 2).R);
            var undo = main.FindControl<Button>("UndoAction")!;
            var redo = main.FindControl<Button>("RedoAction")!;
            Assert.True(undo.IsEnabled);
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal((ushort)4661, projectPane.CurrentProject![0].Image.Pixel(1, 2).R);
            Assert.True(redo.IsEnabled);
            redo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotEqual((ushort)4661, projectPane.CurrentProject![0].Image.Pixel(1, 2).R);
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(projectPane.HasUnsavedChanges);

            string low = Path.Combine(dir, "normal.png");
            using var normal = new System.Drawing.Bitmap(4, 4);
            normal.Save(low, System.Drawing.Imaging.ImageFormat.Png);
            Assert.False(await main.TryOpenPrecisionPathAsync(low));
            Assert.False(await main.TryOpenPrecisionPathAsync(Path.Combine(dir, "ordinary.jpg")));
            Assert.Same(projectPane, host.Content);

            // Exercise the main editor's Save route, not just the pane helper.
            redo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            projectPane.StateChanged += (_, _) =>
            {
                if (!projectPane.IsBusy && !projectPane.HasUnsavedChanges) saved.TrySetResult();
            };
            var save = main.FindControl<StackPanel>("ActionStrip")!.Children.OfType<Button>()
                .Single(button => Equals(button.Tag, "Save"));
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await saved.Task.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(projectPane.CurrentProject![0].Image.Pixel(1, 2),
                HighDepthPngPane.ReadProjectPath(layered)[0].Image.Pixel(1, 2));

            main.ExecuteAutomation("select_tab", JsonSerializer.SerializeToElement(new { index = 0 }));
            Assert.Same(ordinary, main.FindControl<DocumentView>("View")!.Document);
            Assert.Null(host.Content);
        }
        finally
        {
            foreach (var window in main.OwnedWindows.ToArray()) window.Close();
            main.Close();
            Directory.Delete(dir, recursive: true);
        }
    }
    [AvaloniaFact]
    public async Task MainCloseCanCancelWithoutDiscardingAnUnsavedPrecisionRevision()
    {
        var main = new MainWindow();
        main.Show();
        try
        {
            var menu = main.GetLogicalDescendants().OfType<MenuItem>()
                .Single(item => AutomationProperties.GetName(item) == "16-bit PNG Tool");
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var precision = Assert.IsType<HighDepthPngWindow>(Assert.Single(main.OwnedWindows));
            var start = new HighDepthPng.PaintStroke(HighDepthPng.Blank(8, 8),
                (0x1235, 0xABCD, 0x6789), 65535, 1, erase: false);
            start.DrawSegment(1.5, 2.5, 1.5, 2.5);
            precision.SetImage(start.Image, "Unsaved.png");
            var inputBlack = precision.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Input black");
            inputBlack.Value = 5;
            await precision.ApplyLevels();
            Assert.True(precision.NeedsOwnerCloseCheck);

            main.Close();
            var prompt = Assert.Single(precision.OwnedWindows);
            var cancel = prompt.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Cancel"));
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();

            Assert.True(main.IsVisible);
            Assert.Contains(precision, main.OwnedWindows);
            Assert.True(precision.NeedsOwnerCloseCheck);
        }
        finally
        {
            foreach (var window in main.OwnedWindows.ToArray())
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                window.Close();
            }
            main.Close();
        }
    }

    [AvaloniaFact]
    public async Task DirtyEmbeddedPrecisionTabSurvivesCancelingMainWindowClose()
    {
        var main = new MainWindow();
        main.Show();
        HighDepthPngPane? pane = null;
        try
        {
            var start = new HighDepthPng.PaintStroke(HighDepthPng.Blank(8, 8),
                (0x1235, 0xABCD, 0x6789), 65535, 1, erase: false);
            start.DrawSegment(1.5, 2.5, 1.5, 2.5);
            main.OpenPrecisionTab(new HighDepthProject(start.Image, "Ink"), "Unsaved.gmp16");
            var host = main.FindControl<ContentControl>("PrecisionTabHost")!;
            pane = Assert.IsType<HighDepthPngPane>(host.Content);
            var inputBlack = pane.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Input black");
            inputBlack.Value = 5;
            await pane.ApplyLevels();
            var revised = pane.CurrentProject;
            Assert.True(pane.HasUnsavedChanges);

            main.Close();
            var prompt = Assert.Single(main.OwnedWindows);
            var cancel = prompt.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Cancel"));
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();

            Assert.True(main.IsVisible);
            Assert.Same(pane, host.Content);
            Assert.Same(revised, pane.CurrentProject);
            Assert.True(pane.HasUnsavedChanges);
        }
        finally
        {
            foreach (var dialog in main.OwnedWindows.ToArray()) dialog.Close();
            pane?.StepHistory(undoing: true);
            main.Close();
        }
    }

}
