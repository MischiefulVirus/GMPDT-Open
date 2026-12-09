// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Text.Json;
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
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class MixedPrecisionTabTests
{
    [AvaloniaFact]
    public void PrecisionTabDetachesTheRasterTargetAndReturnsToTheSameRasterDocument()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            var rasterView = window.FindControl<DocumentView>("View")!;
            var document = rasterView.Document;
            document.Active.Bmp.SetPixel(18, 19, SD.Color.Red);
            document.Touch();
            document.Commit("Raster fixture");
            document.MarkSaved();
            int history = document.HI;

            var precise = new HighDepthProject(HighDepthPng.Blank(12, 10), "Ink");
            window.OpenPrecisionTab(precise, "Example.gmp16");
            Dispatcher.UIThread.RunJobs();
            Assert.Null(rasterView.Document);
            Assert.False(rasterView.IsVisible);
            var host = window.FindControl<ContentControl>("PrecisionTabHost")!;
            Assert.True(host.IsVisible);
            var pane = Assert.IsType<HighDepthPngPane>(host.Content);
            Assert.Same(precise, pane.CurrentProject);
            Assert.Contains("Example.gmp16", window.Title);
            Assert.Contains("16-bit", window.Title);
            var state = State(window);
            var tab = Assert.Single(state.GetProperty("tabs").EnumerateArray());
            Assert.False(tab.GetProperty("active").GetBoolean());
            Assert.Equal(JsonValueKind.Null, state.GetProperty("layers").ValueKind);

            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history, document.HI);
            Assert.Equal(SD.Color.Red.ToArgb(), document.Active.Bmp.GetPixel(18, 19).ToArgb());
            var edit = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Edit"));
            var erase = edit.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Erase Selection"));
            Assert.False(erase.IsEnabled);
            Assert.Null(erase.InputGesture);

            ClickTab(window, "Untitled");
            Assert.Same(document, rasterView.Document);
            Assert.True(rasterView.IsVisible);
            Assert.False(host.IsVisible);
            Assert.Null(host.Content);
            Assert.True(erase.IsEnabled);
            Assert.Equal(new KeyGesture(Key.Delete), erase.InputGesture);
            Assert.True(State(window).GetProperty("tabs")[0].GetProperty("active").GetBoolean());

            ClickTab(window, "16-bit · Example.gmp16");
            Assert.Same(pane, host.Content);
            Assert.Same(precise, pane.CurrentProject);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ClosingACleanPrecisionTabDoesNotCloseOrReplaceTheRasterTab()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            var raster = window.FindControl<DocumentView>("View")!.Document;
            window.OpenPrecisionTab(new HighDepthProject(HighDepthPng.Blank(8, 8), "Blank"), "Clean.png");
            window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(raster, window.FindControl<DocumentView>("View")!.Document);
            Assert.Single(window.FindControl<StackPanel>("DocumentTabs")!.Children);
            Assert.True(State(window).GetProperty("tabs")[0].GetProperty("active").GetBoolean());
        }
        finally { window.Close(); }
    }

    private static JsonElement State(MainWindow window) => JsonSerializer.SerializeToElement(
        window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })));

    private static void ClickTab(Window window, string title) => window.FindControl<StackPanel>("DocumentTabs")!
        .GetLogicalDescendants().OfType<Button>()
        .Single(button => AutomationProperties.GetName(button) == title)
        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
