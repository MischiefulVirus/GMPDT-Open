// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class DatamoshDragPreviewUiTests
{
    [AvaloniaTheory]
    [InlineData("Datamosh Motion Vectors", "Distance")]
    [InlineData("Gaussian Blur", "Radius")]
    [InlineData("Pixelate", "Cell size")]
    public void Dragging_A_Slider_Shows_Changing_Fast_Frames_And_Apply_Commits_Exact_Pixels(string name, string parameter)
    {
        var editor = new MainWindow();
        editor.Show();
        Dispatcher.UIThread.RunJobs();
        using (editor.CaptureRenderedFrame()) { }

        try
        {
            var view = editor.FindControl<DocumentView>("View")!;
            view.Fit();
            var document = view.Document;
            Assert.True(Math.Max(document.W, document.H) > 480);
            int[] original = CreateColorField(document.W, document.H);
            Px.Set(document.Active.Bmp, original);
            document.Touch();
            document.Commit("Test source", preserveLayerAlpha: false);
            document.MarkSaved();
            int history = document.HI;

            var effect = Assert.Single(Fx.Effects, candidate => candidate.Name == name);
            int parameterIndex = Array.FindIndex(effect.Ps, candidate => candidate.Name == parameter);
            Assert.True(parameterIndex >= 0, $"{name} must have a {parameter} slider.");
            var menu = editor.FindControl<MenuItem>("EffectsMenu")!;
            var command = Assert.Single(Leaves(menu), item => Equals(item.Header, name));
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitFor(() => editor.OwnedWindows.Any(candidate => candidate.Title == name), $"opening the {name} dialog");
            var dialog = Assert.Single(editor.OwnedWindows, candidate => candidate.Title == name);
            using (dialog.CaptureRenderedFrame()) { }
            var apply = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), item => Equals(item.Content, "Apply"));
            var status = dialog.GetVisualDescendants().OfType<TextBlock>().First(item =>
                item.Text?.StartsWith("Rendering preview", StringComparison.Ordinal) == true ||
                item.Text?.StartsWith("Fast preview", StringComparison.Ordinal) == true || item.Text == "Preview ready");
            WaitFor(() => apply.IsEnabled && status.Text == "Preview ready", "the default exact preview");
            int initialFrame = CanvasPreviewFingerprint(view);

            var sliders = dialog.GetVisualDescendants().OfType<Slider>()
                .Where(control => control.Name != "EffectComparisonWipe").ToArray();
            Assert.Equal(effect.Ps.Length, sliders.Length);
            var slider = sliders[parameterIndex];
            double initial = slider.Value;
            var track = Assert.Single(slider.GetVisualDescendants().OfType<Track>());
            var thumb = track.Thumb!;
            var center = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), dialog);
            Assert.NotNull(center);
            Point start = center.Value;
            double trackLength = track.Bounds.Width - thumb.Bounds.Width;
            Assert.True(trackLength > 40);
            Point end = start;

            dialog.MouseDown(start, MouseButton.Left);
            var updatedFrames = new HashSet<int>();
            var dragTime = Stopwatch.StartNew();
            // Keep a real thumb drag active longer than the settle period. Fingerprint
            // the view's actual rendered overlay so an old exact frame relabeled "Fast"
            // cannot satisfy the test. Keep sending input until two changing frames land.
            for (int move = 1; move <= 100; move++)
            {
                end = new Point(start.X + trackLength * (1 + move % 12) / 24, start.Y);
                dialog.MouseMove(end, RawInputModifiers.LeftMouseButton);
                var pause = Stopwatch.StartNew();
                do
                {
                    Dispatcher.UIThread.RunJobs();
                    if (status.Text?.StartsWith("Fast preview", StringComparison.Ordinal) == true)
                    {
                        Assert.False(apply.IsEnabled);
                        int frame = CanvasPreviewFingerprint(view);
                        if (frame != initialFrame) updatedFrames.Add(frame);
                    }
                    Thread.Sleep(5);
                } while (pause.ElapsedMilliseconds < 30);
                if (dragTime.ElapsedMilliseconds >= 320 && updatedFrames.Count >= 2) break;
            }
            Assert.True(slider.Value > initial);
            Assert.True(updatedFrames.Count >= 2, "The canvas preview should actually change during the drag.");
            Assert.False(apply.IsEnabled);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.Equal(original, Px.Get(document.Active.Bmp));

            dialog.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            double[] latest = sliders.Select((control, index) =>
                effect.Ps[index].Int ? Math.Round(control.Value) : control.Value).ToArray();
            Assert.True(latest[parameterIndex] > initial);
            WaitFor(() => status.Text == "Preview ready" && apply.IsEnabled, "the new full-resolution preview");
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);

            var expected = effect.Run((int[])original.Clone(), document.W, document.H, latest);
            Assert.False(expected.SequenceEqual(original), $"The test source must show {name} at the accepted value.");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitFor(() => !editor.OwnedWindows.Contains(dialog) && document.HI == history + 1, "the accepted full-resolution edit");
            Assert.True(expected.SequenceEqual(Px.Get(document.Active.Bmp)), "Apply must not commit resized proxy pixels.");
            Assert.Equal(name, document.Hist[document.HI].Name);
            Assert.Equal(latest, editor.RepeatableEffectValues);
        }
        finally
        {
            foreach (var dialog in editor.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (editor.IsVisible)
            {
                editor.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
                editor.Close();
            }
        }
    }

    private static int CanvasPreviewFingerprint(DocumentView view)
    {
        // The same pixel buffer DocumentView.Render composites into the visible canvas.
        var field = typeof(DocumentView).GetField("editSurface", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var surface = Assert.IsType<WriteableBitmap>(field.GetValue(view));
        using var frame = surface.Lock();
        var hash = new HashCode();
        for (int y = 1; y < 8; y++)
        for (int x = 1; x < 8; x++)
        {
            int row = frame.Size.Height * y / 8, column = frame.Size.Width * x / 8;
            hash.Add(Marshal.ReadInt32(frame.Address, row * frame.RowBytes + column * sizeof(int)));
        }
        return hash.ToHashCode();
    }

    private static int[] CreateColorField(int width, int height)
    {
        var result = new int[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            // Coarse color transitions survive larger blur radii, and fine variation
            // makes both pixelation and displacement observable at multiple settings.
            int r = 8 + (x / 75 + y / 49) % 4 * 60 + ((x * 11 + y * 5) & 31);
            int g = 10 + (x / 83 + y / 45 * 3) % 4 * 55 + ((x + y * 13) & 31);
            int b = 25 + (x / 70 + y / 78 * 5) % 4 * 43 + ((x ^ y * 3) & 47);
            result[y * width + x] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
        }
        return result;
    }

    private static IEnumerable<MenuItem> Leaves(MenuItem root) => root.Items.OfType<MenuItem>()
        .SelectMany(item => item.Items.Count == 0 ? new[] { item } : Leaves(item));

    private static void WaitFor(Func<bool> condition, string step)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(10))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), $"Timed out waiting for {step}.");
    }
}
