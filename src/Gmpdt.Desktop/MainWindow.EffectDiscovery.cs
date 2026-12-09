// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool effectDiscoveryOpen;
    internal string EffectFavoritesPath { get; set; }
    internal string EffectRecentsPath { get; set; }
    private string[] sessionRecentEffects = Array.Empty<string>();

    private static bool IsEffectPreferenceError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
            ArgumentException or NotSupportedException;

    // Called only by RememberCommittedEffect after an editor command has finished
    // applying. Performed after the history commit; preference I/O cannot undo an edit.
    private void RememberRecentEffect(Effect effect)
    {
        string id = effect.PluginEffectId != null ? "plugin:" + effect.PluginEffectId :
            effect is CustomPixelFilter.AuthoredEffect ? EffectDiscovery.CustomFilterId :
            Fx.Adjust.Contains(effect) ? "adjustment:" + effect.Key :
            Fx.Effects.Contains(effect) ? "effect:" + effect.Key : null;
        if (id == null) return;
        sessionRecentEffects = EffectRecentsStore.Promote(id, sessionRecentEffects);
        try
        {
            if (EffectRecentsPath != null)
                EffectRecentsStore.Write(EffectRecentsPath,
                    EffectRecentsStore.Promote(id, EffectRecentsStore.Read(EffectRecentsPath)));
        }
        catch (Exception error) when (IsEffectPreferenceError(error)) { System.Diagnostics.Trace.WriteLine(error); }
    }

    private string[] RecentEffectIds()
    {
        try
        {
            return sessionRecentEffects.Concat(EffectRecentsStore.Read(EffectRecentsPath))
                .Distinct(EffectDiscovery.Ids).Take(EffectRecentsStore.MaxEntries).ToArray();
        }
        catch (Exception error) when (IsEffectPreferenceError(error))
        {
            // A damaged preference file is not auto-overwritten; this session still works.
            return sessionRecentEffects;
        }
    }

    private void InitializeEffectDiscovery()
    {
        var config = StudioProfileStore.ResolveDirectory();
        EffectFavoritesPath = config == null ? null : Path.Combine(config, "effect-favorites.json");
        EffectRecentsPath = config == null ? null : Path.Combine(config, "effect-recents.json");
        var menu = this.FindControl<MenuItem>("EffectsMenu");
        if (menu == null) return;
        var item = new MenuItem
        {
            Name = "FindEffectsMenu",
            Header = "_Find Effects…",
        };
        AutomationProperties.SetName(item, "Find Effects");
        item.Click += async (_, _) => await ShowEffectDiscoveryAsync();
        menu.Items.Insert(2, item);
    }

    internal async Task ShowEffectDiscoveryAsync()
    {
        if (effectDiscoveryOpen || windowClosed) return;
        effectDiscoveryOpen = true;
        try
        {
            string id = await ChooseEffectAsync();
            if (id == null || windowClosed) return;
            // Plugin catalog may have changed during the modal or via local MCP. Never run
            // a stale captured plugin object or a different effect with the same display name.
            var entry = EffectDiscovery.Catalog().FirstOrDefault(item => EffectDiscovery.Ids.Equals(item.Id, id));
            if (entry == null) return;
            if (entry.CustomFilter) { await EditCustomPixelFilterAsync(); return; }
            if (!entry.HasPreview) { await ApplyEffect(entry.Definition); return; }
            var tab = activeTab;
            if (tab != null && await PrepareEffectCommandAsync(tab))
                await ShowEffectPreview(tab, entry.Definition);
        }
        finally { effectDiscoveryOpen = false; }
    }

    private async Task<string> ChooseEffectAsync()
    {
        var window = new Window
        {
            Title = "Find Effects", Width = 490, Height = 560,
            MinWidth = 365, MinHeight = 390, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var ownerTab = activeTab;
        var search = new TextBox { PlaceholderText = "Search effects, adjustments, and plugins", MaxLength = 96 };
        AutomationProperties.SetName(search, "Search effects");
        var category = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(category, "Effect category");
        var onlyFavorites = new CheckBox { Content = "Favorites only", VerticalAlignment = VerticalAlignment.Center };
        var onlyRecent = new CheckBox { Content = "Recent only", VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(onlyRecent, "Recently applied effects, newest first. Opening or canceling a preview does not add to this list.");
        var results = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<EffectDiscoveryEntry>((entry, _) =>
            {
                // A recycled container temporarily has a null Content during list replacement.
                if (entry == null) return null;
                var icon = OriginalMenuIcon(EditorIcons.ForEffect(entry.Name));
                var text = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = entry.Category.Replace("/", " / "), FontSize = 11, Opacity = .72,
                            TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                };
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8,
                    Children = { icon, text },
                };
                Grid.SetColumn(text, 1);
                AutomationProperties.SetName(row, entry.Name);
                return row;
            }),
        };
        AutomationProperties.SetName(results, "Effect results");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        AutomationProperties.SetName(status, "Effect discovery status");
        var count = new TextBlock { FontSize = 12, Opacity = .78 };
        AutomationProperties.SetName(count, "Effect result count");
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(detail, "Effect details");
        var favorite = new Button { Content = "Add Favorite", IsEnabled = false };
        AutomationProperties.SetName(favorite, "Toggle favorite effect");
        var preview = new Button { Content = "Preview…", IsEnabled = false, MinWidth = 85 };
        AutomationProperties.SetName(preview, "Preview selected effect");
        var cancel = new Button { Content = "Close", IsCancel = true, MinWidth = 75 };

        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8,
            Children = { category, onlyFavorites, onlyRecent } };
        Grid.SetColumn(onlyFavorites, 1);
        Grid.SetColumn(onlyRecent, 2);
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8,
            Children = { favorite, cancel, preview } };
        favorite.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(cancel, 1);
        Grid.SetColumn(preview, 2);
        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto"), RowSpacing = 8,
            Margin = new Thickness(14), Children = { search, filters, results, count, detail, status, actions },
        };
        for (int index = 1; index < panel.Children.Count; index++) Grid.SetRow(panel.Children[index], index);
        window.Content = panel;

        bool favoritesWritable = EffectFavoritesPath != null;
        HashSet<string> favorites;
        try { favorites = EffectFavoritesStore.Read(EffectFavoritesPath); }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            favorites = new(EffectDiscovery.Ids);
            favoritesWritable = false;
            status.Text = "Favorites could not be loaded. The saved file has not been changed.";
        }

        var recentIds = RecentEffectIds();
        var catalog = Array.Empty<EffectDiscoveryEntry>();
        var filtered = Array.Empty<EffectDiscoveryEntry>();
        string accepted = null;
        bool refreshing = false;
        bool CanPreview() => ownerTab != null && ReferenceEquals(ownerTab, activeTab);
        EffectDiscoveryEntry Selected() => results.SelectedItem as EffectDiscoveryEntry;

        void UpdateSelection()
        {
            var row = Selected();
            preview.IsEnabled = row != null && CanPreview();
            preview.Content = row != null && !row.HasPreview ? "Open Tool…" : "Preview…";
            AutomationProperties.SetName(preview, row != null && !row.HasPreview ? "Open selected tool" : "Preview selected effect");
            favorite.IsEnabled = row != null && favoritesWritable;
            favorite.Content = row != null && favorites.Contains(row.Id) ? "Remove Favorite" : "Add Favorite";
            detail.Text = row != null ?
                row.Description ?? (row.HasPreview ? "Opens a live canvas preview without applying the effect." : "Opens the existing tool; it has no standard live preview.")
                : "";
        }

        void FilterRows(string previous = null)
        {
            if (refreshing) return;
            previous ??= Selected()?.Id;
            bool showingRecent = onlyRecent.IsChecked == true;
            var byId = showingRecent ? catalog.ToDictionary(entry => entry.Id, EffectDiscovery.Ids) : null;
            var candidates = showingRecent
                ? recentIds.Where(byId.ContainsKey).Select(id => byId[id])
                : catalog;
            filtered = EffectDiscovery.Filter(candidates, search.Text, category.SelectedItem as string,
                onlyFavorites.IsChecked == true, favorites);
            results.ItemsSource = filtered;
            int selected = Array.FindIndex(filtered, item => EffectDiscovery.Ids.Equals(item.Id, previous));
            results.SelectedIndex = selected >= 0 ? selected : filtered.Length > 0 ? 0 : -1;
            int unavailable = onlyFavorites.IsChecked == true ? favorites.Count(id =>
                !catalog.Any(row => EffectDiscovery.Ids.Equals(row.Id, id))) : 0;
            count.Text = filtered.Length == 0 ? "No matching effects." :
                $"{filtered.Length} {(filtered.Length == 1 ? "result" : "results")}";
            if (showingRecent && recentIds.Length == 0) count.Text = "No effects applied yet.";
            if (unavailable > 0) count.Text += $" {unavailable} saved {(unavailable == 1 ? "favorite is" : "favorites are")} currently unavailable.";
            UpdateSelection();
        }

        void RefreshCatalog()
        {
            string previousCategory = category.SelectedItem as string;
            string previous = Selected()?.Id;
            refreshing = true;
            try
            {
                catalog = EffectDiscovery.Catalog();
                var categories = EffectDiscovery.Categories(catalog);
                category.ItemsSource = categories;
                category.SelectedItem = categories.FirstOrDefault(item => EffectDiscovery.Ids.Equals(item, previousCategory))
                    ?? EffectDiscovery.AllCategories;
            }
            finally { refreshing = false; }
            FilterRows(previous);
        }

        void Accept()
        {
            if (Selected() is not { } row || !CanPreview()) return;
            accepted = row.Id;
            window.Close();
        }

        search.TextChanged += (_, _) => FilterRows();
        category.SelectionChanged += (_, _) => FilterRows();
        onlyFavorites.IsCheckedChanged += (_, _) =>
        {
            if (onlyFavorites.IsChecked == true && onlyRecent.IsChecked == true) onlyRecent.IsChecked = false;
            FilterRows();
        };
        onlyRecent.IsCheckedChanged += (_, _) =>
        {
            if (onlyRecent.IsChecked == true && onlyFavorites.IsChecked == true) onlyFavorites.IsChecked = false;
            FilterRows(onlyRecent.IsChecked == true ? recentIds.FirstOrDefault() : null);
        };
        results.SelectionChanged += (_, _) => UpdateSelection();
        results.DoubleTapped += (_, e) =>
        {
            if (e.Source is Control source && (source is ListBoxItem ||
                source.FindAncestorOfType<ListBoxItem>() != null)) Accept();
        };
        preview.Click += (_, _) => Accept();
        cancel.Click += (_, _) => window.Close();
        favorite.Click += (_, _) =>
        {
            if (Selected() is not { } row || !favoritesWritable) return;
            var updated = new HashSet<string>(favorites, EffectDiscovery.Ids);
            if (!updated.Remove(row.Id)) updated.Add(row.Id);
            try
            {
                EffectFavoritesStore.Write(EffectFavoritesPath, updated);
                favorites = updated;
                status.Text = favorites.Contains(row.Id) ? "Favorite saved." : "Favorite removed.";
                FilterRows(row.Id);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                status.Text = "Could not update favorites: " + error.Message;
            }
        };

        window.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (category.IsDropDownOpen || e.KeyModifiers != KeyModifiers.None) return;
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                window.Close();
                return;
            }
            if (e.Source != search && e.Source != results &&
                !(e.Source is Control source && source.FindAncestorOfType<ListBox>() == results)) return;
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Accept();
            }
            else if (e.Key is Key.Up or Key.Down && filtered.Length > 0)
            {
                e.Handled = true;
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, filtered.Length - 1);
                results.ScrollIntoView(results.SelectedIndex);
            }
        }, RoutingStrategies.Tunnel);
        if (ownerTab == null) status.Text = "Open an image to preview or apply an effect.";
        window.Opened += (_, _) => search.Focus();
        RefreshCatalog();
        PluginsRefreshed += RefreshCatalog;
        try { await window.ShowDialog(this); }
        finally { PluginsRefreshed -= RefreshCatalog; }
        // Do not switch a preview to another document if the active tab changed while browsing.
        return CanPreview() ? accepted : null;
    }
}
