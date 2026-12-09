using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Mirrors the WinForms "Repeat Last Effect" (Ctrl+F) contract: the last successfully
/// committed regular effect and its exact accepted values are retained, cancelled or
/// failed previews never replace them, palette colour slots resolve on use, and a repeat
/// is a single undoable edit.
/// </summary>
public class EffectRepeatParityTests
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
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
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
    public void Repeat_Reuses_The_Committed_Changed_Values_As_One_Undo()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.View.Document;
        FillHorizontalGradient(document);

        int history = document.HI;
        ApplyVignetteChanged(session, 20);

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Vignette", document.Hist[document.HI].Name);
        Assert.Equal("Vignette", window.RepeatableEffect?.Name);
        Assert.Equal(new double[] { 20, 100 }, window.RepeatableEffectValues);

        int[] afterFirst = Px.Get(document.Active.Bmp);

        Complete(window, window.RepeatLastEffectAsync());

        Assert.Equal(history + 2, document.HI);
        Assert.Equal("Vignette", document.Hist[document.HI].Name);
        var vignette = Fx.Effects.First(effect => effect.Name == "Vignette");
        var expected = vignette.Run(afterFirst, document.W, document.H, new double[] { 20, 100 });
        Assert.True(expected.SequenceEqual(Px.Get(document.Active.Bmp)),
            "Repeat must re-run the committed values (20/100), not the effect defaults (70/100).");
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history + 1, document.HI);
        Assert.True(afterFirst.SequenceEqual(Px.Get(document.Active.Bmp)));
    }

    [AvaloniaFact]
    public void Cancelled_Preview_Does_Not_Replace_The_Last_Committed_Effect()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.View.Document;
        FillHorizontalGradient(document);

        ApplyVignetteChanged(session, 20);
        int history = document.HI;
        int[] afterFirst = Px.Get(document.Active.Bmp);

        // Open a second effect, let its live preview render, then cancel.
        var dialog = OpenEffect(session, "EffectsMenu", "Film Grain");
        PumpUntil(window, () => DialogButton(dialog, "Apply").IsEnabled);
        DialogButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog));

        Assert.Equal(history, document.HI);
        Assert.Equal("Vignette", window.RepeatableEffect?.Name);
        Assert.Equal(new double[] { 20, 100 }, window.RepeatableEffectValues);

        Complete(window, window.RepeatLastEffectAsync());

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Vignette", document.Hist[document.HI].Name);
        var vignette = Fx.Effects.First(effect => effect.Name == "Vignette");
        var expected = vignette.Run(afterFirst, document.W, document.H, new double[] { 20, 100 });
        Assert.True(expected.SequenceEqual(Px.Get(document.Active.Bmp)));
    }

    [AvaloniaFact]
    public void Defaults_Resolve_ColorSlot_To_Live_Palette_And_Repeat_Is_One_Undo()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.View.Document;
        FillHorizontalGradient(document);

        var effect = Fx.Effects.First(candidate => candidate.Name == "Change Drawing Color");
        int primaryArgb = unchecked((int)window.PrimaryArgb);
        Assert.NotEqual(effect.Ps[0].Def, (double)primaryArgb);

        int history = document.HI;
        int[] baseline = Px.Get(document.Active.Bmp);

        // A parameterized preview seeds its ColorSlot field from the live primary colour.
        var dialog = OpenEffect(session, "EffectsMenu", "Change Drawing Color");
        PumpUntil(window, () => DialogButton(dialog, "Apply").IsEnabled);
        var hex = dialog.GetVisualDescendants().OfType<TextBox>().First(box => box.Text?.StartsWith("#") == true);
        var primary = System.Drawing.Color.FromArgb(primaryArgb);
        Assert.Equal($"#{primary.A:X2}{primary.R:X2}{primary.G:X2}{primary.B:X2}", hex.Text);
        DialogButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog));
        Assert.Equal(history, document.HI);

        // Quick/default apply uses the same resolution and commits exactly once.
        Complete(window, window.ApplyEffectDefaultsAsync(effect));

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Change Drawing Color", document.Hist[document.HI].Name);
        var expectedDefault = effect.Run(baseline, document.W, document.H, new double[] { primaryArgb });
        Assert.True(expectedDefault.SequenceEqual(Px.Get(document.Active.Bmp)),
            "ColorSlot defaults must resolve to the current primary ARGB.");
        Assert.Equal(new double[] { primaryArgb }, window.RepeatableEffectValues);

        int[] afterDefault = Px.Get(document.Active.Bmp);

        Complete(window, window.RepeatLastEffectAsync());

        Assert.Equal(history + 2, document.HI);
        var expectedRepeat = effect.Run(afterDefault, document.W, document.H, new double[] { primaryArgb });
        Assert.True(expectedRepeat.SequenceEqual(Px.Get(document.Active.Bmp)));

        // Each command is a single undo step.
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history + 1, document.HI);
        Assert.True(afterDefault.SequenceEqual(Px.Get(document.Active.Bmp)));

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history, document.HI);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Active.Bmp)));
    }

    private static void ApplyVignetteChanged(Session session, int amount)
    {
        var window = session.Window;
        var document = session.View.Document;
        int history = document.HI;

        var dialog = OpenEffect(session, "EffectsMenu", "Vignette");
        var apply = DialogButton(dialog, "Apply");
        PumpUntil(window, () => apply.IsEnabled && PreviewStatus(dialog).Text == "Preview ready");

        var slider = dialog.GetVisualDescendants().OfType<Slider>().First();
        slider.Value = amount;
        PumpUntil(window, () => apply.IsEnabled && PreviewStatus(dialog).Text == "Preview ready");

        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog) && document.HI == history + 1);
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
        Assert.True(condition(), "Timed out waiting for the effect repeat state.");
    }

    /// <summary>Drives a dispatcher-bound effect task to completion on the headless UI thread.</summary>
    private static void Complete(Window window, Task task)
    {
        PumpUntil(window, () => task.IsCompleted);
        task.GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
    }

    private static JsonElement State(MainWindow window) => Execute(window, "get_state");

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));
}
