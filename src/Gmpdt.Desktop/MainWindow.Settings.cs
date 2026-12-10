// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Window settingsWindow;
    private Border settingsSidebar;
    private ListBox settingsCategories;
    private Window SettingsDialogOwner => settingsWindow is { IsVisible: true } ? settingsWindow : this;

    private async void OnOpenSettings(object sender, RoutedEventArgs e) =>
        await ShowEditorSettingsAsync();

    private async void OnOpenUpdateSettings(object sender, RoutedEventArgs e) =>
        await ShowEditorSettingsAsync("updates");

    internal async Task ShowEditorSettingsAsync(string page = "interface")
    {
        if (windowClosed) return;
        if (settingsWindow != null)
        {
            SelectPage(page);
            settingsWindow.Activate();
            return;
        }

        var window = new Window
        {
            Title = "Settings", Width = 668, Height = 515, MinWidth = 490, MinHeight = 385,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var categories = new ListBox { Name = "SettingsCategories" };
        AutomationProperties.SetName(categories, "Settings categories");
        var content = new ContentControl { Name = "SettingsPageContent", HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var scroll = new ScrollViewer { Content = content, Padding = new Thickness(20, 16) };
        var sidebar = new Border { Child = categories, Padding = new Thickness(4), BorderThickness = new Thickness(0, 0, 1, 0) };
        var split = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("166,*"),
            Children = { sidebar, scroll },
        };
        Grid.SetColumn(scroll, 1);
        var close = new Button { Content = "Close", MinWidth = 82, HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true };
        close.Click += (_, _) => window.Close();
        var footer = new Border { Padding = new Thickness(10, 8), Child = close };
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(split);
        window.Content = root;

        var sections = new (string Id, string Name, string Icon, Func<Control> Build)[]
        {
            ("interface", "User Interface", "Workspace Panels", () => BuildInterfaceSettingsPage(window)),
            ("pen", "Pen & Tablet", "Paintbrush", () => BuildPenSettingsPage(window)),
            ("graphics", "Graphics", "Graphics Diagnostics", () => BuildGraphicsSettingsPage(window)),
            ("updates", "Updates", "Check for Updates", () => BuildUpdateSettingsPage(window)),
            ("recovery", "Recovery", "History", () => BuildRecoverySettingsPage(window)),
            ("plugins", "Plugins", "Manage Plugins", () => BuildPluginSettingsPage(window)),
            ("automation", "Automation", "Automation", () => BuildAutomationSettingsPage()),
        };

        foreach (var section in sections)
        {
            var symbol = OriginalMenuIcon(EditorIcons.Get(section.Icon));
            symbol.Width = symbol.Height = 17;
            var entryLabel = new TextBlock { Text = section.Name, VerticalAlignment = VerticalAlignment.Center };
            var item = new ListBoxItem
            {
                Tag = section.Id,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { symbol, entryLabel } },
            };
            AutomationProperties.SetName(item, section.Name);
            categories.Items.Add(item);
        }

        var pages = new Control[sections.Length];
        categories.SelectionChanged += (_, _) =>
        {
            int index = categories.SelectedIndex;
            if ((uint)index >= sections.Length) return;
            var section = sections[index];
            content.Content = pages[index] ??= SettingsSection(section.Name, section.Build());
            scroll.Offset = default;
        };

        settingsWindow = window;
        settingsSidebar = sidebar;
        settingsCategories = categories;
        RefreshSettingsTheme(CurrentEditorTheme);
        SelectPage(page);
        window.Opened += (_, _) => categories.Focus();
        try { await window.ShowDialog(this); }
        finally
        {
            settingsWindow = null;
            settingsSidebar = null;
            settingsCategories = null;
            recoverySettingsToggle = null;
            localMcpSettingsToggle = null;
        }
    }

    private void SelectPage(string id)
    {
        if (settingsCategories == null) return;
        var target = settingsCategories.Items.OfType<ListBoxItem>().FirstOrDefault(item => Equals(item.Tag, id));
        settingsCategories.SelectedItem = target ?? settingsCategories.Items[0];
    }

    private void RefreshSettingsTheme(EditorThemePalette palette)
    {
        if (settingsWindow == null) return;
        SetThemeResources(settingsWindow, palette);
        settingsSidebar.Background = new SolidColorBrush(palette[EditorThemeRole.Surface]);
        settingsSidebar.BorderBrush = new SolidColorBrush(palette[EditorThemeRole.Border]);
    }

    private static Control SettingsSection(string title, Control body) =>
        new StackPanel
        {
            Spacing = 14,
            Children = { new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.SemiBold }, body },
        };

    private static StackPanel SettingsStack(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 11 };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private static TextBlock SettingsDescription(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static Button SettingsAction(string label, Func<Task> action)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private Control BuildInterfaceSettingsPage(Window owner)
    {
        var presets = EditorThemePalette.Presets;
        var themes = new ComboBox
        {
            ItemsSource = new[] { "Default · Black" }.Concat(presets.Select(preset => preset.Name)).Append("Custom theme").ToArray(),
            MinWidth = 208, HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(themes, "Theme preset");
        var apply = new Button { Content = "Apply Theme" };
        var selection = new WrapPanel { Children = { themes, apply } };
        themes.Margin = new Thickness(0, 0, 8, 0);

        EditorThemePalette Selection() => themes.SelectedIndex switch
        {
            0 => EditorThemePalette.Black,
            var index when index > 0 && index <= presets.Count => presets[index - 1].Palette,
            _ => null,
        };

        void Sync()
        {
            var index = Enumerable.Range(0, presets.Count)
                .FirstOrDefault(i => CurrentEditorTheme.SameColors(presets[i].Palette), -1);
            themes.SelectedIndex = CurrentEditorTheme.SameColors(EditorThemePalette.Black) ? 0
                : index >= 0 ? index + 1 : presets.Count + 1;
            apply.IsEnabled = false;
        }

        themes.SelectionChanged += (_, _) =>
            apply.IsEnabled = Selection() is { } selected && !CurrentEditorTheme.SameColors(selected);
        apply.Click += async (_, _) =>
        {
            if (Selection() is not { } selected) return;
            try
            {
                if (EditorThemePreferences.StartupPath is not { } path)
                    throw new IOException("A local settings folder could not be resolved.");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                selected.Write(path);
                ApplyEditorTheme(selected);
                Sync();
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                await Dialogs.Info(owner, "Could not save theme", error.Message);
            }
        };
        Sync();
        return SettingsStack(
            SettingsDescription("Choose the editor’s colors or customize the individual colors."),
            selection,
            SettingsAction("Customize / Import / Export Theme…", async () =>
            {
                await EditEditorThemeAsync(EditorThemePreferences.StartupPath, owner);
                Sync();
            }),
            SettingsDescription("Change or reset shortcuts for editor commands and tools."),
            SettingsAction("Keyboard Shortcuts…", () => ShowEditorShortcutsAsync(owner)));
    }

    private Control BuildGraphicsSettingsPage(Window owner) => SettingsStack(
        SettingsDescription("See the active display backend, interface renderer, and effect acceleration."),
        SettingsAction("Graphics Diagnostics…", () => UiRendererDiagnostics.ShowAsync(owner,
            () => EffectComputeTelemetry.Shared.Describe(Environment.GetEnvironmentVariable("GMPDT_GPU_EFFECTS")))));

    private Control BuildPluginSettingsPage(Window owner) => SettingsStack(
        SettingsDescription("Install or manage trusted plugins. Loaded plugin effects still appear in Effects."),
        SettingsAction("Manage Plugins…", () => ShowManagePluginsAsync(DefaultPluginManagerContext(), owner)),
        SettingsAction("Install Plugin From Folder…", () => PickPluginFolderAsync(owner)),
        SettingsDescription("Add image import and export formats with data-only codec packs. These never run plugin code."),
        SettingsAction("Image Codec Packs…", () => ShowImageCodecPacksAsync(owner)));

    private CheckBox localMcpSettingsToggle;
    private Control BuildAutomationSettingsPage()
    {
        var toggle = new CheckBox { Content = "Enable local MCP control", IsChecked = automation != null };
        localMcpSettingsToggle = toggle;
        toggle.Click += (_, _) => SetLocalMcpEnabled(toggle.IsChecked == true);
        return SettingsStack(toggle, SettingsDescription(
            "Lets local automation clients control this editor session. Off by default. It does not stay enabled after restarting."));
    }
}