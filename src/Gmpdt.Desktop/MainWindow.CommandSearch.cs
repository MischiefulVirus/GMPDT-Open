// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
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
    private bool commandSearchOpen;

    private sealed record SearchCommand(MenuItem Menu, string Title, string Category)
    {
        public string Shortcut => Menu.InputGesture?.ToString() ?? "";
    }

    private async void OnFindCommand(object sender, RoutedEventArgs e) => await ShowCommandSearchAsync();

    internal async Task ShowCommandSearchAsync()
    {
        if (commandSearchOpen || windowClosed || ActivePrecisionPane != null ||
            this.FindControl<Menu>("EditorMenu") is not { } editorMenu) return;
        commandSearchOpen = true;
        try
        {
            var selected = await ChooseCommandAsync(editorMenu);
            if (selected == null || windowClosed || ActivePrecisionPane != null) return;
            // Re-resolve before invoking: a plugin refresh can replace menu items while searching.
            var current = CommandSearchItems(editorMenu.Items.OfType<MenuItem>(), "").FirstOrDefault(entry =>
                ReferenceEquals(entry.Menu, selected));
            if (current != null && ControlAutomationPeer.CreatePeerForElement(selected) is IInvokeProvider invoke)
                invoke.Invoke();
        }
        finally { commandSearchOpen = false; }
    }

    private static IEnumerable<SearchCommand> CommandSearchItems(IEnumerable<MenuItem> items, string category)
    {
        foreach (var item in items)
        {
            if (!item.IsVisible || !item.IsEnabled || !item.IsEffectivelyEnabled ||
                item.Name == "FindCommandMenu" || item.Header is not string raw) continue;
            var title = raw.Replace("__", "\u0001").Replace("_", "").Replace("\u0001", "_").Trim().TrimEnd('…', '.');
            if (title.Length == 0) continue;
            if (item.ItemCount > 0)
            {
                string nested = category.Length > 0 ? $"{category} / {title}" : title;
                foreach (var entry in CommandSearchItems(item.Items.OfType<MenuItem>(), nested))
                    yield return entry;
            }
            else if (item.Command?.CanExecute(item.CommandParameter) != false)
                yield return new SearchCommand(item, title, category.Length > 0 ? category : "Editor");
        }
    }

    private async Task<MenuItem> ChooseCommandAsync(Menu editorMenu)
    {
        var picker = new Window
        {
            Title = "Find Command", Width = 520, Height = 480, MinWidth = 350, MinHeight = 300,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var search = new TextBox { PlaceholderText = "Search commands by name or menu", MaxLength = 96 };
        AutomationProperties.SetName(search, "Search commands");
        var results = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<SearchCommand>((entry, _) =>
            {
                if (entry == null) return null;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                var label = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = entry.Title, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = entry.Category, FontSize = 11, Opacity = .72,
                            TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                };
                var shortcut = new TextBlock
                {
                    Text = entry.Shortcut, FontSize = 11, Opacity = .72, VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(label);
                row.Children.Add(shortcut);
                Grid.SetColumn(shortcut, 1);
                AutomationProperties.SetName(row, $"{entry.Title}, {entry.Category}");
                return row;
            }),
        };
        AutomationProperties.SetName(results, "Command results");
        var empty = new TextBlock { Text = "No available commands match.", IsVisible = false, Opacity = .78 };
        var run = new Button { Content = "Run command", HorizontalAlignment = HorizontalAlignment.Right };
        void Refresh()
        {
            var query = (search.Text ?? "").Trim();
            var terms = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            static bool Contains(string value, string term) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
            var matches = CommandSearchItems(editorMenu.Items.OfType<MenuItem>(), "")
                .Where(entry => terms.All(term => Contains(entry.Title, term) || Contains(entry.Category, term)))
                .OrderBy(entry => query.Length == 0 || entry.Title.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0 :
                    entry.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1 :
                    terms.All(term => Contains(entry.Title, term)) ? 2 : 3)
                .ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            results.ItemsSource = matches;
            results.SelectedIndex = matches.Length > 0 ? 0 : -1;
            empty.IsVisible = matches.Length == 0;
            run.IsEnabled = matches.Length > 0;
        }
        void Activate()
        {
            if (results.SelectedItem is SearchCommand entry) picker.Close(entry.Menu);
        }

        search.TextChanged += (_, _) => Refresh();
        run.Click += (_, _) => Activate();
        results.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual target &&
                (target is ListBoxItem || target.FindAncestorOfType<ListBoxItem>() != null))
                Activate();
        };
        picker.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None) return;
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                picker.Close();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Activate();
            }
            else if (search.IsKeyboardFocusWithin && results.ItemCount > 0 && e.Key is Key.Down or Key.Up)
            {
                e.Handled = true;
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, results.ItemCount - 1);
                results.ScrollIntoView(results.SelectedItem);
            }
        }, RoutingStrategies.Tunnel);
        picker.Opened += (_, _) => search.Focus();

        var layout = new DockPanel { Margin = new Thickness(12) };
        search.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(search, Dock.Top);
        run.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(run, Dock.Bottom);
        DockPanel.SetDock(empty, Dock.Top);
        layout.Children.Add(search);
        layout.Children.Add(run);
        layout.Children.Add(empty);
        layout.Children.Add(results);
        picker.Content = layout;
        Refresh();
        return await picker.ShowDialog<MenuItem>(this);
    }
}
