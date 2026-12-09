// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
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

public sealed class PrecisionRgb16IccPaneTests
{
    private const string ActionName = "Convert embedded RGB ICC to sRGB";

    [AvaloniaFact]
    public async Task NativePrecisionTabConvertsAllRgbLayersWithoutTouchingAlphaMasksOrRasterAndUndoIsOneStep()
    {
        PrecisionRgb16IccTests.RequireLittleCms();
        using var ui = new Session(Fixture());
        var pane = ui.Pane;
        var source = ui.Current;
        var zoom = Named<NumericUpDown>(pane, "Precision zoom percentage");
        zoom.Value = 300;
        var layer = Named<ComboBox>(pane, "Precision layer");
        layer.SelectedIndex = 0;
        Assert.Equal(0, layer.SelectedIndex);
        var mask = source[1].Mask;
        var before = Named<Image>(pane, "PNG inspection preview").Source;
        Assert.True(Named<Button>(pane, ActionName).IsEnabled);
        var dialog = ui.ShowThroughCommand();
        Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
            text => text.Text?.Contains("composited image can look different", StringComparison.Ordinal) == true);
        Assert.Same(source, ui.Current);
        Assert.Same(before, Named<Image>(pane, "PNG inspection preview").Source);
        Assert.False(pane.CanUndo);
        Assert.True(pane.IsBusy);
        Assert.False(await pane.ConfirmOwnerCloseAsync());

        Click(dialog, "Convert");
        await Until(() => !pane.IsBusy && !ui.Window.OwnedWindows.Contains(dialog));
        var converted = ui.Current;
        Assert.NotSame(source, converted);
        Assert.All(new[] { converted[0], converted[1] }, changed => Assert.False(changed.Image.HasProfile));
        Assert.InRange(converted[0].Image.Pixel(0,0).R, (ushort)35210, (ushort)35220);
        Assert.Equal(source[0].Image.Pixel(0,0).A, converted[0].Image.Pixel(0,0).A);
        Assert.Equal(source[1].Image.Pixel(2,0).A, converted[1].Image.Pixel(2,0).A);
        Assert.False(converted[1].Visible);
        Assert.Same(mask, converted[1].Mask);
        Assert.Equal(300m, zoom.Value);
        Assert.Equal(0, layer.SelectedIndex);
        Assert.False(Named<Button>(pane, ActionName).IsEnabled);
        Assert.True(pane.HasUnsavedChanges);
        Assert.True(pane.CanUndo);
        Assert.Null(ui.Window.FindControl<DocumentView>("View")!.Document);
        Assert.Equal(ui.InitialRasterHistory, ui.Raster.HI);
        Assert.False(ui.Raster.Dirty);

