// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BrushCatalogTests
{
    [AvaloniaFact]
    public void Search_and_favorite_presets_across_collections_without_editing_the_document()
    {
        string directory = MakeDirectory();
        var store = new CustomBrushLibrary(directory);
        var custom = new BrushPreset("Gouache Texture", DefaultSize: 33);
        store.Save(custom);
        try
        {
            WithWindow(window =>
            {
                var pane = window.FindControl<DockPanel>("BrushPane")!;
                // The pane hosts both the in-pane search row and other rows
                // (collection combo, finder entry); select by automation name.
                var search = pane.GetVisualDescendants().OfType<TextBox>()
                    .Single(t => AutomationProperties.GetName(t) == "Search all brush presets");
                var star = pane.GetVisualDescendants().OfType<Button>()
                    .Single(b => (AutomationProperties.GetName(b) ?? "").Contains("current brush to favorites", StringComparison.Ordinal)
                        || (AutomationProperties.GetName(b) ?? "").Contains("current brush from favorites", StringComparison.Ordinal));
                var list = window.FindControl<ListBox>("BrushPaneList")!;
                var size = window.FindControl<NumericUpDown>("BrushSize")!;
                var combo = pane.GetVisualDescendants().OfType<ComboBox>()
                    .Single(c => c.Items.Cast<object>().Any(i => i?.ToString() == "Favorites"));
                var document = window.FindControl<DocumentView>("View")!.Document;
                int history = document.HI;
                var first = window.CurrentBrush;

                size.Value = 22m;
                Assert.True(search.Focus());
                window.KeyTextInput("   texture    GOUACHE ");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("Gouache Texture", AutomationProperties.GetName(Assert.Single(list.Items.OfType<ListBoxItem>())));
                Assert.Same(first, window.CurrentBrush);
                Assert.Equal(22m, size.Value);

                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Assert.Equal(custom.Name, window.CurrentBrush.Name);
                Assert.Equal(33m, size.Value);
                Click(window, star);
                Assert.Equal("Remove current brush from favorites", AutomationProperties.GetName(star));

                Assert.True(search.Focus());
                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.True(string.IsNullOrEmpty(search.Text));
                Assert.Equal("Digital illustration", combo.SelectedItem);
                Assert.Equal(custom.Name, window.CurrentBrush.Name);

                // Watercolor is in Other brushes, but is searchable from Digital illustration.
                window.KeyTextInput("Watercolor");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("Watercolor", AutomationProperties.GetName((ListBoxItem)list.Items[0]!));
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Assert.Equal("Watercolor", window.CurrentBrush.Name);
                Click(window, star);
                combo.SelectedItem = "Favorites";
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(new[] { custom.Name, "Watercolor" }, BrushRows(list));
                Assert.True(string.IsNullOrEmpty(search.Text));
                Assert.Equal(history, document.HI);
            });

            WithWindow(window =>
            {
                var pane = window.FindControl<DockPanel>("BrushPane")!;
                var combo = pane.GetVisualDescendants().OfType<ComboBox>()
                    .Single(c => c.Items.Cast<object>().Any(i => i?.ToString() == "Favorites"));
                var list = window.FindControl<ListBox>("BrushPaneList")!;
                var star = pane.GetVisualDescendants().OfType<Button>()
                    .Single(b => (AutomationProperties.GetName(b) ?? "").Contains("current brush to favorites", StringComparison.Ordinal)
                        || (AutomationProperties.GetName(b) ?? "").Contains("current brush from favorites", StringComparison.Ordinal));
                combo.SelectedItem = "Favorites";
                Assert.Equal(new[] { custom.Name, "Watercolor" }, BrushRows(list));
                list.SelectedIndex = 1;
                Click(window, star);
                Assert.Equal(new[] { custom.Name }, BrushRows(list));
                window.DeleteCustomBrush(custom.Name);
                Assert.Empty(BrushCatalog.ReadFavorites(store));
                Assert.Empty(BrushCatalog.ReadSettings(store).Groups);
            });
        }
        finally { Directory.Delete(directory, recursive: true); }

        void WithWindow(Action<MainWindow> exercise)
        {
            var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(directory) };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                using (window.CaptureRenderedFrame()) { }
                exercise(window);
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        static string[] BrushRows(ListBox list) =>
            list.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName).ToArray();

        static void Click(MainWindow window, Button button)
        {
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Brush_pane_groups_show_duplicates_and_size_favorites_without_touching_document_history()
    {
        string directory = MakeDirectory();
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(directory) };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            var view = window.FindControl<DocumentView>("View")!;
            int history = view.Document.HI;
            var combo = window.FindControl<DockPanel>("BrushPane")!.Children.OfType<ComboBox>().Single();
            var list = window.FindControl<ListBox>("BrushPaneList")!;
            var more = window.FindControl<DockPanel>("BrushPane")!.Children.OfType<StackPanel>()
                .SelectMany(item => item.Children.OfType<Button>())
                .Single(item => AutomationProperties.GetName(item) == "Brush library actions");
            Assert.NotNull(more);

            string original = window.CurrentBrush.Name;
            var copy = window.DuplicateBrush(window.CurrentBrush);
            Assert.Equal(original + " (copy)", copy.Name);
            window.CreateBrushGroup("My Inkers");
            window.AssignBrushGroup(copy.Name, "My Inkers");
            Assert.Equal("Group: My Inkers", combo.SelectedItem!.ToString());
            var row = Assert.Single(list.Items.OfType<ListBoxItem>());
            Assert.Equal(copy.Name, AutomationProperties.GetName(row));
            list.SelectedItem = row;
            Assert.Equal(copy.Name, window.CurrentBrush.Name);

            window.AddFavoriteBrushSize(19.25m);
            window.ApplyFavoriteBrushSize(19.25m);
            Assert.Equal(19.25m, window.FindControl<NumericUpDown>("BrushSize")!.Value);
            var persisted = BrushCatalog.ReadSettings(new CustomBrushLibrary(directory));
            Assert.Equal(new[] { 19.25m }, persisted.Sizes);
            Assert.Equal("My Inkers", persisted.Assignments[copy.Name]);

            window.DeleteBrushGroup("My Inkers");
            Assert.Empty(window.BrushGroupNames);
            Assert.Contains(window.CustomBrushPresets, item => item.Name == copy.Name);
            window.DeleteCustomBrush(copy.Name);
            Assert.Equal(original, window.CurrentBrush.Name);
            Assert.Empty(window.CustomBrushPresets);
            Assert.Contains(BrushPreset.Builtins, item => item.Name == original);
            Assert.Equal(history, view.Document.HI);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Find_brush_searches_usage_and_custom_groups_without_painting_or_changing_on_cancel()
    {
        string directory = MakeDirectory();
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(directory) };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            var pane = window.FindControl<DockPanel>("BrushPane")!;
            var combo = pane.Children.OfType<ComboBox>().Single();
            var rows = window.FindControl<ListBox>("BrushPaneList")!;
            var size = window.FindControl<NumericUpDown>("BrushSize")!;
            var doc = window.FindControl<DocumentView>("View")!.Document;
            int history = doc.HI;
            var copy = window.DuplicateBrush(window.CurrentBrush);
            window.CreateBrushGroup("My Nibs");
            window.AssignBrushGroup(copy.Name, "My Nibs");
            size.Value = 31.5m;

            var (dialog, query, results) = Open();
            Search("wINdoW   reflection");
            Assert.Single(results.Items.Cast<object>());
            Assert.StartsWith("Window Catchlight Pair", results.SelectedItem!.ToString());
            Assert.Same(copy, window.CurrentBrush);
            Assert.Equal(31.5m, size.Value);
            Search("no such brush q00");
            Assert.Equal(0, results.ItemCount);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.True(dialog.IsVisible);
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            Assert.Same(copy, window.CurrentBrush);
            Assert.Equal("Group: My Nibs", combo.SelectedItem!.ToString());
            Assert.Equal(31.5m, size.Value);

            (dialog, query, results) = Open();
            Search("window reflection");
            if (Environment.GetEnvironmentVariable("GMPDT_TEST_BRUSH_FINDER_CAPTURE") is { Length: > 0 } png)
            {
                using var frame = dialog.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(png, PngBitmapEncoderOptions.Default);
            }
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Window Catchlight Pair", window.CurrentBrush.Name);
            Assert.Equal("Anime / VN: Eyes & Hair", combo.SelectedItem!.ToString());
            Assert.Same(window.CurrentBrush, Assert.IsType<ListBoxItem>(rows.SelectedItem).Tag);
            Assert.Equal((decimal)window.CurrentBrush.DefaultSize, size.Value);

            (dialog, query, results) = Open();
            Search("nibs COPY");
            Assert.Equal(1, results.ItemCount);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(copy, window.CurrentBrush);
            Assert.Equal("Group: My Nibs", combo.SelectedItem!.ToString());
            Assert.Same(copy, Assert.IsType<ListBoxItem>(rows.SelectedItem).Tag);
            Assert.Equal(history, doc.HI);

            (Window, TextBox, ListBox) Open()
            {
                var button = window.FindControl<Button>("FindBrushButton")!;
                Assert.True(button.IsEffectivelyVisible);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var modal = Assert.Single(window.OwnedWindows, child => child.Title == "Find a Brush");
                return (modal, modal.GetVisualDescendants().OfType<TextBox>().Single(),
                    modal.GetVisualDescendants().OfType<ListBox>().Single());
            }

            void Search(string value)
            {
                query.Text = value;
                Dispatcher.UIThread.RunJobs();
                query.Focus();
            }
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Import_merges_catalog_and_full_color_data_without_replacing_existing_presets()
    {
        string directory = MakeDirectory();
        try
        {
            var exporter = new CustomBrushLibrary(Path.Combine(directory, "source"));
            var importer = new CustomBrushLibrary(Path.Combine(directory, "target"));
            var brush = new BrushPreset("Speckles", Grain: .37f, Advanced: new BrushAdvancedSettings(Flow: .4f),
                Materials: new[] { new BrushMaterial(1, 1, new byte[] { 135, 75, 50, 180 }) });
            exporter.Save(brush);
            BrushCatalog.SaveSettings(exporter, new BrushCatalogSettings(
                1, new[] { "Stamps" }, new Dictionary<string, string> { ["Speckles"] = "Stamps" }, new[] { 17.5m }));
            importer.Save(new BrushPreset("Speckles", Grain: .83f));
            string pack = Path.Combine(directory, "transfer.gmpbrushes");
            BrushCatalog.ExportPack(exporter, pack);
            Assert.Throws<IOException>(() => BrushCatalog.ExportPack(exporter, pack));
            Assert.Equal(1, BrushCatalog.ImportPack(importer, pack));

            var loaded = importer.Load();
            Assert.Equal(.83f, loaded.Single(item => item.Name == "Speckles").Grain);
            Assert.True(CustomBrushLibrary.BrushesEquivalent(
                brush with { Name = "Speckles (import)" }, loaded.Single(item => item.Name == "Speckles (import)")));
            var catalog = BrushCatalog.ReadSettings(importer);
            Assert.Equal("Stamps", catalog.Assignments["Speckles (import)"]);
            Assert.Equal(new[] { 17.5m }, catalog.Sizes);
            Assert.Single(exporter.Load());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Invalid_pack_is_rejected_before_writes_and_similar_file_names_do_not_collide()
    {
        string directory = MakeDirectory();
        try
        {
            var store = new CustomBrushLibrary(Path.Combine(directory, "local"));
            store.Save(new BrushPreset("Prefix/A", Grain: .2f));
            store.Save(new BrushPreset("Prefix:A", Grain: .6f));
            store.Save(new BrushPreset("Prefix/A", Grain: .9f));
            Assert.Equal(new[] { .9f, .6f }, store.Load().OrderBy(item => item.Name, StringComparer.Ordinal)
                .Select(item => item.Grain).ToArray());
            var before = Directory.GetFiles(store.Folder).Order().ToArray();

            string pack = Path.Combine(directory, "broken.gmpbrushes");
            var malformed = new BrushPreset("Invalid", Materials: new[] { new BrushMaterial(10, 10, new byte[1]) });
            File.WriteAllText(pack, JsonSerializer.Serialize(new BrushPack(1,
                new[] { new BrushPreset("Would be valid"), malformed }, BrushCatalogSettings.Empty)));
            Assert.Throws<InvalidDataException>(() => BrushCatalog.ImportPack(store, pack));
            Assert.Equal(before, Directory.GetFiles(store.Folder).Order().ToArray());

            File.WriteAllText(pack, """{"Version":1,"Presets":[],"Catalog":{"Version":1,"Groups":[],"Assignments":{},"Sizes":[]},"Script":"not brush data"}""");
            Assert.Throws<JsonException>(() => BrushCatalog.ImportPack(store, pack));
            Assert.Equal(before, Directory.GetFiles(store.Folder).Order().ToArray());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string MakeDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-catalog-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
