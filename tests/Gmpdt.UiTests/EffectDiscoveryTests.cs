// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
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

public sealed class EffectDiscoveryTests
{
    [Fact]
    public void Catalog_supports_nested_categories_and_case_insensitive_multiword_queries()
    {
        var catalog = EffectDiscovery.Catalog();
        Assert.Equal(catalog.Length, catalog.Select(item => item.Id).Distinct(EffectDiscovery.Ids).Count());
        Assert.Contains("Glitch", EffectDiscovery.Categories(catalog));
        Assert.Contains("Glitch/Compression", EffectDiscovery.Categories(catalog));
        var found = EffectDiscovery.Filter(catalog, "glitch   DCT", "Glitch",
            false, new(EffectDiscovery.Ids));
        var effect = Assert.Single(found, item => item.Name == "JPEG DCT Damage");
        Assert.Equal("Glitch/Compression", effect.Category);
        Assert.True(effect.HasPreview);
        var only = EffectDiscovery.Filter(catalog, "invert", "Adjustments", false, new(EffectDiscovery.Ids));
        Assert.Equal("Invert Colors", Assert.Single(only).Name);
        Assert.Contains(catalog, item => item.Id == EffectDiscovery.CustomFilterId && item.HasPreview);
    }

    [AvaloniaFact]
    public void Favorites_persist_by_id_and_an_unavailable_plugin_is_not_offered()
    {
        using var session = new Session();
        const string stale = "plugin:example.disabled/blur";
        EffectFavoritesStore.Write(session.Window.EffectFavoritesPath,
            new HashSet<string>(EffectDiscovery.Ids) { "effect:Vignette", stale });

        var finder = OpenFinder(session.Window);
        var favorites = Named<CheckBox>(finder, null, item => Equals(item.Content, "Favorites only"));
        favorites.IsChecked = true;
        Pump(session.Window, () => Named<ListBox>(finder, "Effect results").ItemCount == 1);
        var rows = Named<ListBox>(finder, "Effect results");
        Assert.Equal("Vignette", Assert.IsType<EffectDiscoveryEntry>(rows.SelectedItem).Name);
        Assert.Contains("1 saved favorite is currently unavailable",
            Named<TextBlock>(finder, "Effect result count").Text!);

        favorites.IsChecked = false;
        var category = Named<ComboBox>(finder, "Effect category");
        category.SelectedItem = "Adjustments";
        var search = Named<TextBox>(finder, "Search effects");
        search.Text = "Invert";
        Pump(session.Window, () => rows.ItemCount == 1 &&
            rows.SelectedItem is EffectDiscoveryEntry { Name: "Invert Colors" });
        var star = Named<Button>(finder, "Toggle favorite effect");
        Assert.Equal("Add Favorite", star.Content);
        star.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var saved = EffectFavoritesStore.Read(session.Window.EffectFavoritesPath);
        Assert.Contains(stale, saved);
        Assert.Contains("adjustment:Invert Colors", saved);

        finder.Close();
        Pump(session.Window, () => !session.Window.OwnedWindows.Contains(finder));
        finder = OpenFinder(session.Window);
        Named<CheckBox>(finder, null, item => Equals(item.Content, "Favorites only")).IsChecked = true;
        var favoritesAgain = Named<ListBox>(finder, "Effect results");
        Pump(session.Window, () => favoritesAgain.ItemCount == 2);
        Assert.Equal(new[] { "Invert Colors", "Vignette" },
            favoritesAgain.Items.OfType<EffectDiscoveryEntry>().Select(item => item.Name));
        finder.Close();
    }