        pane.StepHistory(undoing:true);
        Assert.Same(source, ui.Current);
        Assert.False(pane.CanUndo);
        Assert.True(pane.CanRedo);
        Assert.False(pane.HasUnsavedChanges);
        Assert.True(Named<Button>(pane, ActionName).IsEnabled);
        Assert.Equal(300m, zoom.Value);
        Assert.Equal(0, layer.SelectedIndex);
        pane.StepHistory(undoing:false);
        Assert.Same(converted, ui.Current);
    }

    [AvaloniaFact]
    public async Task CancelAfterStartingOrReplaceTheTargetNeverCommitsTheStaleConversion()
    {
        using var ui = new Session(Fixture());
        var original = ui.Current;
        var dialog = ui.ShowThroughCommand();
        Click(dialog, "Convert");
        Assert.Equal("Converting all layers…", Named<TextBlock>(dialog, "Precision ICC conversion status").Text);
        Click(dialog, "Cancel");
        await Until(() => !ui.Pane.IsBusy);
        Assert.Same(original, ui.Current);
        Assert.False(ui.Pane.CanUndo);
        Assert.False(ui.Pane.HasUnsavedChanges);

        // Even replacing with the very same reference invalidates the old operation.
        var stale = ui.ShowThroughCommand();
        Click(stale, "Convert");
        ui.Pane.SetProject(original, "Fresh same data.gmp16");
        await Until(() => !ui.Pane.IsBusy && !ui.Window.OwnedWindows.Contains(stale));
        await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.Same(original, ui.Current);
        Assert.False(ui.Pane.CanUndo);
        Assert.False(ui.Pane.HasUnsavedChanges);

        var replacement = new HighDepthProject(HighDepthPng.Blank(10, 10), "Replacement");
        var pending = ui.ShowThroughCommand();
        Click(pending, "Convert");
        ui.Pane.SetProject(replacement, "Untagged.gmp16");
        await Until(() => !ui.Pane.IsBusy && !ui.Window.OwnedWindows.Contains(pending));
        await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.Same(replacement, ui.Current);
        Assert.False(ui.Pane.CanUndo);
        Assert.False(Named<Button>(ui.Pane, ActionName).IsEnabled);
    }

    [AvaloniaFact]
    public async Task FailedIccConversionReportsFailureWithoutRelabelingOrAddingHistory()
    {
        using var ui = new Session(new HighDepthProject(PrecisionRgb16IccTests.Source(truncate:2), "Bad ICC"));
        var original = ui.Current;
        var dialog = ui.ShowThroughCommand();
        Click(dialog, "Convert");
        await Until(() => Named<TextBlock>(dialog, "Precision ICC conversion status").Text?
            .StartsWith("Conversion not applied.", StringComparison.Ordinal) == true);
        Assert.Same(original, ui.Current);
        Assert.True(ui.Current[0].Image.HasProfile);
        Click(dialog, "Close");
        await Until(() => !ui.Pane.IsBusy);
        Assert.Same(original, ui.Current);
        Assert.False(ui.Pane.CanUndo);
        Assert.False(ui.Pane.HasUnsavedChanges);
    }

    private static HighDepthProject Fixture()
    {
        var original = new HighDepthProject(PrecisionRgb16IccTests.Source(), "Base")
            .Add(PrecisionRgb16IccTests.Source(rgba:false, key:true), "Hidden");
        var edits = PrecisionTileRaster.Blank(4, 1, 1).Edit();
        edits.Set(1,0,0,0x1235);
        return original.UpdateMask(1, edits.Freeze()).Update(1, original[1] with
        {
            Mask = edits.Freeze(), Visible = false, Clipped = true, Opacity = 30001
        });
    }

    private static T Named<T>(Control parent, string name) where T : Control =>
        Assert.Single(parent.GetLogicalDescendants().OfType<T>(), control => AutomationProperties.GetName(control) == name);

    private static void Click(Window dialog, string content) =>
        Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, content))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task Until(Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready() && timer.Elapsed < TimeSpan.FromSeconds(10))
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(8, TestContext.Current.CancellationToken);
        }
        Assert.True(ready(), "ICC test did not reach the expected editor state.");
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new() { Width = 1400, Height = 900 };
        internal HighDepthPngPane Pane { get; }
        internal HighDepthProject Current => Assert.IsType<HighDepthProject>(Pane.CurrentProject);
        internal Document Raster { get; }
        internal int InitialRasterHistory { get; }

        internal Session(HighDepthProject source)
        {
            Window.Show();
            Raster = Window.FindControl<DocumentView>("View")!.Document;
            InitialRasterHistory = Raster.HI;
            Window.OpenPrecisionTab(source, "Original.gmp16");
            var host = Window.FindControl<ContentControl>("PrecisionTabHost")!;
            Assert.True(host.IsVisible);
            Pane = Assert.IsType<HighDepthPngPane>(host.Content);
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
        }

        internal Window ShowThroughCommand()
        {
            var action = Named<Button>(Pane, ActionName);
            Assert.True(action.IsEnabled);
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return Assert.Single(Window.OwnedWindows, dialog => dialog.Title == ActionName);
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            if (Pane.HasUnsavedChanges || Pane.IsBusy) Pane.SetProject(Current, Pane.DisplayName);
            Window.Close();
        }
    }
}
