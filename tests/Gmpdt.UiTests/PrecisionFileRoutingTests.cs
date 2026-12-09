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
            var pngWindow = Assert.IsType<HighDepthPngWindow>(Assert.Single(main.OwnedWindows));
            pngWindow.InspectPixel(1, 2);
            Assert.Equal("(1, 2)    R 4661    G 43981    B 26505    A 65535", pngWindow.InspectedValues);

            Assert.True(await main.TryOpenPrecisionPathAsync(layered));
            Assert.Equal(2, main.OwnedWindows.Count());
            var layerWindow = Assert.IsType<HighDepthPngWindow>(main.OwnedWindows.Single(window => window != pngWindow));
            layerWindow.InspectPixel(1, 2);
            Assert.Equal(pngWindow.InspectedValues, layerWindow.InspectedValues);

            string low = Path.Combine(dir, "normal.png");
            using var normal = new System.Drawing.Bitmap(4, 4);
            normal.Save(low, System.Drawing.Imaging.ImageFormat.Png);
            Assert.False(await main.TryOpenPrecisionPathAsync(low));
            Assert.Equal(2, main.OwnedWindows.Count());
            Assert.False(await main.TryOpenPrecisionPathAsync(Path.Combine(dir, "ordinary.jpg")));
            Assert.Same(ordinary, main.FindControl<DocumentView>("View")!.Document);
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

}
