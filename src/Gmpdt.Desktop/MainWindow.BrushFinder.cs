// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Keep the actual preset and collection, not just their names: a user's
    // older library can contain a name that also exists in a built-in set.
    private sealed record BrushMatch(BrushPreset Preset, object Collection, string Family, string Use = "")
    {
        public override string ToString() => $"{Preset.Name}  ·  {Family}";

        public bool Matches(string term) =>
            Preset.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            Family.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            Use.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private IEnumerable<BrushMatch> FindableBrushes()
    {
        foreach (var brush in DigitalIllustrationPresets)
            yield return new(brush, "Digital illustration", "Digital illustration");
        foreach (var brush in OtherBrushPresets)
            yield return new(brush, "Other brushes", "Other brushes");
        foreach (var collection in AnimeBrushPresets.Collections)
            foreach (var (preset, use) in collection.Entries)
                yield return new(preset, collection, collection.Name, use);
        var groups = ReadBrushCatalog().Assignments;
        foreach (var brush in CustomBrushPresets)
            yield return groups.TryGetValue(brush.Name, out var group)
                ? new(brush, new BrushGroupChoice(group), $"Custom / {group}")
                : new(brush, "Custom", "Custom");
    }

    private async void OnFindBrush(object sender, RoutedEventArgs e)
    {
        if (windowClosed || brushCollectionBox == null || OwnedWindows.Any(w => w.Title == "Find a Brush")) return;
        var choices = FindableBrushes().ToArray();
        var finder = new Window
        {
            Title = "Find a Brush", Width = 510, Height = 440, MinWidth = 340, MinHeight = 300,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var query = new TextBox { PlaceholderText = "Name, collection, or what you want to draw", MaxLength = 100 };
        AutomationProperties.SetName(query, "Search brushes");
        var results = new ListBox();
        AutomationProperties.SetName(results, "Matching brushes");
        // Only render the highlighted swatch. A broad search can match the whole library.
        var swatch = new Image { Width = 185, Height = 24, HorizontalAlignment = HorizontalAlignment.Left };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var use = new Button { Content = "Use brush" };
        var cancel = new Button { Content = "Cancel" };
        var footer = new StackPanel
        {
            Margin = new Thickness(0, 8, 0, 0), Spacing = 4,
            Children = { swatch, hint, new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Children = { cancel, use } } },
        };
        var layout = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(query, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        query.Margin = new Thickness(0, 0, 0, 8);
        layout.Children.Add(query);
        layout.Children.Add(footer);
        layout.Children.Add(results);
        finder.Content = layout;

        void Refresh()
        {
            string text = (query.Text ?? "").Trim();
            var terms = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var matches = choices.Where(b => terms.All(b.Matches))
                .OrderBy(b => terms.Length == 0 ? 0 :
                    b.Preset.Name.Equals(text, StringComparison.OrdinalIgnoreCase) ? 0 :
                    b.Preset.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1 :
                    terms.All(t => b.Preset.Name.Contains(t, StringComparison.OrdinalIgnoreCase)) ? 2 : 3).ToArray();
            results.ItemsSource = matches;
            results.SelectedItem = matches.FirstOrDefault(b => ReferenceEquals(b.Preset, brushPreset) && terms.Length == 0)
                                   ?? matches.FirstOrDefault();
            Preview();
        }
        void Preview()
        {
            var entry = results.SelectedItem as BrushMatch;
            swatch.Source = entry == null ? null : GetBrushPreview(entry.Preset);
            hint.Text = entry == null ? "No brushes match. Try a shorter name or another word." : entry.Use;
            use.IsEnabled = entry != null;
        }
        void Accept()
        {
            if (results.SelectedItem is BrushMatch choice) finder.Close(choice);
        }
        query.TextChanged += (_, _) => Refresh();
        results.SelectionChanged += (_, _) => Preview();
        use.Click += (_, _) => Accept();
        cancel.Click += (_, _) => finder.Close();
        results.DoubleTapped += (_, args) =>
        {
            if (args.Source is Visual target && (target is ListBoxItem || target.FindAncestorOfType<ListBoxItem>() != null))
                Accept();
        };
        finder.AddHandler(KeyDownEvent, (_, key) =>
        {
            if (key.KeyModifiers != KeyModifiers.None) return;
            if (key.Key == Key.Escape) { key.Handled = true; finder.Close(); }
            else if (key.Key == Key.Enter) { key.Handled = true; Accept(); }
            else if (query.IsKeyboardFocusWithin && results.ItemCount > 0 && key.Key is Key.Down or Key.Up)
            {
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (key.Key == Key.Down ? 1 : -1), 0, results.ItemCount - 1);
                results.ScrollIntoView(results.SelectedItem);
                key.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        finder.Opened += (_, _) => query.Focus();
        Refresh();
        var choice = await finder.ShowDialog<BrushMatch>(this);
        if (choice == null || windowClosed) return;

        // Apply through the actual collection and list, just as if the artist
        // had chosen that row there. Previewing never applies brush defaults.
        brushCollectionBox.SelectedItem = brushCollectionBox.Items.Contains(choice.Collection) ? choice.Collection : "Custom";
        if (this.FindControl<ListBox>("BrushPaneList") is { } pane &&
            pane.Items.OfType<ListBoxItem>().FirstOrDefault(row => ReferenceEquals(row.Tag, choice.Preset)) is { } row)
        {
            pane.SelectedItem = row;
            pane.ScrollIntoView(row);
        }
    }
}