    [AvaloniaFact]
    public void Finder_keyboard_preview_is_real_and_cancel_or_apply_use_the_shared_pipeline()
    {
        using var session = new Session();
        var window = session.Window;
        var view = session.View;
        var document = view.Document!;
        int[] original = Enumerable.Repeat(unchecked((int)0xFF2455AB), document.W * document.H).ToArray();
        Px.Set(document.Active.Bmp, original);
        document.Touch();
        document.Commit("Color fixture", preserveLayerAlpha: false);
        document.MarkSaved();
        int revision = document.HI;
        int baseline = CanvasCenter(window, view);

        var finder = OpenFinder(window);
        var search = Named<TextBox>(finder, "Search effects");
        search.Text = "shadow";
        var results = Named<ListBox>(finder, "Effect results");
        Pump(window, () => results.ItemCount >= 2 && results.SelectedIndex == 0);
        search.Focus();
        finder.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Pump(window, () => results.SelectedIndex == 1);
        finder.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Pump(window, () => results.SelectedIndex == 0);
        finder.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Pump(window, () => !window.OwnedWindows.Contains(finder));
        Assert.Equal(revision, document.HI);

        var preview = OpenInvertWithKeyboard(window);
        var apply = Named<Button>(preview, null, item => Equals(item.Content, "Apply"));
        Pump(window, () => apply.IsEnabled && CanvasCenter(window, view) != baseline);
        Assert.Equal(original, Px.Get(document.Active.Bmp));
        Assert.Equal(revision, document.HI);
        Assert.False(document.Dirty);
        var cancel = Named<Button>(preview, null, item => Equals(item.Content, "Cancel"));
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window, () => window.OwnedWindows.Count == 0 && CanvasCenter(window, view) == baseline);
        Assert.Equal(revision, document.HI);

