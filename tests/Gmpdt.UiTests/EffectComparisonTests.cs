// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EffectComparisonTests
{
    [AvaloniaFact]
    public void KeyboardComparisonKeepsLatestPreviewAndApplyIsOneUndoEvenWhenBeforeIsVisible()
    {
        using var session = new ComparisonSession();
        using var opened = session.OpenVignette();
        var dialog = opened.Window;
        var original = opened.Original;
        var document = session.View.Document;
        int initialAfter = session.CanvasPixel();
        Assert.NotEqual(session.Before, initialAfter);

        Assert.True(original.Focus());
        dialog.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        dialog.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(original.IsChecked);
        Assert.Equal(session.Before, session.CanvasPixel());

        dialog.GetVisualDescendants().OfType<Slider>().First().Value = 20;
        Assert.False(opened.Apply.IsEnabled);
        WaitUntil(() => opened.Apply.IsEnabled);
        // Late rendering must not overwrite Before, but remains available to Apply.
        Assert.Equal(session.Before, session.CanvasPixel());
        Assert.Contains("Apply uses the effect", opened.Status.Text);
        Assert.Equal(session.History, document.HI);
        Assert.False(document.Dirty);
        Assert.Equal(session.Source, Px.Get(document.Active.Bmp));

        original.IsChecked = false;
        int latestAfter = session.CanvasPixel();
        Assert.NotEqual(session.Before, latestAfter);
        Assert.NotEqual(initialAfter, latestAfter);
        original.IsChecked = true;
        Assert.Equal(session.Before, session.CanvasPixel());

        opened.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(() => document.HI == session.History + 1);
        Assert.Equal(latestAfter, session.CanvasPixel());
        Assert.Equal("Vignette", document.Hist[document.HI].Name);
        Assert.True(document.Dirty);
        Assert.Equal(20, session.Window.RepeatableEffectValues[0]);
        session.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        WaitUntil(() => document.HI == session.History);
        Assert.Equal(session.Source, Px.Get(document.Active.Bmp));
        Assert.Equal(session.Before, session.CanvasPixel());
    }

    [AvaloniaFact]
    public void DraggingWipeShowsBeforeAndAfterOnAPannedCanvasThenAppliesWholeEffect()
    {
        using var session = new ComparisonSession();
        var view = session.View;
        var document = view.Document;
        view.ZoomAt(new Point(view.Bounds.Width * .5, view.Bounds.Height * .5), 1.3);
        view.PanX -= 19;
        view.Refresh();
        var before = session.ComparisonPixels();
        using var opened = session.OpenVignette();
        var wipe = opened.Wipe;
        var after = session.ComparisonPixels();
        Assert.NotEqual(before.Left, after.Left);
        Assert.NotEqual(before.Right, after.Right);
        Assert.Equal("Before/after split", AutomationProperties.GetName(wipe));
        Assert.True(wipe.IsEnabled);
        Assert.Equal(0, wipe.Value);

        var track = wipe.GetVisualDescendants().OfType<Track>().Single();
        var thumb = track.Thumb;
        var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width * .5, thumb.Bounds.Height * .5), opened.Window);
        Assert.NotNull(start);
        var end = new Point(start.Value.X + (track.Bounds.Width - thumb.Bounds.Width) * .5, start.Value.Y);
        opened.Window.MouseDown(start.Value, MouseButton.Left, RawInputModifiers.None);
        opened.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        opened.Window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(wipe.Value, 40, 60);
        Assert.Equal((before.Left, after.Right), session.ComparisonPixels());
        Assert.Equal(session.History, document.HI);
        Assert.Equal(session.Source, Px.Get(document.Active.Bmp));

        Assert.True(wipe.Focus());
        double dragValue = wipe.Value;
        opened.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        opened.Window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(wipe.Value > dragValue);
        wipe.Value = 100;
        Assert.Equal(before, session.ComparisonPixels());
        wipe.Value = 50;

        opened.Original.IsChecked = true;
        Assert.False(wipe.IsEnabled);
        Assert.Equal(before, session.ComparisonPixels());
        opened.Original.IsChecked = false;
        Assert.True(wipe.IsEnabled);
        Assert.Equal(50, wipe.Value);
        Assert.Equal((before.Left, after.Right), session.ComparisonPixels());

        opened.Window.GetVisualDescendants().OfType<Slider>().First(item => item != wipe).Value = 20;
        Assert.False(wipe.IsEnabled);
        Assert.False(opened.Apply.IsEnabled);
        WaitUntil(() => opened.Apply.IsEnabled && wipe.IsEnabled);
        var splitLatest = session.ComparisonPixels();
        Assert.Equal(before.Left, splitLatest.Left);
        Assert.NotEqual(after.Right, splitLatest.Right);

        wipe.Value = 0;
        var latest = session.ComparisonPixels();
        wipe.Value = 50;
        opened.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(() => document.HI == session.History + 1);
        // The viewport preview is sampled at bounded resolution, unlike the full
        // committed raster. Compare displayed channels with a small resampling tolerance.
        var committed = session.ComparisonPixels();
        foreach (int shift in new[] { 0, 8, 16, 24 })
        {
            Assert.InRange(Math.Abs(((latest.Left >>> shift) & 255) - ((committed.Left >>> shift) & 255)), 0, 2);
            Assert.InRange(Math.Abs(((latest.Right >>> shift) & 255) - ((committed.Right >>> shift) & 255)), 0, 2);
        }
        var exact = session.Window.RepeatableEffect.Run(session.Source.ToArray(), document.W, document.H,
            session.Window.RepeatableEffectValues);
        Assert.Equal(exact, Px.Get(document.Active.Bmp));
        Assert.Equal("Vignette", document.Hist[document.HI].Name);
    }

    [AvaloniaFact]
    public void CancellingWhileComparingAndWaitingForNewParametersNeverChangesDocumentOrRepeat()
    {
        using var session = new ComparisonSession();
        using var opened = session.OpenVignette();
        var document = session.View.Document;
        opened.Original.IsChecked = true;
        Assert.Equal(session.Before, session.CanvasPixel());
        opened.Window.GetVisualDescendants().OfType<Slider>().First().Value = 15;
        Assert.False(opened.Apply.IsEnabled);
        opened.Cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(() => !session.Window.OwnedWindows.Contains(opened.Window));
        // Open another effect and await its fresh render through the debounced interval.
        // If the canceled task touched history/pixels/repeat, it would still be visible.
        using (var next = session.OpenVignette())
            next.Cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(() => !session.Window.OwnedWindows.Any());
        Assert.Equal(session.Before, session.CanvasPixel());
        Assert.Equal(session.Source, Px.Get(document.Active.Bmp));
        Assert.Equal(session.History, document.HI);
        Assert.False(document.Dirty);
        Assert.False(session.Window.HasRepeatableEffect);
    }

    private sealed class ComparisonSession : IDisposable
    {
        public MainWindow Window { get; } = new();
        public DocumentView View { get; }
        public int[] Source { get; }
        public int History { get; }
        public int Before { get; }

        public ComparisonSession()
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
            var document = View.Document;
            Source = new int[document.W * document.H];
            for (int y = 0; y < document.H; y++)
                for (int x = 0; x < document.W; x++)
                {
                    int level = x * 255 / (document.W - 1);
                    Source[y * document.W + x] = unchecked((int)0xFF000000) | (level << 16) | (level << 8) | level;
                }
            Px.Set(document.Active.Bmp, Source);
            document.Touch();
            document.Commit("Comparison gradient", preserveLayerAlpha: false);
            document.MarkSaved();
            History = document.HI;
            Before = CanvasPixel();
        }

        public int CanvasPixel()
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = Window.CaptureRenderedFrame();
            using var png = new MemoryStream();
            frame.Save(png);
            png.Position = 0;
            using var bitmap = SKBitmap.Decode(png);
            var rect = View.ImageRect;
            var translated = View.TranslatePoint(new Point(rect.X + 400 * View.Zoom, rect.Y + 10 * View.Zoom), Window);
            Assert.NotNull(translated);
            return unchecked((int)(uint)bitmap.GetPixel((int)Math.Round(translated.Value.X), (int)Math.Round(translated.Value.Y)));
        }

        public (int Left, int Right) ComparisonPixels()
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = Window.CaptureRenderedFrame();
            using var png = new MemoryStream();
            frame.Save(png);
            png.Position = 0;
            using var bitmap = SKBitmap.Decode(png);
            var visible = View.ImageRect.Intersect(new Rect(View.Bounds.Size));
            int Sample(double fraction)
            {
                var local = new Point(visible.X + visible.Width * fraction, visible.Y + visible.Height * .09);
                var translated = View.TranslatePoint(local, Window);
                Assert.NotNull(translated);
                return unchecked((int)(uint)bitmap.GetPixel((int)Math.Round(translated.Value.X), (int)Math.Round(translated.Value.Y)));
            }
            return (Sample(.24), Sample(.76));
        }

        public OpenedEffect OpenVignette()
        {
            var effects = Window.FindControl<MenuItem>("EffectsMenu")!;
            var menuItem = LeafItems(effects).Single(item => Equals(item.Header, "Vignette"));
            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitUntil(() => Window.OwnedWindows.Any(window => window.Title == "Vignette"));
            var window = Window.OwnedWindows.Single(window => window.Title == "Vignette");
            window.CaptureRenderedFrame().Dispose();
            var descendants = window.GetVisualDescendants().ToArray();
            var opened = new OpenedEffect(window,
                descendants.OfType<CheckBox>().Single(item => item.Name == "EffectShowOriginal"),
                descendants.OfType<Slider>().Single(item => item.Name == "EffectComparisonWipe"),
                descendants.OfType<Button>().Single(item => Equals(item.Content, "Apply")),
                descendants.OfType<Button>().Single(item => Equals(item.Content, "Cancel")),
                descendants.OfType<TextBlock>().Single(item => item.Text?.StartsWith("Preview") == true ||
                    item.Text?.StartsWith("Rendering preview") == true));
            WaitUntil(() => opened.Apply.IsEnabled);
            return opened;
        }

        public void Dispose()
        {
            foreach (var owned in Window.OwnedWindows.ToArray()) owned.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            Window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            Window.Close();
        }
    }

    private sealed record OpenedEffect(Window Window, CheckBox Original, Slider Wipe, Button Apply, Button Cancel, TextBlock Status) : IDisposable
    {
        public void Dispose()
        {
            if (Window.IsVisible) Window.Close();
        }
    }

    private static IEnumerable<MenuItem> LeafItems(MenuItem root) => root.Items.OfType<MenuItem>()
        .SelectMany(item => item.Items.Count == 0 ? new[] { item } : LeafItems(item));

    private static void WaitUntil(Func<bool> predicate)
    {
        var elapsed = Stopwatch.StartNew();
        while (!predicate() && elapsed.ElapsedMilliseconds < 8000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(predicate(), "Timed out waiting for the effect dialog.");
    }
}
