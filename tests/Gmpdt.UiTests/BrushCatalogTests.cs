// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BrushCatalogTests
{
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
