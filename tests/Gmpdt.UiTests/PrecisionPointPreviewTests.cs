// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionPointPreviewTests
{
    private const ushort Ink = 4661;

    [AvaloniaFact]
    public async Task ActualDialogPreviewUsesCurrentSelectionAndCancelLeavesCanvasAndHistoryUntouched()
    {
        var window = new HighDepthPngWindow { Width = 1100, Height = 900 };
        window.Show();
        try
        {
            var filled = new HighDepthPng.PaintStroke(HighDepthPng.Blank(60, 50), (Ink, 25700, 51230), 65535, 128, false);
            filled.DrawSegment(30, 25, 30, 25);
            var pane = window.Pane;
            window.SetImage(filled.Image, "Preview selection");
            var original = pane.CurrentProject;
            var editorImage = Named<Image>(pane, "PNG inspection preview");
            var originalView = editorImage.Source;

            Named<ComboBox>(pane, "16-bit PNG mode").SelectedItem = "Select rectangle";
            Realize(window);
            Drag(window, editorImage, width: 60, height: 50, new Point(10, 10), new Point(30, 33));
            Assert.Equal("Selection active", Named<TextBlock>(pane, "Precision selection status").Text);

            var work = pane.ShowPrecisionPointAdjustmentsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            var image = Named<Image>(dialog, "Precision point adjustment preview");
            var status = Named<TextBlock>(dialog, "Precision point preview status");
            await Until(() => status.Text == "Preview ready · selection applied." && image.Source is WriteableBitmap);
            var draft = Assert.IsType<WriteableBitmap>(image.Source);
            Assert.Equal((byte)((65535 - Ink) >> 8), Red(draft, 18, 20));
            Assert.Equal((byte)(Ink >> 8), Red(draft, 34, 20));
            Assert.Same(original, pane.CurrentProject);
            Assert.Same(originalView, editorImage.Source);
            Assert.False(pane.CanUndo);
            Assert.False(pane.HasUnsavedChanges);
            Assert.True(pane.IsBusy);
            Assert.False(await pane.ConfirmOwnerCloseAsync());

            // Queue one final render then dismiss before allowing its UI continuation.
            Named<ComboBox>(dialog, "Precision point adjustment").SelectedIndex = 2;
            Named<NumericUpDown>(dialog, "Precision adjustment amount").Value = 8;
            Click(dialog, "Cancel");
            await work;
            await Task.Delay(25, TestContext.Current.CancellationToken);
            Assert.Null(image.Source);
            Assert.False(pane.IsBusy);
            Assert.Same(original, pane.CurrentProject);
            Assert.Same(originalView, editorImage.Source);
            Assert.False(pane.CanUndo);
            Assert.False(pane.HasUnsavedChanges);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public async Task LatestDialogValueWinsAndApplyUsesExactUnsampledPixelsNotPreviewBytes()
    {
        var window = new HighDepthPngWindow { Width = 1100, Height = 900 };
        window.Show();
        try
        {
            const int sourceWidth = 401, sourceHeight = 221;
            var blank = HighDepthPng.Blank(sourceWidth, sourceHeight);
            var proxy = blank.CreatePointPreviewProxy();
            Assert.Equal(320, proxy.Width);
            Assert.InRange(proxy.Height, 1, 200);
            const int sampleX = 100, sampleY = 90;
            int visibleX = HighDepthPng.PointPreviewCoordinate(sampleX, sourceWidth, proxy.Width);
            int visibleY = HighDepthPng.PointPreviewCoordinate(sampleY, sourceHeight, proxy.Height);
            var samplePositions = Enumerable.Range(0, proxy.Width)
                .Select(x => HighDepthPng.PointPreviewCoordinate(x, sourceWidth, proxy.Width)).ToHashSet();
            int hiddenX = Enumerable.Range(2, sourceWidth - 2).First(x => !samplePositions.Contains(x));

            var dots = new HighDepthPng.PaintStroke(blank, (Ink, 25700, 51230), 65535, 1, false);
            dots.DrawSegment(visibleX + .5, visibleY + .5, visibleX + .5, visibleY + .5);
            dots.DrawSegment(hiddenX + .5, visibleY + .5, hiddenX + .5, visibleY + .5);
            window.SetImage(dots.Image, "Exact preview");
            var pane = window.Pane;
            var before = Assert.IsType<HighDepthProject>(pane.CurrentProject);

            var work = pane.ShowPrecisionPointAdjustmentsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            var image = Named<Image>(dialog, "Precision point adjustment preview");
            var status = Named<TextBlock>(dialog, "Precision point preview status");
            var picker = Named<ComboBox>(dialog, "Precision point adjustment");
            var amount = Named<NumericUpDown>(dialog, "Precision adjustment amount");
            picker.SelectedIndex = 2; // Exposure, neutral is immediately superseded.
            amount.Value = 8;
            amount.Value = -1;
            await Until(() => status.Text == "Preview ready." && image.Source is WriteableBitmap bitmap
                && Red(bitmap, sampleX, sampleY) == (2331 >> 8));
            Assert.Same(before, pane.CurrentProject);
            Assert.False(pane.CanUndo);

            Click(dialog, "Apply");
            await work;
            Assert.Null(image.Source);
            var result = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.Equal((ushort)2331, result[0].Image.Pixel(visibleX, visibleY).R);
            Assert.Equal((ushort)2331, result[0].Image.Pixel(hiddenX, visibleY).R);
            Assert.Equal(Ink, before[0].Image.Pixel(hiddenX, visibleY).R);
            pane.StepHistory(undoing: true);
            Assert.Same(before, pane.CurrentProject);
            Assert.False(pane.CanUndo);
            Assert.True(pane.CanRedo);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public async Task InFlightStaleFrameIsNeverPublishedAndOnlyLatestPendingRequestRuns()
    {
        var baseImage = HighDepthPng.Blank(1, 1);
        var dot = new HighDepthPng.PaintStroke(baseImage, (Ink, 25700, 51230), 65535, 1, false);
        dot.DrawSegment(.5, .5, .5, .5);
        using var release = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var published = new TaskCompletionSource<PrecisionPointPreviewSession.Frame>(TaskCreationOptions.RunContinuationsAsynchronously);
        int selectionCalls = 0, publications = 0;
        using var preview = new PrecisionPointPreviewSession(dot.Image, linearExposure: false, (_, _) =>
        {
            if (Interlocked.Increment(ref selectionCalls) == 1)
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(8))) throw new InvalidOperationException("Test preview was not released.");
            }
            return ushort.MaxValue;
        }, frame =>
        {
            publications++;
            published.TrySetResult(frame);
        }, err => published.TrySetException(new InvalidOperationException(err)));

        try
        {
            preview.Queue(PrecisionPointOperation.Invert, 0);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
            preview.Queue(PrecisionPointOperation.Exposure, 8);
            preview.Queue(PrecisionPointOperation.Exposure, -1);
            release.Set();
            var latest = await published.Task.WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
            Assert.Equal(2331 >> 8, (latest.Pixels[0] >> 16) & 255);
            Assert.Equal(2, selectionCalls); // Obsolete active render and latest request, not the overwritten pending one.
            Assert.Equal(1, publications);
        }
        finally { release.Set(); }
    }

    private static T Named<T>(Control ancestor, string name) where T : Control =>
        ancestor.GetLogicalDescendants().OfType<T>().Single(c => AutomationProperties.GetName(c) == name);

    private static void Click(Window window, string text) =>
        window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, text))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static byte Red(WriteableBitmap bitmap, int x, int y)
    {
        using var pixels = bitmap.Lock();
        int argb = Marshal.ReadInt32(IntPtr.Add(pixels.Address, y * pixels.RowBytes + x * 4));
        return (byte)(argb >> 16);
    }

    private static async Task Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate())
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(8), "The current preview did not finish.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private static void Drag(Window window, Image surface, int width, int height, Point from, Point to)
    {
        Point At(Point p) => surface.TranslatePoint(
            new Point(p.X * surface.Bounds.Width / width, p.Y * surface.Bounds.Height / height), window)!.Value;
        window.MouseDown(At(from), MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(At(to), RawInputModifiers.LeftMouseButton);
        window.MouseUp(At(to), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Close(HighDepthPngWindow window)
    {
        foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
        window.Close();
    }
}