        preview = OpenInvertWithKeyboard(window);
        apply = Named<Button>(preview, null, item => Equals(item.Content, "Apply"));
        Pump(window, () => apply.IsEnabled);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window, () => window.OwnedWindows.Count == 0 && document.HI == revision + 1);
        Assert.Equal("Invert Colors", document.Hist[document.HI].Name);
        Assert.Equal(unchecked((int)0xFFDBAA54), document.Active.Bmp.GetPixel(5, 5).ToArgb());
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Pump(window, () => document.HI == revision);
        Assert.Equal(original, Px.Get(document.Active.Bmp));
    }

    [Fact]
    public void Recent_store_moves_duplicates_to_front_and_keeps_a_bounded_stable_order()
    {
        var previous = Enumerable.Range(0, EffectRecentsStore.MaxEntries).Select(i => $"effect:Test {i}").ToArray();
        var promoted = EffectRecentsStore.Promote("EFFECT:TEST 6", previous);
        Assert.Equal(EffectRecentsStore.MaxEntries, promoted.Length);
        Assert.Equal("EFFECT:TEST 6", promoted[0]);
        Assert.DoesNotContain("effect:Test 6", promoted);
        var overflow = EffectRecentsStore.Promote("effect:Extra", promoted);
        Assert.Equal("effect:Extra", overflow[0]);
        Assert.Equal("EFFECT:TEST 6", overflow[1]);
        Assert.DoesNotContain(previous[^1], overflow);
    }

    [AvaloniaFact]
    public void Recent_only_contains_successful_applications_and_reopens_fresh_defaults()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.View.Document!;
        var invert = OpenInvertWithKeyboard(window);
        var cancel = Named<Button>(invert, null, item => Equals(item.Content, "Cancel"));
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window, () => window.OwnedWindows.Count == 0);
        Assert.False(File.Exists(window.EffectRecentsPath));

        var effect = OpenVignette();
        var apply = Named<Button>(effect, null, item => Equals(item.Content, "Apply"));
        var slider = effect.GetVisualDescendants().OfType<Slider>().First();
        var defaults = slider.Value;
        slider.Value = defaults == slider.Minimum ? slider.Maximum : slider.Minimum;
        Pump(window, () => apply.IsEnabled);
        int history = document.HI;
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window, () => document.HI == history + 1 && window.OwnedWindows.Count == 0);
        Assert.Equal(new[] { "effect:Vignette" }, EffectRecentsStore.Read(window.EffectRecentsPath));

        invert = OpenInvertWithKeyboard(window);
        apply = Named<Button>(invert, null, item => Equals(item.Content, "Apply"));
        Pump(window, () => apply.IsEnabled);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window, () => document.HI == history + 2 && window.OwnedWindows.Count == 0);
        Assert.Equal(new[] { "adjustment:Invert Colors", "effect:Vignette" }, EffectRecentsStore.Read(window.EffectRecentsPath));

        var finder = OpenFinder(window);
        Named<CheckBox>(finder, null, item => Equals(item.Content, "Recent only")).IsChecked = true;
        var rows = Named<ListBox>(finder, "Effect results");
        Assert.Equal(new[] { "Invert Colors", "Vignette" },
            rows.Items.OfType<EffectDiscoveryEntry>().Select(item => item.Name));
        rows.SelectedIndex = 1;
        Named<Button>(finder, "Preview selected effect").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window, () => window.OwnedWindows.Any(item => item.Title == "Vignette" && item.IsVisible));
        var reopened = window.OwnedWindows.Single(item => item.Title == "Vignette");
        using (reopened.CaptureRenderedFrame()) { }
        Assert.Equal(defaults, reopened.GetVisualDescendants().OfType<Slider>().First().Value);
        reopened.Close();

        Window OpenVignette()
        {
            var lookup = OpenFinder(window);
            Named<TextBox>(lookup, "Search effects").Text = "Vignette";
            var results = Named<ListBox>(lookup, "Effect results");
            Pump(window, () => results.SelectedItem is EffectDiscoveryEntry { Name: "Vignette" });
            Named<Button>(lookup, "Preview selected effect").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window, () => window.OwnedWindows.Any(item => item.Title == "Vignette" && item.IsVisible));
            return window.OwnedWindows.Single(item => item.Title == "Vignette");
        }
    }

    private static Window OpenFinder(MainWindow window)
    {
        var menu = window.FindControl<MenuItem>("EffectsMenu")!;
        var entry = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Name == "FindEffectsMenu");
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Pump(window, () => window.OwnedWindows.Any(dialog => dialog.Title == "Find Effects" && dialog.IsVisible));
        return window.OwnedWindows.Single(dialog => dialog.Title == "Find Effects");
    }

    private static Window OpenInvertWithKeyboard(MainWindow window)
    {
        var finder = OpenFinder(window);
        var search = Named<TextBox>(finder, "Search effects");
        var rows = Named<ListBox>(finder, "Effect results");
        search.Text = "invert colors";
        Pump(window, () => rows.SelectedItem is EffectDiscoveryEntry { Name: "Invert Colors" });
        search.Focus();
        finder.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Pump(window, () => window.OwnedWindows.Any(dialog => dialog.Title == "Invert Colors" && dialog.IsVisible));
        return window.OwnedWindows.Single(dialog => dialog.Title == "Invert Colors");
    }

    private static T Named<T>(Window window, string name = null, Func<T, bool> predicate = null) where T : Control
    {
        // Drain layout/visual attachment in headless builds before locating controls.
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        return Assert.Single(window.GetVisualDescendants().OfType<T>(), item =>
            (name == null || AutomationProperties.GetName(item) == name) && (predicate == null || predicate(item)));
    }

    private static int CanvasCenter(MainWindow window, DocumentView view)
    {
        using var frame = window.CaptureRenderedFrame();
        using var bytes = new MemoryStream();
        frame!.Save(bytes, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        bytes.Position = 0;
        using var bitmap = SKBitmap.Decode(bytes);
        var local = new Point(view.PanX + view.Document!.W * view.Zoom / 2,
            view.PanY + view.Document.H * view.Zoom / 2);
        Point point = view.TranslatePoint(local, window)!.Value;
        return (int)(uint)bitmap.GetPixel((int)Math.Round(point.X), (int)Math.Round(point.Y));
    }

    private static void Pump(MainWindow window, Func<bool> isReady)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(8))
        {
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            if (isReady()) return;
            Thread.Sleep(10);
        }
        Assert.Fail("The effect discovery window did not reach the expected test state.");
    }

    private sealed class Session : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "gmpdt-discovery-" + Guid.NewGuid().ToString("N"));
        internal MainWindow Window { get; }
        internal DocumentView View { get; }
        internal Session()
        {
            Directory.CreateDirectory(folder);
            Window = new MainWindow
            {
                EffectFavoritesPath = Path.Combine(folder, "effects.json"),
                EffectRecentsPath = Path.Combine(folder, "recents.json"),
            };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
            using (Window.CaptureRenderedFrame()) { }
        }
        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible)
            {
                Window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
                Window.Close();
            }
            Directory.Delete(folder, recursive: true);
        }
    }
}
