// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private async Task ManageStudioLayoutProfilesAsync()
    {
        var store = EnsureStudioProfiles();
        if (store == null)
        {
            await Dialogs.Info(this, "Manage Layouts", "Layout profiles are unavailable on this system.");
            return;
        }

        var profiles = new ListBox();
        AutomationProperties.SetName(profiles, "Saved workspace layouts");
        var empty = new TextBlock { Text = "Save a layout from the Studio menu to see it here.", TextWrapping = TextWrapping.Wrap };
        var rename = new Button { Content = "Rename…" };
        var remove = new Button { Content = "Delete…" };
        var close = new Button { Content = "Close", IsCancel = true };
        var buttons = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 4,
            Children = { rename, remove, close },
        };
        var dialog = new Window
        {
            Title = "Manage Layouts", Width = 420, Height = 320, MinWidth = 300, MinHeight = 215,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Content = new Grid
            {
                Margin = new Thickness(14), RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 8,
                Children = { profiles, empty, buttons },
            },
        };
        Grid.SetRow(buttons, 1);

        void Refresh(string keep = null)
        {
            var names = store.Load().Select(profile => profile.Name).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            profiles.ItemsSource = names;
            profiles.SelectedItem = keep;
            if (profiles.SelectedIndex < 0 && names.Length > 0) profiles.SelectedIndex = 0;
            empty.IsVisible = names.Length == 0;
            profiles.IsVisible = names.Length > 0;
            RefreshStudioProfileEntries();
        }

        void UpdateButtons() => rename.IsEnabled = remove.IsEnabled = profiles.SelectedItem is string;
        profiles.SelectionChanged += (_, _) => UpdateButtons();
        close.Click += (_, _) => dialog.Close();
        rename.Click += async (_, _) =>
        {
            if (profiles.SelectedItem is not string name) return;
            string replacement = await Dialogs.Prompt(dialog, "Rename Layout", "New layout name", name);
            if (replacement == null || !dialog.IsVisible) return;
            try
            {
                if (!store.Rename(name, replacement)) throw new InvalidOperationException("The saved layout is no longer available.");
                Refresh(replacement.Trim());
            }
            catch (Exception error) { await Dialogs.Info(dialog, "Could not rename layout", error.Message); }
        };
        remove.Click += async (_, _) =>
        {
            if (profiles.SelectedItem is not string name ||
                !await Dialogs.Confirm(dialog, "Delete Layout?", $"Delete the saved layout “{name}”?") || !dialog.IsVisible) return;
            try
            {
                store.Delete(name);
                Refresh();
            }
            catch (Exception error) { await Dialogs.Info(dialog, "Could not delete layout", error.Message); }
        };

        Refresh();
        UpdateButtons();
        await dialog.ShowDialog(this);
    }
}
