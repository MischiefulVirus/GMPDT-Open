// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class SpecialEffectsParityTests
{
    [AvaloniaFact]
    public void WiredMenus_OpenSpecialDialogAndToggleAlphaLock()
    {
        using var session = new Session();
        var window = session.Window;
        var doc = window.FindControl<DocumentView>("View")!.Document;
        int history = doc.HI;

        var effects = window.FindControl<MenuItem>("EffectsMenu")!;
        var meme = Assert.Single(Descendants(effects), item => Equals(item.Header, "Meme Maker"));
        meme.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Click(PumpForDialog(window, "Meme Maker"), "Cancel");
        Assert.Equal(history, doc.HI);

        var menu = window.GetVisualDescendants().OfType<Menu>().First();
        var layers = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "_Layers"));
        var alphaLock = Assert.Single(Descendants(layers), item => Equals(item.Header, "Toggle _Alpha Lock"));
        alphaLock.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(doc.Active.Settings.AlphaLock);
        Assert.Equal(history + 1, doc.HI);
        doc.Undo();

        static IEnumerable<MenuItem> Descendants(MenuItem menu)
        {
            foreach (var child in menu.Items.OfType<MenuItem>())
            {
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }
    }

    // --------------------------------------------------------------- Random Effect

    [AvaloniaFact]
    public void Random_Selects_Only_Ordinary_NonSpecial_Effects()
    {
        var ordinary = MainWindow.RandomEffectChoices();
        Assert.NotEmpty(ordinary);
        Assert.All(ordinary, effect => Assert.Null(effect.Special));
        Assert.All(ordinary, effect => Assert.NotEqual("Random Effect", effect.Name));

        var seen = new HashSet<string>();
        for (int seed = 0; seed < 300; seed++)
        {
            var choice = MainWindow.ChooseRandomEffect(new Random(seed));
            Assert.NotNull(choice);
            Assert.Null(choice.Special);
            Assert.NotEqual("Random Effect", choice.Name);
            Assert.Contains(choice, ordinary);
            seen.Add(choice.Name);
        }
        Assert.True(seen.Count > 1, "random selection should span more than one effect");
    }

    [AvaloniaFact]
    public void Random_Routes_The_Chosen_Effect_Through_The_Existing_Preview()
    {
        using var session = new Session(width: 32, height: 24);
        var document = session.Document;
        Fill(document, unchecked((int)0xFF336699));
        int history = document.HI;
        var baseline = Px.Get(document.Active.Bmp);

        // Pick a deterministic seed whose first draw is a parameterised effect, so the
        // random row must route into ShowEffectPreview with that effect's dialog.
        Effect chosen = null;
        int seed = -1;
        for (int candidate = 0; candidate < 5000 && chosen == null; candidate++)
        {
            var effect = MainWindow.ChooseRandomEffect(new Random(candidate));
            if (effect.Ps.Length > 0 && effect.Run != null) { chosen = effect; seed = candidate; }
        }
        Assert.NotNull(chosen);

        var randomEffect = Fx.Effects.Single(effect => effect.Special == "Random");
        var task = session.Window.TryRunSpecialEffectAsync(randomEffect, new Random(seed));
        var dialog = PumpForDialog(session.Window, chosen.Name);
        Assert.Equal(chosen.Name, dialog.Title);

        Click(dialog, "Cancel");
        PumpUntil(() => task.IsCompleted, "random routing should finish after cancelling the preview");
        Assert.True(task.GetAwaiter().GetResult());

        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
        Assert.Equal(baseline, Px.Get(document.Active.Bmp));
    }

    // --------------------------------------------------------------------- Meme

    [AvaloniaFact]
    public void MemeMaker_Uses_Default_Size_And_Outline_And_Commits_Exact_Captions()
    {
        using var session = new Session(width: 64, height: 48);
        var document = session.Document;
        Fill(document, unchecked((int)0xFF336699));
        int history = document.HI;
        var source = Px.Get(document.Active.Bmp);

        var effect = Fx.Effects.Single(e => e.Special == "Meme");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Meme Maker");

        Assert.Equal(48m, Number(dialog, "Font size").Value ?? -1m);
        Assert.Equal(4m, Number(dialog, "Outline width").Value ?? -1m);
        var top = Text(dialog, "Top caption");
        var bottom = Text(dialog, "Bottom caption");
        Assert.Equal("TOP TEXT", top.Text);
        Assert.Equal("BOTTOM TEXT", bottom.Text);

        top.Text = "Hello";
        bottom.Text = "World";
        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "meme maker should commit");
        Assert.True(task.GetAwaiter().GetResult());

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Meme Maker", document.Hist[document.HI].Name);
        Assert.True(document.Dirty);
        var expected = Fx.AddMemeText(source, document.W, document.H, "Hello", "World", 48, 4);
        Assert.Equal(expected, Px.Get(document.Active.Bmp));
    }

    [AvaloniaFact]
    public void MemeMaker_Rejects_Two_Blank_Captions_Without_Committing()
    {
        using var session = new Session(width: 48, height: 32);
        var document = session.Document;
        Fill(document, unchecked((int)0xFF112233));
        int history = document.HI;

        var effect = Fx.Effects.Single(e => e.Special == "Meme");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Meme Maker");
        Text(dialog, "Top caption").Text = "   ";
        Text(dialog, "Bottom caption").Text = "";
        Click(dialog, "OK");

        var info = PumpForInfo(session.Window, "Enter at least one caption.");
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);

        Click(info, "OK");
        PumpUntil(() => task.IsCompleted, "blank captions should finish after the info dialog");
    }

    [AvaloniaFact]
    public void MemeMaker_Cancel_Leaves_Pixels_History_And_Dirty_Untouched()
    {
        using var session = new Session(width: 48, height: 32);
        var document = session.Document;
        Fill(document, unchecked((int)0xFF445566));
        int history = document.HI;
        var baseline = Px.Get(document.Active.Bmp);

        var effect = Fx.Effects.Single(e => e.Special == "Meme");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Meme Maker");
        Text(dialog, "Top caption").Text = "Should not apply";
        Click(dialog, "Cancel");
        PumpUntil(() => task.IsCompleted, "meme cancel should finish");

        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
        Assert.Equal(baseline, Px.Get(document.Active.Bmp));
    }

    [AvaloniaFact]
    public void MemeMaker_Honours_AlphaLock()
    {
        using var session = new Session(width: 48, height: 32);
        var document = session.Document;
        // Fully transparent source: the alpha lock must keep every pixel transparent
        // even though the caption render produces opaque text pixels.
        Fill(document, unchecked((int)0x00336699));
        document.Active.Settings = document.Active.Settings with { AlphaLock = true };

        var effect = Fx.Effects.Single(e => e.Special == "Meme");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Meme Maker");
        Text(dialog, "Top caption").Text = "LOCKED";
        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "alpha-locked meme should commit");

        var pixels = Px.Get(document.Active.Bmp);
        Assert.All(pixels, pixel => Assert.Equal(0, (pixel >> 24) & 255));
    }

    // ---------------------------------------------------------------- Paste Alpha

    [AvaloniaFact]
    public void PasteAlpha_Uses_Centered_Offsets_And_Copies_Clipboard_Alpha()
    {
        using var session = new Session(width: 10, height: 6);
        var document = session.Document;
        Fill(document, unchecked((int)0xFFFFFFFF));
        int history = document.HI;

        var clipboard = new int[4 * 2];
        Array.Fill(clipboard, unchecked((int)0x80000000)); // alpha 128, black
        session.Window.ClipboardOverride = new FakeImageClipboard { Image = new ClipboardImage(4, 2, clipboard) };

        var effect = Fx.Effects.Single(e => e.Special == "PasteAlpha");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Paste Alpha");

        // Windows centers with integer division: (10-4)/2 = 3, (6-2)/2 = 2.
        Assert.Equal(3m, Number(dialog, "Offset X").Value ?? -1m);
        Assert.Equal(2m, Number(dialog, "Offset Y").Value ?? -1m);
        Assert.True(Check(dialog, "Stretch to canvas").IsChecked == false);
        Assert.True(Check(dialog, "Invert alpha").IsChecked == false);

        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "paste alpha should commit");
        Assert.True(task.GetAwaiter().GetResult());

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Paste Alpha", document.Hist[document.HI].Name);
        var pixels = Px.Get(document.Active.Bmp);
        Assert.Equal(128, (pixels[2 * 10 + 3] >> 24) & 255); // top-left of the region
        Assert.Equal(128, (pixels[3 * 10 + 6] >> 24) & 255); // bottom-right of the region
        Assert.Equal(255, (pixels[2 * 10 + 2] >> 24) & 255); // just left of the region
        Assert.Equal(255, (pixels[4 * 10 + 3] >> 24) & 255); // just below the region
        Assert.Equal(0xFFFFFF, pixels[2 * 10 + 3] & 0xFFFFFF); // colour is preserved
    }

    [AvaloniaFact]
    public void PasteAlpha_Invert_Flips_The_Clipboard_Alpha()
    {
        using var session = new Session(width: 4, height: 2);
        var document = session.Document;
        Fill(document, unchecked((int)0xFFFFFFFF));

        var clipboard = new int[4 * 2];
        Array.Fill(clipboard, unchecked((int)0x80000000)); // alpha 128
        session.Window.ClipboardOverride = new FakeImageClipboard { Image = new ClipboardImage(4, 2, clipboard) };

        var effect = Fx.Effects.Single(e => e.Special == "PasteAlpha");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Paste Alpha");
        Check(dialog, "Invert alpha").IsChecked = true;
        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "inverted paste alpha should commit");

        var pixels = Px.Get(document.Active.Bmp);
        Assert.All(pixels, pixel => Assert.Equal(127, (pixel >> 24) & 255));
    }

    [AvaloniaFact]
    public void PasteAlpha_Stretch_Resizes_Clipboard_Across_The_Whole_Canvas()
    {
        using var session = new Session(width: 5, height: 4);
        var document = session.Document;
        Fill(document, unchecked((int)0xFFFFFFFF));

        session.Window.ClipboardOverride = new FakeImageClipboard
        {
            Image = new ClipboardImage(1, 1, new[] { unchecked((int)0x6400FF00) }), // alpha 100
        };

        var effect = Fx.Effects.Single(e => e.Special == "PasteAlpha");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Paste Alpha");
        Check(dialog, "Stretch to canvas").IsChecked = true;
        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "stretched paste alpha should commit");

        var pixels = Px.Get(document.Active.Bmp);
        Assert.All(pixels, pixel => Assert.Equal(100, (pixel >> 24) & 255));
    }

    [AvaloniaFact]
    public void PasteAlpha_Without_A_Clipboard_Image_Changes_Nothing()
    {
        using var session = new Session();
        var document = session.Document;
        Fill(document, unchecked((int)0xFF778899));
        int history = document.HI;
        session.Window.ClipboardOverride = new FakeImageClipboard { Image = null };

        var effect = Fx.Effects.Single(e => e.Special == "PasteAlpha");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var info = PumpForInfo(session.Window, "Copy an image to the clipboard first.");
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);

        Click(info, "OK");
        PumpUntil(() => task.IsCompleted, "missing clipboard should finish after the info dialog");
    }

    [AvaloniaFact]
    public void PasteAlpha_Clips_Through_The_Active_Selection()
    {
        using var session = new Session(width: 10, height: 4);
        var document = session.Document;
        Fill(document, unchecked((int)0xFFFFFFFF));
        SelectLeftHalf(document);
        int history = document.HI;

        // Full-canvas clipboard at zero offset so only the selection decides coverage.
        var clipboard = new int[10 * 4];
        Array.Fill(clipboard, unchecked((int)0x32000000)); // alpha 50
        session.Window.ClipboardOverride = new FakeImageClipboard { Image = new ClipboardImage(10, 4, clipboard) };

        var effect = Fx.Effects.Single(e => e.Special == "PasteAlpha");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Paste Alpha");
        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "clipped paste alpha should commit");

        Assert.Equal(history + 1, document.HI);
        var pixels = Px.Get(document.Active.Bmp);
        Assert.Equal(50, (pixels[0] >> 24) & 255);  // inside the selection
        Assert.Equal(50, (pixels[3 * 10 + 4] >> 24) & 255);
        Assert.Equal(255, (pixels[5] >> 24) & 255); // outside the selection is untouched
        Assert.Equal(255, (pixels[3 * 10 + 9] >> 24) & 255);
    }

    // ----------------------------------------------------------------- Apply Mask

    [AvaloniaFact]
    public void ApplyMask_Defaults_To_Layer_Luminance_With_Threshold_128_And_Softness_0()
    {
        using var session = new Session(width: 4, height: 2);
        var document = session.Document;
        Px.Set(document.Active.Bmp, new[]
        {
            unchecked((int)0xFF000000), unchecked((int)0xFFFFFFFF),
            unchecked((int)0xFF000000), unchecked((int)0xFFFFFFFF),
            unchecked((int)0xFF000000), unchecked((int)0xFFFFFFFF),
            unchecked((int)0xFF000000), unchecked((int)0xFFFFFFFF),
        });
        document.Commit("Pattern");
        document.MarkSaved();
        Assert.Null(document.Mask);
        int history = document.HI;

        var effect = Fx.Effects.Single(e => e.Special == "ApplyMask");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Apply Mask");

        var source = Combo(dialog, "Mask source");
        Assert.Equal(new[] { "Active selection", "Layer luminance", "Layer alpha" }, source.Items.Cast<string>());
        Assert.Equal(1, source.SelectedIndex); // no selection -> luminance
        Assert.Equal(128m, Number(dialog, "Threshold").Value ?? -1m);
        Assert.Equal(0m, Number(dialog, "Softness").Value ?? -1m);
        Assert.True(Check(dialog, "Invert mask").IsChecked == false);

        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "apply mask should commit");
        Assert.True(task.GetAwaiter().GetResult());

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Apply Mask", document.Hist[document.HI].Name);
        var pixels = Px.Get(document.Active.Bmp);
        Assert.Equal(0, (pixels[0] >> 24) & 255);   // black luminance below threshold
        Assert.Equal(255, (pixels[1] >> 24) & 255); // white luminance at/above threshold
    }

    [AvaloniaFact]
    public void ApplyMask_Defaults_To_Active_Selection_When_A_Selection_Exists()
    {
        using var session = new Session(width: 6, height: 2);
        var document = session.Document;
        Fill(document, unchecked((int)0xFF808080));
        SelectLeftHalf(document);
        int history = document.HI;

        var effect = Fx.Effects.Single(e => e.Special == "ApplyMask");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Apply Mask");
        Assert.Equal(0, Combo(dialog, "Mask source").SelectedIndex);

        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "selection mask should commit");
        Assert.Equal(history + 1, document.HI);

        var pixels = Px.Get(document.Active.Bmp);
        Assert.Equal(255, (pixels[0] >> 24) & 255); // selected side keeps alpha
        Assert.Equal(0, (pixels[5] >> 24) & 255);   // unselected side becomes transparent
    }

    [AvaloniaFact]
    public void ApplyMask_Layer_Alpha_Source_Uses_The_Current_Alpha_Channel()
    {
        using var session = new Session(width: 2, height: 1);
        var document = session.Document;
        Px.Set(document.Active.Bmp, new[] { unchecked((int)0x40FF0000), unchecked((int)0xE000FF00) });
        document.Commit("Alpha");
        document.MarkSaved();
        int history = document.HI;

        var effect = Fx.Effects.Single(e => e.Special == "ApplyMask");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Apply Mask");
        Combo(dialog, "Mask source").SelectedIndex = 2; // Layer alpha
        Click(dialog, "OK");
        PumpUntil(() => task.IsCompleted, "alpha mask should commit");
        Assert.Equal(history + 1, document.HI);

        var pixels = Px.Get(document.Active.Bmp);
        Assert.Equal(0, (pixels[0] >> 24) & 255);   // alpha 64 below threshold -> cleared
        Assert.Equal(224, (pixels[1] >> 24) & 255); // alpha 224 at/above threshold -> kept
    }

    [AvaloniaFact]
    public void ApplyMask_Active_Selection_Source_Without_A_Selection_Reports_An_Error()
    {
        using var session = new Session();
        var document = session.Document;
        Fill(document, unchecked((int)0xFF445566));
        Assert.Null(document.Mask);
        int history = document.HI;

        var effect = Fx.Effects.Single(e => e.Special == "ApplyMask");
        var task = session.Window.TryRunSpecialEffectAsync(effect, new Random(0));
        var dialog = PumpForDialog(session.Window, "Apply Mask");
        Combo(dialog, "Mask source").SelectedIndex = 0; // Active selection, but there is none
        Click(dialog, "OK");

        var info = PumpForInfo(session.Window, "Create a selection or choose another mask source.");
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);

        Click(info, "OK");
        PumpUntil(() => task.IsCompleted, "selection error should finish after the info dialog");
    }

    // ---------------------------------------------------------------- infrastructure

    private sealed class FakeImageClipboard : IImageClipboard
    {
        public ClipboardImage Image;
        public Task<ClipboardImage> ReadImageAsync() => Task.FromResult(Image);
        public Task WritePngAsync(byte[] png) => Task.CompletedTask;
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; }
        internal DocumentView View { get; }
        internal Document Document => View.Document;

        internal Session(int width = 8, int height = 8)
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
            View = Window.FindControl<DocumentView>("View")!;
            Execute(Window, "new_image", new { width, height, transparent = false });
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            int count = Execute(Window, "get_state").GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    private static void Fill(Document document, int argb)
    {
        var pixels = new int[document.W * document.H];
        Array.Fill(pixels, argb);
        Px.Set(document.Active.Bmp, pixels);
        document.Commit("Fill");
        document.MarkSaved();
    }

    private static void SelectLeftHalf(Document document)
    {
        var mask = new byte[document.W * document.H];
        for (int y = 0; y < document.H; y++)
            for (int x = 0; x < document.W / 2; x++)
                mask[y * document.W + x] = 255;
        document.Mask = mask;
        document.Commit("Select", pixels: false, selectionOnly: true);
        document.MarkSaved();
    }

    private static NumericUpDown Number(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<NumericUpDown>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static TextBox Text(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static ComboBox Combo(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<ComboBox>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static CheckBox Check(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<CheckBox>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static void Click(Window dialog, string label)
    {
        dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static Window PumpForDialog(MainWindow window, string title)
    {
        Window found = null;
        PumpUntil(() =>
        {
            found = window.OwnedWindows.FirstOrDefault(candidate => candidate.Title == title);
            return found != null;
        }, $"dialog '{title}' should open");
        return found;
    }

    private static Window PumpForInfo(MainWindow window, string message)
    {
        Window found = null;
        PumpUntil(() =>
        {
            found = window.OwnedWindows.FirstOrDefault(candidate =>
                candidate.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == message));
            return found != null;
        }, $"info dialog '{message}' should open");
        return found;
    }

    private static void PumpUntil(Func<bool> condition, string message, int timeoutMilliseconds = 8000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), message);
    }

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));
}
