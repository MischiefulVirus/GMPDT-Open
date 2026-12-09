// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionFileIntakeTests
{
    [AvaloniaFact]
    public async Task PrecisionStartupFilesOpenSeparatelyAndOnlyOrdinaryIntakeReplacesBlankTab()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;

        // An unreadable recognized project must not block later startup arguments.
        await window.IntakeStartupFilesAsync(new[] { fixture.Invalid, fixture.Png, fixture.Project });
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal("Untitled", Tabs(window)[0].GetProperty("name").GetString());
        AssertPrecision(window, expectedLayers: 1, red: 4661);
        AssertPrecision(window, expectedLayers: 2, red: 4662);

        await window.IntakeStartupFilesAsync(new[] { fixture.Ordinary });
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal(fixture.Ordinary, Tabs(window)[0].GetProperty("path").GetString());
        Assert.Equal(2, window.OwnedWindows.Count());
    }

    [AvaloniaFact]
    public async Task TypedLocalPrecisionProjectSkipsLayerPlacementButOrdinaryPngStillStages()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;
        var visited = new List<string>();
        window.DropDestinationOverride = path =>
        {
            visited.Add(path);
            return Task.FromResult(MainWindow.FileDropNewLayer);
        };

        using var preciseFile = await window.StorageProvider.TryGetFileFromPathAsync(fixture.Project);
        using var ordinaryFile = await window.StorageProvider.TryGetFileFromPathAsync(fixture.Ordinary);
        Assert.NotNull(preciseFile);
        Assert.NotNull(ordinaryFile);
        var transfer = new DataTransfer();
        var project = new DataTransferItem();
        project.Set(DataFormat.File, () => preciseFile);
        transfer.Add(project);
        var ordinary = new DataTransferItem();
        ordinary.Set(DataFormat.File, () => ordinaryFile);
        transfer.Add(ordinary);

        Drop(window, transfer);
        PumpUntil(() => window.HasPlacement && window.OwnedWindows.Count() == 1);
        Assert.Equal(new[] { fixture.Ordinary }, visited);
        Assert.Single(Tabs(window).EnumerateArray());
        AssertPrecision(window, expectedLayers: 2, red: 4662);
        window.ExecuteAutomation("cancel_edit", JsonSerializer.SerializeToElement(new { }));
        Assert.False(window.HasPlacement);
    }

    [AvaloniaFact]
    public void LocalUriListWithNoActiveDocumentOpensPrecisionAndOrdinaryFilesWithoutConverting()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;
        window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
        Assert.Empty(Tabs(window).EnumerateArray());
        window.DropDestinationOverride = _ => throw new InvalidOperationException("No active document requires no placement choice.");

        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        string[] paths = { fixture.Invalid, fixture.PngWithApngSuffix, fixture.Ordinary };
        string list = string.Join("\r\n", paths.Select(path =>
            new UriBuilder { Scheme = Uri.UriSchemeFile, Path = path }.Uri.AbsoluteUri));
        item.Set(DataFormat.CreateBytesPlatformFormat("text/uri-list"), Encoding.UTF8.GetBytes(list + "\r\n"));
        transfer.Add(item);

        Drop(window, transfer);
        PumpUntil(() => window.OwnedWindows.Count() == 1 && Tabs(window).GetArrayLength() == 1);
        AssertPrecision(window, expectedLayers: 1, red: 4661);
        Assert.Equal(fixture.Ordinary, Tabs(window)[0].GetProperty("path").GetString());
    }

    [AvaloniaFact]
    public async Task FileReplacedWithPrecisionWhileChoosingPlacementIsNeverConverted()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;
        window.DropDestinationOverride = path =>
        {
            Assert.Equal(fixture.Ordinary, path);
            File.Copy(fixture.Png, path, overwrite: true);
            return Task.FromResult(MainWindow.FileDropNewLayer);
        };

        using var file = await window.StorageProvider.TryGetFileFromPathAsync(fixture.Ordinary);
        Assert.NotNull(file);
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.File, () => file);
        transfer.Add(item);

        Drop(window, transfer);
        var status = window.FindControl<TextBlock>("StatusLeft")!;
        PumpUntil(() => status.Text?.Contains("Could not place", StringComparison.Ordinal) == true);
        Assert.Contains("16-bit precision workspace", status.Text);
        Assert.False(window.HasPlacement);
        Assert.Empty(window.OwnedWindows);
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal((ushort)4661, HighDepthPng.Load(fixture.Ordinary).Pixel(1, 2).R);
    }

    private static void AssertPrecision(MainWindow main, int expectedLayers, int red)
    {
        var precision = Assert.Single(main.OwnedWindows.OfType<HighDepthPngWindow>(), candidate =>
        {
            var chooser = Assert.Single(candidate.GetLogicalDescendants().OfType<ComboBox>(), item =>
                AutomationProperties.GetName(item) == "Precision layer");
            return chooser.Items.Count == expectedLayers;
        });
        precision.InspectPixel(1, 2);
        Assert.Equal($"(1, 2)    R {red}    G 43981    B 26505    A 65535", precision.InspectedValues);
    }

    private static void Drop(MainWindow window, DataTransfer transfer)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        var canvas = window.FindControl<DocumentView>("View")!;
        var point = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Assert.True(ready(), "The local file drop did not finish.");
    }

    private static JsonElement Tabs(MainWindow window) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })))
            .GetProperty("tabs");

    private sealed class IntakeWindow : IDisposable
    {
        internal MainWindow Window { get; } = new();

        internal IntakeWindow()
        {
            Window.EnableLocalFileDrop();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var owned in Window.OwnedWindows.ToArray()) owned.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "gmpdt precision intake " + Guid.NewGuid().ToString("N"));

        internal string Png { get; }
        internal string Project { get; }
        internal string PngWithApngSuffix { get; }
        internal string Ordinary { get; }
        internal string Invalid { get; }

        internal Fixture()
        {
            Directory.CreateDirectory(directory);
            Png = Path.Combine(directory, "Precise image.PNG");
            Project = Path.Combine(directory, "Precise artwork.GMP16");
            PngWithApngSuffix = Path.Combine(directory, "Precise static image.APNG");
            Ordinary = Path.Combine(directory, "Ordinary image.png");
            Invalid = Path.Combine(directory, "Unreadable project.gmp16");

            var blank = HighDepthPng.Blank(8, 8);
            var low = Stroke(blank, 0x1235);
            low.SaveNewFile(Png);
            File.Copy(Png, PngWithApngSuffix);
            var layered = new HighDepthProject(low, "Base").Add(Stroke(blank, 0x1236), "Overlay");
            using (var file = File.Create(Project)) layered.Write(file);
            using (var bitmap = Px.Make(8, 8)) DocumentIo.Export(bitmap, Ordinary);
            File.WriteAllText(Invalid, "Not a valid precision project.");
        }

        private static HighDepthPng Stroke(HighDepthPng image, ushort red)
        {
            var stroke = new HighDepthPng.PaintStroke(image, (red, 0xABCD, 0x6789), 65535, 1, erase: false);
            stroke.DrawSegment(1.5, 2.5, 1.5, 2.5);
            return stroke.Image;
        }

        public void Dispose() => Directory.Delete(directory, recursive: true);
    }
}
