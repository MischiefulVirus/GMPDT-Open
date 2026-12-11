// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed record BrushGroupChoice(string Name) { public override string ToString() => "Group: " + Name; }
        private BrushCatalogSettings brushCatalog;
        private BrushFavorite[] brushFavorites;

        private BrushCatalogSettings ReadBrushCatalog()
        {
            if (brushCatalog != null) return brushCatalog;
            if (EnsureCustomBrushStore() is not { } store) return BrushCatalogSettings.Empty;
            try { return brushCatalog = BrushCatalog.ReadSettings(store); }
            catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
            {
                // Let the brush pane load, but mutation still reads strictly and will not
                // silently replace a damaged catalog.
                System.Diagnostics.Trace.WriteLine(error);
                return BrushCatalogSettings.Empty;
            }
        }

        internal IReadOnlyList<string> BrushGroupNames => ReadBrushCatalog().Groups;
        internal IReadOnlyList<decimal> FavoriteBrushSizes => ReadBrushCatalog().Sizes;

        private BrushFavorite[] ReadBrushFavorites()
        {
            if (brushFavorites != null) return brushFavorites;
            if (EnsureCustomBrushStore() is not { } store) return [];
            try { return brushFavorites = BrushCatalog.ReadFavorites(store); }
            catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
            {
                System.Diagnostics.Trace.WriteLine(error);
                return brushFavorites = [];
            }
        }

        private static bool IsBuiltInBrush(BrushPreset preset) =>
            BrushPreset.Builtins.Any(item => ReferenceEquals(item, preset)) ||
            AnimeBrushPresets.All.Any(item => ReferenceEquals(item, preset));

        private static BrushFavorite FavoriteFor(BrushPreset preset) => new(preset.Name, !IsBuiltInBrush(preset));

        private BrushPreset[] FavoriteBrushPresets()
        {
            var custom = CustomBrushPresets;
            var builtins = BrushPreset.Builtins.Concat(AnimeBrushPresets.All).ToArray();
            return ReadBrushFavorites().Select(favorite => (favorite.Custom ? custom : builtins)
                .FirstOrDefault(item => StringComparer.OrdinalIgnoreCase.Equals(favorite.Name, item.Name)))
                .OfType<BrushPreset>().ToArray();
        }

        private void ToggleCurrentBrushFavorite()
        {
            var store = RequireBrushLibrary();
            var favorite = FavoriteFor(brushPreset);
            var current = BrushCatalog.ReadFavorites(store);
            var updated = current.Any(favorite.Matches)
                ? current.Where(item => !favorite.Matches(item)).ToArray()
                : current.Append(favorite).ToArray();
            BrushCatalog.SaveFavorites(store, updated);
            brushFavorites = updated;
            if (brushCollectionBox?.SelectedItem is "Favorites")
                RebuildBrushList(this.FindControl<ListBox>("BrushPaneList"));
            else UpdateBrushFavoriteButton();
        }

        internal void CreateBrushGroup(string name)
        {
            string group = BrushCatalog.ValidateGroup(name);
            UpdateBrushCatalog(state =>
            {
                if (state.Groups.Contains(group, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException("That brush group already exists.");
                return state with { Groups = state.Groups.Append(group).ToArray() };
            });
            RefreshBrushCatalog(group);
        }

        internal void DeleteBrushGroup(string name)
        {
            UpdateBrushCatalog(state => state with
            {
                Groups = state.Groups.Where(group => !StringComparer.OrdinalIgnoreCase.Equals(group, name)).ToArray(),
                Assignments = state.Assignments.Where(item => !StringComparer.OrdinalIgnoreCase.Equals(item.Value, name))
                    .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase),
            });
            RefreshBrushCatalog(showCustom: true);
        }

        internal void AssignBrushGroup(string name, string group)
        {
            var preset = FindCustomBrush(name) ?? throw new InvalidOperationException("Choose a custom brush first.");
            UpdateBrushCatalog(state =>
            {
                var assigned = new Dictionary<string, string>(state.Assignments, StringComparer.OrdinalIgnoreCase);
                if (group == null) assigned.Remove(preset.Name);
                else assigned[preset.Name] = state.Groups.FirstOrDefault(existing =>
                    StringComparer.OrdinalIgnoreCase.Equals(existing, group))
                    ?? throw new InvalidDataException("That brush group does not exist.");
                return state with { Assignments = assigned };
            });
            RefreshBrushCatalog(group, showCustom: group == null);
        }

        internal BrushPreset DuplicateBrush(BrushPreset source)
        {
            ArgumentNullException.ThrowIfNull(source);
            var store = RequireBrushLibrary();
            var existing = CustomBrushPresets.Concat(BrushPreset.Builtins).Concat(AnimeBrushPresets.All)
                .Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            existing.Add(source.Name);
            string name = BrushCatalog.UniqueName(source.Name, existing, "copy");
            if (!CustomBrushLibrary.TryValidate(source with { Name = name }, out var clone, out string error))
                throw new InvalidDataException(error);
            store.SaveCatalogCopy(clone);
            RememberCustomBrush(clone);
            SelectCustomBrushPreset(clone);
            RefreshBrushCatalog(showCustom: true);
            return clone;
        }

        internal void DeleteCustomBrush(string name)
        {
            var preset = FindCustomBrush(name) ?? throw new InvalidOperationException("Choose a custom brush first.");
            RequireBrushLibrary().DeleteCatalogPreset(preset.Name);
            customBrushPresets.Remove(preset);
            if (ReferenceEquals(brushPreset, preset)) SelectCustomBrushPreset(BrushPreset.Builtins[0]);
            RefreshBrushCatalog(showCustom: true);
            if (brushPreviews.Remove(preset, out var preview)) preview?.Dispose();

            // A metadata error should not undo or misreport an already-completed deletion.
            try
            {
                UpdateBrushCatalog(state =>
                {
                    var copy = new Dictionary<string, string>(state.Assignments, StringComparer.OrdinalIgnoreCase);
                    copy.Remove(preset.Name);
                    return state with { Assignments = copy };
                });
            }
            catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
            { System.Diagnostics.Trace.WriteLine(error); }

            try
            {
                var store = RequireBrushLibrary();
                var favorite = new BrushFavorite(preset.Name, Custom: true);
                var current = BrushCatalog.ReadFavorites(store);
                if (current.Any(favorite.Matches))
                {
                    var updated = current.Where(item => !favorite.Matches(item)).ToArray();
                    BrushCatalog.SaveFavorites(store, updated);
                    brushFavorites = updated;
                }
            }
            catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
            { System.Diagnostics.Trace.WriteLine(error); }
        }

        internal void AddFavoriteBrushSize(decimal size)
        {
            decimal safe = BrushCatalog.ValidateSize(size);
            UpdateBrushCatalog(state => state with { Sizes = state.Sizes.Append(safe).Distinct().Order().ToArray() });
        }

        internal void RemoveFavoriteBrushSize(decimal size) =>
            UpdateBrushCatalog(state => state with { Sizes = state.Sizes.Where(other => other != size).ToArray() });

        internal void ApplyFavoriteBrushSize(decimal size)
        {
            if (this.FindControl<NumericUpDown>("BrushSize") is { } number)
                number.Value = Math.Clamp(BrushCatalog.ValidateSize(size), number.Minimum, number.Maximum);
        }

        internal void ExportBrushPack(string path) => BrushCatalog.ExportPack(RequireBrushLibrary(), path);
        internal int ImportBrushPack(string path)
        {
            int count = BrushCatalog.ImportPack(RequireBrushLibrary(), path);
            brushCatalog = null;
            ReloadCustomBrushLibrary();
            RefreshBrushCatalog(showCustom: true);
            return count;
        }

        private CustomBrushLibrary RequireBrushLibrary() =>
            EnsureCustomBrushStore() ?? throw new InvalidOperationException("The local brush library is unavailable.");

        private void UpdateBrushCatalog(Func<BrushCatalogSettings, BrushCatalogSettings> update)
        {
            var store = RequireBrushLibrary();
            BrushCatalog.SaveSettings(store, update(BrushCatalog.ReadSettings(store)));
            brushCatalog = BrushCatalog.ReadSettings(store);
        }

        private BrushPreset FindCustomBrush(string name) =>
            CustomBrushPresets.FirstOrDefault(item => StringComparer.OrdinalIgnoreCase.Equals(item.Name, name));

        private BrushPreset[] GroupPresets(string group) =>
            CustomBrushPresets.Where(item => ReadBrushCatalog().Assignments.TryGetValue(item.Name, out var target) &&
                StringComparer.OrdinalIgnoreCase.Equals(group, target)).ToArray();

        private void RefreshBrushCatalog(string group = null, bool showCustom = false)
        {
            if (brushCollectionBox == null) return;
            var prior = brushCollectionBox.SelectedItem;
            syncingBrushList = true;
            try
            {
                while (brushCollectionBox.Items.Count > 4) brushCollectionBox.Items.RemoveAt(4);
                foreach (var collection in AnimeBrushPresets.Collections) brushCollectionBox.Items.Add(collection);
                foreach (string name in BrushGroupNames) brushCollectionBox.Items.Add(new BrushGroupChoice(name));
                object desired = group == null ? prior : new BrushGroupChoice(group);
                int existing = desired == null ? -1 : brushCollectionBox.Items.IndexOf(desired);
                brushCollectionBox.SelectedIndex = showCustom ? 2 : existing >= 0 ? existing : prior == null ? 0 : 2;
                if (showCustom || group != null) ClearBrushSearch();
            }
            finally { syncingBrushList = false; }
            RebuildBrushList(this.FindControl<ListBox>("BrushPaneList"));
        }

        private Button CreateBrushCatalogButton()
        {
            var more = new Button { Content = "…", Padding = new Avalonia.Thickness(6, 3) };
            AutomationProperties.SetName(more, "Brush library actions");
            ToolTip.SetTip(more, "Organize brushes, save favorite sizes, and back up the library");
            more.Click += (_, _) =>
            {
                var menu = CreateBrushCatalogMenu();
                menu.Open(more);
            };
            return more;
        }

        private ContextMenu CreateBrushCatalogMenu()
        {
            var menu = new ContextMenu();
            var selected = (this.FindControl<ListBox>("BrushPaneList")?.SelectedItem as ListBoxItem)?.Tag as BrushPreset;
            var custom = selected != null && CustomBrushPresets.Any(item => ReferenceEquals(item, selected));

            menu.Items.Add(CatalogAction("New group…", async () =>
            {
                var group = await Dialogs.Prompt(this, "New brush group", "Group name", "");
                if (group != null) CreateBrushGroup(group);
            }));
            if (brushCollectionBox.SelectedItem is BrushGroupChoice activeGroup)
                menu.Items.Add(CatalogAction("Remove this group…", async () =>
                {
                    if (await Dialogs.Confirm(this, "Remove brush group?", $"Remove “{activeGroup.Name}”? The brushes will stay in Custom."))
                        DeleteBrushGroup(activeGroup.Name);
                }));
            var grouping = new MenuItem { Header = "Move selected brush to", IsEnabled = custom };
            if (custom)
            {
                grouping.Items.Add(CatalogAction("No group", () => AssignBrushGroup(selected.Name, null)));
                foreach (string group in BrushGroupNames)
                    grouping.Items.Add(CatalogAction(group, () => AssignBrushGroup(selected.Name, group)));
            }
            else grouping.Items.Add(new MenuItem { Header = "Duplicate a built-in first", IsEnabled = false });
            menu.Items.Add(grouping);
            var duplicate = CatalogAction("Duplicate selected brush", () => { if (selected != null) DuplicateBrush(selected); });
            duplicate.IsEnabled = selected != null;
            menu.Items.Add(duplicate);
            var delete = CatalogAction("Delete custom brush…", async () =>
            {
                if (custom && await Dialogs.Confirm(this, "Delete custom brush?", $"Permanently remove “{selected.Name}” from this brush library?"))
                    DeleteCustomBrush(selected.Name);
            });
            delete.IsEnabled = custom;
            menu.Items.Add(delete);

            menu.Items.Add(new Separator());
            var sizes = new MenuItem { Header = "Favorite sizes" };
            sizes.Items.Add(CatalogAction("Save current size", () =>
            {
                if (this.FindControl<NumericUpDown>("BrushSize")?.Value is decimal size) AddFavoriteBrushSize(size);
            }));
            var removeSize = new MenuItem { Header = "Remove favorite", IsEnabled = FavoriteBrushSizes.Count > 0 };
            foreach (decimal size in FavoriteBrushSizes)
            {
                string label = size.ToString("0.##", CultureInfo.CurrentCulture) + " px";
                sizes.Items.Add(CatalogAction(label, () => ApplyFavoriteBrushSize(size)));
                removeSize.Items.Add(CatalogAction(label, () => RemoveFavoriteBrushSize(size)));
            }
            if (removeSize.IsEnabled) sizes.Items.Add(removeSize);
            menu.Items.Add(sizes);

            menu.Items.Add(new Separator());
            menu.Items.Add(CatalogAction("Export brush pack…", () => PickBrushPack(save: true)));
            menu.Items.Add(CatalogAction("Import brush pack…", () => PickBrushPack(save: false)));
            return menu;
        }

        private MenuItem CatalogAction(string label, Action action) => CatalogAction(label, () =>
        { action(); return Task.CompletedTask; });

        private MenuItem CatalogAction(string label, Func<Task> action)
        {
            var item = new MenuItem { Header = label };
            AutomationProperties.SetName(item, label);
            item.Click += async (_, _) =>
            {
                try { if (!windowClosed) await action(); }
                catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
                {
                    if (!windowClosed) await Dialogs.Info(this, "Brush library", error.Message);
                }
            };
            return item;
        }

        private async Task PickBrushPack(bool save)
        {
            var type = new FilePickerFileType("GMPDT brush pack") { Patterns = new[] { "*.gmpbrushes" } };
            IStorageFile file = save ? await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export brush pack", SuggestedFileName = "My Brush Pack", DefaultExtension = "gmpbrushes",
                FileTypeChoices = new[] { type },
            }) : (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import brush pack", AllowMultiple = false, FileTypeFilter = new[] { type },
            })).FirstOrDefault();
            using (file)
            {
                if (file == null || windowClosed) return;
                var path = file.TryGetLocalPath() ?? throw new IOException("Choose a local brush pack file.");
                if (save) ExportBrushPack(path);
                else ImportBrushPack(path);
            }
        }
    }
}
