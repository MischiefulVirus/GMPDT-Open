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
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionFileIntakeTests
{
    [AvaloniaFact]
    public async Task MixedStartupPreservesNativePrecisionTabsAndReplacesOnlyTheBlankRasterTab()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;

        // An unreadable recognized project must not block later startup arguments.
        await window.IntakeStartupFilesAsync(new[] { fixture.Invalid, fixture.Png, fixture.Project, fixture.Ordinary });
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal(fixture.Ordinary, Tabs(window)[0].GetProperty("path").GetString());
        Assert.True(Tabs(window)[0].GetProperty("active").GetBoolean());
        AssertPrecision(window, fixture.Png, expectedLayers: 1, red: 4661);
        AssertPrecision(window, fixture.Project, expectedLayers: 2, red: 4662);
        NavigateTab(window, Path.GetFileName(fixture.Ordinary));
        Assert.False(PrecisionHost(window).IsVisible);
        Assert.True(Tabs(window)[0].GetProperty("active").GetBoolean());
        Assert.Empty(window.OwnedWindows);
    }

    [AvaloniaFact]
    public async Task PrecisionOnlyStartupKeepsTheBlankRasterButActivatesItsOwnTab()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;
        var initial = window.FindControl<DocumentView>("View")!.Document;

        await window.IntakeStartupFilesAsync(new[] { fixture.Project });
        Assert.True(PrecisionHost(window).IsVisible);
        Assert.Null(window.FindControl<DocumentView>("View")!.Document);
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal("Untitled", Tabs(window)[0].GetProperty("name").GetString());
        Assert.False(Tabs(window)[0].GetProperty("active").GetBoolean());
        AssertPrecision(window, fixture.Project, expectedLayers: 2, red: 4662);

        NavigateTab(window, "Untitled");
        Assert.Same(initial, window.FindControl<DocumentView>("View")!.Document);
        AssertPrecision(window, fixture.Project, expectedLayers: 2, red: 4662);
        await window.IntakeStartupFilesAsync(new[] { fixture.Ordinary });
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal(fixture.Ordinary, Tabs(window)[0].GetProperty("path").GetString());
    }

    [AvaloniaFact]
    public async Task MixedTypedDropAfterPrecisionActivatesOpensAllOrdinaryFilesAsOwnTabs()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;
        var initial = window.FindControl<DocumentView>("View")!.Document;
        int initialHistory = initial.HI;
        int chooserCalls = 0;
        window.DropDestinationOverride = _ =>
        {
            chooserCalls++;
            return Task.FromResult(MainWindow.FileDropNewLayer);
        };

        using var preciseFile = await window.StorageProvider.TryGetFileFromPathAsync(fixture.Project);
        using var ordinaryFile = await window.StorageProvider.TryGetFileFromPathAsync(fixture.Ordinary);
        using var secondFile = await window.StorageProvider.TryGetFileFromPathAsync(fixture.OrdinarySecond);
        var transfer = new DataTransfer();
        foreach (var file in new[] { preciseFile, ordinaryFile, secondFile })
        {
            Assert.NotNull(file);
            var item = new DataTransferItem();
            item.Set(DataFormat.File, () => file);
            transfer.Add(item);
        }

        Drop(window, transfer);
        PumpUntil(() => Tabs(window).GetArrayLength() == 3);
        Assert.Equal(0, chooserCalls);
        Assert.False(window.HasPlacement);
        Assert.Equal(new[] { fixture.Ordinary, fixture.OrdinarySecond },
            Tabs(window).EnumerateArray().Skip(1).Select(tab => tab.GetProperty("path").GetString()));
        Assert.True(Tabs(window)[2].GetProperty("active").GetBoolean());
        AssertPrecision(window, fixture.Project, expectedLayers: 2, red: 4662);

        NavigateTab(window, "Untitled");
        Assert.Same(initial, window.FindControl<DocumentView>("View")!.Document);
        Assert.Equal(initialHistory, initial.HI);
        Assert.False(initial.Dirty);
        Assert.Empty(window.OwnedWindows);
    }

    [AvaloniaFact]
    public async Task TypedOrdinaryPngStillStagesWhenDroppedOnAnActiveRasterTab()
    {
        using var fixture = new Fixture();
        using var ui = new IntakeWindow();
        var window = ui.Window;
        await window.IntakeStartupFilesAsync(new[] { fixture.Project });
        Assert.True(PrecisionHost(window).IsVisible);
        NavigateTab(window, "Untitled");
        var visited = new List<string>();
        window.DropDestinationOverride = path =>
        {
            visited.Add(path);
            return Task.FromResult(MainWindow.FileDropNewLayer);
        };

        using var ordinaryFile = await window.StorageProvider.TryGetFileFromPathAsync(fixture.Ordinary);
        Assert.NotNull(ordinaryFile);
        var transfer = new DataTransfer();
        var ordinary = new DataTransferItem();
        ordinary.Set(DataFormat.File, () => ordinaryFile);
        transfer.Add(ordinary);

        Drop(window, transfer);
        PumpUntil(() => window.HasPlacement);
        Assert.Equal(new[] { fixture.Ordinary }, visited);
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal("Untitled", Tabs(window)[0].GetProperty("name").GetString());
        window.ExecuteAutomation("cancel_edit", JsonSerializer.SerializeToElement(new { }));
        Assert.False(window.HasPlacement);
        AssertPrecision(window, fixture.Project, expectedLayers: 2, red: 4662);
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
        PumpUntil(() => Tabs(window).GetArrayLength() == 1);
        Assert.Equal(fixture.Ordinary, Tabs(window)[0].GetProperty("path").GetString());
        AssertPrecision(window, fixture.PngWithApngSuffix, expectedLayers: 1, red: 4661);
        Assert.Empty(window.OwnedWindows);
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
        Assert.False(PrecisionHost(window).IsVisible);
        Assert.Empty(window.OwnedWindows);
        Assert.Single(Tabs(window).EnumerateArray());
        Assert.Equal((ushort)4661, HighDepthPng.Load(fixture.Ordinary).Pixel(1, 2).R);
    }

    private static ContentControl PrecisionHost(MainWindow window) =>
        window.FindControl<ContentControl>("PrecisionTabHost")!;

    private static void AssertPrecision(MainWindow main, string path, int expectedLayers, int red)
    {
        NavigateTab(main, "16-bit · " + Path.GetFileName(path));
        var host = PrecisionHost(main);
        Assert.True(host.IsVisible);
        Assert.Null(main.FindControl<DocumentView>("View")!.Document);
        var pane = Assert.IsType<HighDepthPngPane>(host.Content);
        var project = Assert.IsType<HighDepthProject>(pane.CurrentProject);
        Assert.Equal(expectedLayers, project.Count);
        Assert.Equal((ushort)red, project[expectedLayers - 1].Image.Pixel(1, 2).R);
        pane.InspectPixel(1, 2);
        Assert.Equal($"(1, 2)    R {red}    G 43981    B 26505    A 65535", pane.InspectedValues);
    }

    private static void NavigateTab(MainWindow window, string label)
    {
        Render(window);
        var strip = window.FindControl<StackPanel>("DocumentTabs")!;
        var button = Assert.Single(strip.GetVisualDescendants().OfType<Button>(), item =>
            item.IsEffectivelyVisible && AutomationProperties.GetName(item) == label);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point));
        Assert.Contains(button, hit.GetSelfAndVisualAncestors());
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drop(MainWindow window, DataTransfer transfer)
    {
        Render(window);
        var host = PrecisionHost(window);
        Control surface = host.IsVisible ? host : window.FindControl<DocumentView>("View")!;
        var point = surface.TranslatePoint(new Point(surface.Bounds.Width / 2, surface.Bounds.Height / 2), window)!.Value;
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
    }

    private static void Render(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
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
        internal string OrdinarySecond { get; }
        internal string Invalid { get; }

        internal Fixture()
        {
            Directory.CreateDirectory(directory);
            Png = Path.Combine(directory, "Precise image.PNG");
            Project = Path.Combine(directory, "Precise artwork.GMP16");
            PngWithApngSuffix = Path.Combine(directory, "Precise static image.APNG");
            Ordinary = Path.Combine(directory, "Ordinary image.png");
            OrdinarySecond = Path.Combine(directory, "Next ordinary image.png");
            Invalid = Path.Combine(directory, "Unreadable project.gmp16");

            var blank = HighDepthPng.Blank(8, 8);
            var low = Stroke(blank, 0x1235);
            low.SaveNewFile(Png);
            File.Copy(Png, PngWithApngSuffix);
            var layered = new HighDepthProject(low, "Base").Add(Stroke(blank, 0x1236), "Overlay");
            using (var file = File.Create(Project)) layered.Write(file);
            using (var bitmap = Px.Make(8, 8)) DocumentIo.Export(bitmap, Ordinary);
            File.Copy(Ordinary, OrdinarySecond);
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
