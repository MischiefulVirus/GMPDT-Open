using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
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

public class EffectPreviewTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }
        public DocumentView View { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            var state = State(Window);
            int count = state.GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    [AvaloniaFact]
    public void SeaUrchinComicMenuPreviewsCancelsAppliesAndUndoesOnTransparentLayer()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.View.Document;
        document.AddLayer();
        document.MarkSaved();
        Dispatcher.UIThread.RunJobs();

        const string effectName = "Sea-Urchin Emphasis Lines";
        var effects = window.FindControl<MenuItem>("EffectsMenu")!;
        var comic = Assert.Single(effects.Items.OfType<MenuItem>(), item => Equals(item.Header, "Comic"));
        var menuItem = Assert.Single(comic.Items.OfType<MenuItem>(), item => Equals(item.Header, effectName));
        Assert.IsType<Image>(menuItem.Icon);
        Assert.False(Px.Get(EditorIcons.ForEffect(effectName)).SequenceEqual(
            Px.Get(EditorIcons.ForEffect("Spiral Speed Lines"))));
        var effect = Assert.Single(Fx.Effects, item => item.Name == effectName);
        Assert.True(effect.DrawsOnEmptyLayer);
        int history = document.HI;
        var baseline = Px.Get(document.Active.Bmp);
        Assert.All(baseline, pixel => Assert.Equal(0, pixel));

        var dialog = OpenEffect(session, "EffectsMenu", effectName);
        var apply = DialogButton(dialog, "Apply");
        var sliders = dialog.GetVisualDescendants().OfType<Slider>().Where(slider => slider.Name != "EffectComparisonWipe").ToArray();
        Assert.Equal(9, sliders.Length);
        PumpUntil(window, () => apply.IsEnabled);
        sliders[5].Value = 31;
        sliders[8].Value = 4112;
        Assert.False(apply.IsEnabled);
        PumpUntil(window, () => apply.IsEnabled && PreviewStatus(dialog).Text == "Preview ready");

        // Choose an opaque interior sample of an actual ray, not an arbitrary screen
        // coordinate: the stroke geometry includes seeded jitter and AA edges.
        var oracle = SeaUrchinEmphasisLines.RenderOverlay(document.W, document.H,
            SeaUrchinEmphasisLines.Options.Default with { WidthPixels = 31, Seed = 4112 },
            TestContext.Current.CancellationToken);
        int sample = Enumerable.Range(0, oracle.Length).First(index =>
            index / document.W is > 30 and < 90 && index % document.W is > 100 and < 700 &&
            oracle[index] >>> 24 >= 242 && oracle[index + 2 * document.W + 2] >>> 24 >= 242 &&
            oracle[index - 2 * document.W - 2] >>> 24 >= 242);
        float x = sample % document.W + .5f, y = sample / document.W + .5f;
        int previewPixel = CapturePixel(window, session.View, x, y);
        Assert.Equal(baseline, Px.Get(document.Active.Bmp));
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
        DialogButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog));
        Assert.NotEqual(previewPixel, CapturePixel(window, session.View, x, y));
        Assert.Equal(baseline, Px.Get(document.Active.Bmp));
        Assert.Equal(history, document.HI);

        dialog = OpenEffect(session, "EffectsMenu", effectName);
        apply = DialogButton(dialog, "Apply");
        sliders = dialog.GetVisualDescendants().OfType<Slider>().Where(slider => slider.Name != "EffectComparisonWipe").ToArray();
        sliders[5].Value = 31;
        sliders[8].Value = 4112;
        PumpUntil(window, () => apply.IsEnabled && PreviewStatus(dialog).Text == "Preview ready");
        Assert.Equal(previewPixel, CapturePixel(window, session.View, x, y));
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog) && document.HI == history + 1);
        Assert.Equal(effectName, document.Hist[document.HI].Name);
        var committed = Px.Get(document.Active.Bmp);
        Assert.Contains(committed, pixel => pixel >>> 24 >= 242);
        Assert.Equal(oracle.Select(pixel => pixel >>> 24), committed.Select(pixel => pixel >>> 24));
        Assert.Equal(0, committed[(document.H / 2) * document.W + document.W / 2]);
        Assert.True(document.Dirty);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history, document.HI);
        Assert.Equal(baseline, Px.Get(document.Active.Bmp));
    }

    [AvaloniaFact]
    public void RadialChromaticAberrationIsAvailableWithLivePreviewCommitAndUndo()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.View.Document;
        FillHorizontalGradient(document);
        int history = document.HI;
        var baseline = Px.Get(document.Active.Bmp);
        var item = FindEffectItem(window.FindControl<MenuItem>("EffectsMenu")!, "Radial Chromatic Aberration");
        Assert.NotNull(item.Icon);
        var dialog = OpenEffect(session, "EffectsMenu", "Radial Chromatic Aberration");
        var apply = DialogButton(dialog, "Apply");
        var status = PreviewStatus(dialog);
        PumpUntil(window, () => apply.IsEnabled && status.Text == "Preview ready");
        Assert.Equal(history, document.HI);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog) && document.HI == history + 1);
        Assert.Equal("Radial Chromatic Aberration", document.Hist[document.HI].Name);
        Assert.False(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history, document.HI);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));
    }

    [AvaloniaFact]
    public void Parameterized_Effect_Shows_Default_Preview_And_Commits_Only_The_Latest_Result()
    {
        using var session = new Session();
        var window = session.Window;
        var view = session.View;
        var document = view.Document;
        FillHorizontalGradient(document);
        Dispatcher.UIThread.RunJobs();

        int history = document.HI;
        int[] baseline = Px.Get(document.Active.Bmp);
        var samplePoint = (X: 400f, Y: 10f);
        using var baselineFrame = Capture(window);
        int baselinePixel = FramePixel(baselineFrame, view, window, samplePoint.X, samplePoint.Y);

        var dialog = OpenEffect(session, "EffectsMenu", "Vignette");
        var status = PreviewStatus(dialog);
        var apply = DialogButton(dialog, "Apply");
        PumpUntil(window, () => apply.IsEnabled && status.Text == "Preview ready");

        using (var previewFrame = Capture(window))
            Assert.NotEqual(baselinePixel, FramePixel(previewFrame, view, window, samplePoint.X, samplePoint.Y));

        // The overlay must not write pixels, history or the dirty flag.
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));

        int defaultPreviewPixel;
        using (var previewFrame = Capture(window))
            defaultPreviewPixel = FramePixel(previewFrame, view, window, samplePoint.X, samplePoint.Y);

        // Changing a slider invalidates the ready preview immediately and starts debounce.
        var amount = dialog.GetVisualDescendants().OfType<Slider>().First();
        amount.Value = 20;
        Assert.False(apply.IsEnabled);
        Assert.Equal("Rendering preview…", status.Text);

        PumpUntil(window, () => apply.IsEnabled && status.Text == "Preview ready");
        int latestPreviewPixel;
        using (var previewFrame = Capture(window))
            latestPreviewPixel = FramePixel(previewFrame, view, window, samplePoint.X, samplePoint.Y);
        Assert.NotEqual(defaultPreviewPixel, latestPreviewPixel);

        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog) && document.HI == history + 1);

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Vignette", document.Hist[document.HI].Name);
        Assert.True(document.Dirty);

        // The committed pixels come from the latest render (amount 20), never the stale default.
        var vignette = Fx.Effects.First(effect => effect.Name == "Vignette");
        var expected = vignette.Run(baseline, document.W, document.H, new[] { 20.0, 100.0 });
        Assert.True(expected.SequenceEqual(Px.Get(document.Active.Bmp)));

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history, document.HI);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));
    }

    [AvaloniaFact]
    public void Cancelling_The_Parameter_Dialog_Clears_The_Overlay_Without_Any_Document_Edit()
    {
        using var session = new Session();
        var window = session.Window;
        var view = session.View;
        var document = view.Document;
        FillHorizontalGradient(document);
        Dispatcher.UIThread.RunJobs();

        int history = document.HI;
        int[] baseline = Px.Get(document.Active.Bmp);
        using var baselineFrame = Capture(window);
        int baselinePixel = FramePixel(baselineFrame, view, window, 400, 10);

        var dialog = OpenEffect(session, "EffectsMenu", "Vignette");
        var apply = DialogButton(dialog, "Apply");
        PumpUntil(window, () => apply.IsEnabled);
        using (var previewFrame = Capture(window))
            Assert.NotEqual(baselinePixel, FramePixel(previewFrame, view, window, 400, 10));

        DialogButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog));
        // The overlay is cleared by the dialog's completion continuation.
        PumpUntil(window, () => CapturePixel(window, view, 400, 10) == baselinePixel);

        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));
    }

    [AvaloniaFact]
    public void Parameterless_Effect_Applies_In_One_Immediate_Edit_Without_A_Dialog()
    {
        using var session = new Session();
        var window = session.Window;
        var view = session.View;
        var document = view.Document;
        FillHorizontalGradient(document);
        Dispatcher.UIThread.RunJobs();

        int history = document.HI;
        int[] baseline = Px.Get(document.Active.Bmp);

        var item = FindEffectItem(window.FindControl<MenuItem>("AdjustMenu")!, "Invert Colors");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        PumpUntil(window, () => document.HI == history + 1);

        Assert.Empty(window.OwnedWindows);
        Assert.Equal("Invert Colors", document.Hist[document.HI].Name);
        var invert = Fx.Adjust.First(effect => effect.Name == "Invert Colors");
        var expected = invert.Run(baseline, document.W, document.H, Array.Empty<double>());
        Assert.True(expected.SequenceEqual(Px.Get(document.Active.Bmp)));

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history, document.HI);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));
    }

    private static void FillHorizontalGradient(Document document)
    {
        int width = document.W, height = document.H;
        var pixels = new int[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int value = width <= 1 ? 0 : x * 255 / (width - 1);
                pixels[y * width + x] = unchecked((int)(0xFF000000u | (uint)(value << 16) | (uint)(value << 8) | (uint)value));
            }
        Px.Set(document.Active.Bmp, pixels);
        document.Touch();
        document.Commit("Test Gradient", preserveLayerAlpha: false);
        document.MarkSaved();
    }

    private static Window OpenEffect(Session session, string menuName, string effectName)
    {
        var menu = session.Window.FindControl<MenuItem>(menuName)!;
        FindEffectItem(menu, effectName).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        PumpUntil(session.Window, () => session.Window.OwnedWindows.Any(window => window.Title == effectName));
        var dialog = session.Window.OwnedWindows.Single(window => window.Title == effectName);
        dialog.CaptureRenderedFrame().Dispose();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static MenuItem FindEffectItem(MenuItem menu, string name) =>
        Leaves(menu).Single(item => (string)item.Header! == name);

    private static IEnumerable<MenuItem> Leaves(MenuItem menu) =>
        menu.Items.OfType<MenuItem>().SelectMany(item => item.Items.Count == 0 ? new[] { item } : Leaves(item));

    private static TextBlock PreviewStatus(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().First(text =>
            text.Text != null && (text.Text.StartsWith("Preview") || text.Text.StartsWith("Rendering")));

    private static Button DialogButton(Window dialog, string content) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, content));

    private static void PumpUntil(Window window, Func<bool> condition, int timeoutMilliseconds = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Timed out waiting for the effect preview state.");
    }

    private static SKBitmap Capture(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        using var png = new MemoryStream();
        frame.Save(png);
        png.Position = 0;
        return SKBitmap.Decode(png);
    }

    private static int CapturePixel(Window window, DocumentView view, float imageX, float imageY)
    {
        using var frame = Capture(window);
        return FramePixel(frame, view, window, imageX, imageY);
    }

    private static int FramePixel(SKBitmap frame, DocumentView view, Window window, float imageX, float imageY)
    {
        var rect = view.ImageRect;
        var local = new Point(rect.X + imageX * view.Zoom, rect.Y + imageY * view.Zoom);
        var point = view.TranslatePoint(local, window);
        Assert.NotNull(point);
        var color = frame.GetPixel((int)Math.Round(point.Value.X), (int)Math.Round(point.Value.Y));
        return (color.Alpha << 24) | (color.Red << 16) | (color.Green << 8) | color.Blue;
    }

    private static JsonElement State(MainWindow window) => Execute(window, "get_state");

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));
}
