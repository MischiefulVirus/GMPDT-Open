// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly FilePickerFileType EditorThemeFileType = new("GMPDT theme (*.json)")
        {
            Patterns = new[] { "*.json" },
        };

        internal EditorThemePalette CurrentEditorTheme { get; private set; } = EditorThemePalette.Black;
        private bool editingEditorTheme;

        private void InitializeEditorTheme() => ApplyEditorTheme(EditorThemePreferences.LoadStartup());

        private async void OnEditEditorTheme(object sender, RoutedEventArgs e) =>
            await EditEditorThemeAsync(EditorThemePreferences.StartupPath);

        internal void ApplyEditorTheme(EditorThemePalette palette, Window dialog = null)
        {
            CurrentEditorTheme = palette;
            SetThemeResources(this, palette);
            ThemeFloatingStudioPanels(palette);
            if (dialog != null) SetThemeResources(dialog, palette);
        }

        private static void SetThemeResources(Window target, EditorThemePalette palette)
        {
            foreach (var role in EditorThemePalette.Roles)
                target.Resources["GmpdtTheme" + role] = new SolidColorBrush(palette[role]);
            // Assign explicitly for a window whose root still has its original literal style.
            target.SetCurrentValue(BackgroundProperty, new SolidColorBrush(palette[EditorThemeRole.Window]));
            target.SetCurrentValue(ForegroundProperty, new SolidColorBrush(palette[EditorThemeRole.Text]));
        }

        internal async Task EditEditorThemeAsync(string startupPath)
        {
            if (editingEditorTheme || windowClosed) return;
            editingEditorTheme = true;
            var original = CurrentEditorTheme;
            bool saved = false;
            try
            {
                await ShowEditorThemeDialogAsync(startupPath, original, () => saved = true);
            }
            finally
            {
                if (!saved) ApplyEditorTheme(original);
                editingEditorTheme = false;
            }
        }

        private async Task ShowEditorThemeDialogAsync(string startupPath, EditorThemePalette original, Action saved)
        {
            var dialog = new Window
            {
                Title = "GMPDT Theme", Width = 470, SizeToContent = SizeToContent.Height, MaxHeight = 720,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, CanResize = false,
            };

            var preset = new ComboBox
            {
                Width = 250,
                ItemsSource = new[] { "Choose a preset…" }
                    .Concat(EditorThemePalette.Presets.Select(x => x.Name)).ToArray(),
                SelectedIndex = 0,
            };
            AutomationProperties.SetName(preset, "Theme preset");
            var fields = new Dictionary<EditorThemeRole, TextBox>();
            var chips = new Dictionary<EditorThemeRole, Button>();
            var rows = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("155,*"),
                RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", EditorThemePalette.Roles.Count + 2))),
                RowSpacing = 7,
            };

            void AddRow(int row, string label, Control input)
            {
                if (label != null)
                {
                    var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetRow(caption, row);
                    rows.Children.Add(caption);
                }
                Grid.SetRow(input, row);
                Grid.SetColumn(input, 1);
                if (label == null)
                {
                    Grid.SetColumn(input, 0);
                    Grid.SetColumnSpan(input, 2);
                }
                rows.Children.Add(input);
            }

            AddRow(0, "Theme preset", preset);
            foreach (var role in EditorThemePalette.Roles)
            {
                string label = role switch
                {
                    EditorThemeRole.Window => "Window and menus",
                    EditorThemeRole.Surface => "Panels and toolbars",
                    EditorThemeRole.Raised => "Headers and hover",
                    EditorThemeRole.Canvas => "Canvas surround",
                    EditorThemeRole.Muted => "Secondary text",
                    _ => role.ToString(),
                };
                var field = new TextBox { Width = 134 };
                var chip = new Button { Content = "Pick…", Width = 74, HorizontalContentAlignment = HorizontalAlignment.Center };
                AutomationProperties.SetName(field, label + " hex color");
                AutomationProperties.SetName(chip, "Pick " + label.ToLowerInvariant() + " color");
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                pair.Children.Add(field);
                pair.Children.Add(chip);
                fields.Add(role, field);
                chips.Add(role, chip);
                AddRow((int)role + 1, label, pair);
            }

            var import = new Button { Content = "Import…" };
            var export = new Button { Content = "Export…" };
            var reset = new Button { Content = "Reset to Black" };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            actions.Children.Add(import);
            actions.Children.Add(export);
            actions.Children.Add(reset);
            AddRow(EditorThemePalette.Roles.Count + 1, null, actions);

            var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 70 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 70 };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(status, "Theme status");
            var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
            footer.Children.Add(status);
            Grid.SetColumn(apply, 1);
            Grid.SetColumn(cancel, 2);
            footer.Children.Add(apply);
            footer.Children.Add(cancel);
            var layout = new StackPanel { Margin = new Thickness(14), Spacing = 12 };
            layout.Children.Add(rows);
            layout.Children.Add(footer);
            dialog.Content = new ScrollViewer { Content = layout };

            EditorThemePalette validPalette = original;
            bool updating = false;
            bool closed = false;
            dialog.Closed += (_, _) => closed = true;

            void Preview()
            {
                if (updating || closed || windowClosed) return;
                var colors = new Color[EditorThemePalette.Roles.Count];
                foreach (var role in EditorThemePalette.Roles)
                {
                    if (!EditorThemePalette.TryParseColor(fields[role].Text, out colors[(int)role]))
                    {
                        status.Text = "Use a hex color such as #202020.";
                        apply.IsEnabled = export.IsEnabled = false;
                        return;
                    }
                }

                validPalette = new EditorThemePalette(colors);
                updating = true;
                try
                {
                    for (int i = 0; i < EditorThemePalette.Presets.Count; i++)
                    {
                        if (!validPalette.SameColors(EditorThemePalette.Presets[i].Palette)) continue;
                        preset.SelectedIndex = i + 1;
                        break;
                    }
                    if (preset.SelectedIndex > 0 &&
                        !validPalette.SameColors(EditorThemePalette.Presets[preset.SelectedIndex - 1].Palette))
                        preset.SelectedIndex = 0;
                }
                finally { updating = false; }

                foreach (var role in EditorThemePalette.Roles)
                {
                    var color = validPalette[role];
                    chips[role].Background = new SolidColorBrush(color);
                    chips[role].Foreground = (color.R * 299 + color.G * 587 + color.B * 114) < 128000
                        ? Brushes.White : Brushes.Black;
                }
                status.Text = "";
                apply.IsEnabled = export.IsEnabled = true;
                ApplyEditorTheme(validPalette, dialog);
            }

            void Populate(EditorThemePalette palette)
            {
                if (closed || windowClosed) return;
                updating = true;
                try
                {
                    foreach (var role in EditorThemePalette.Roles)
                        fields[role].Text = EditorThemePalette.Hex(palette[role]);
                }
                finally { updating = false; }
                Preview();
            }

            preset.SelectionChanged += (_, _) =>
            {
                if (!updating && preset.SelectedIndex > 0)
                    Populate(EditorThemePalette.Presets[preset.SelectedIndex - 1].Palette);
            };
            foreach (var role in EditorThemePalette.Roles)
            {
                fields[role].TextChanged += (_, _) => Preview();
                chips[role].Click += async (_, _) =>
                {
                    var color = validPalette[role];
                    var chosen = await Dialogs.ColorPicker(dialog, System.Drawing.Color.FromArgb(color.R, color.G, color.B),
                        "Choose Theme Color");
                    if (!closed && !windowClosed && chosen is { } value)
                        fields[role].Text = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
                };
            }
            reset.Click += (_, _) => Populate(EditorThemePalette.Black);
            import.Click += async (_, _) =>
            {
                try
                {
                    var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Import Theme", AllowMultiple = false, FileTypeFilter = new[] { EditorThemeFileType },
                    });
                    if (files.Count == 0) return;
                    using var file = files[0];
                    if (closed || windowClosed) return;
                    var path = file.TryGetLocalPath() ?? throw new IOException("Choose a theme file on this computer.");
                    Populate(EditorThemePalette.Read(path));
                }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error))
                {
                    if (!closed && !windowClosed) await Dialogs.Info(dialog, "Could not import theme", error.Message);
                }
            };
            export.Click += async (_, _) =>
            {
                if (!export.IsEnabled) return;
                var toExport = validPalette;
                try
                {
                    using var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = "Export Theme", SuggestedFileName = "GMPDT Theme.json", DefaultExtension = "json",
                        FileTypeChoices = new[] { EditorThemeFileType },
                    });
                    if (file == null || closed || windowClosed) return;
                    var path = file.TryGetLocalPath() ?? throw new IOException("Choose a location on this computer.");
                    if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".json";
                    toExport.Write(path);
                }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error))
                {
                    if (!closed && !windowClosed) await Dialogs.Info(dialog, "Could not export theme", error.Message);
                }
            };
            apply.Click += async (_, _) =>
            {
                if (!apply.IsEnabled || closed || windowClosed) return;
                try
                {
                    if (string.IsNullOrWhiteSpace(startupPath)) throw new IOException("No configuration folder is available.");
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(startupPath))!);
                    validPalette.Write(startupPath);
                    saved();
                    dialog.Close();
                }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error))
                {
                    if (!closed && !windowClosed) await Dialogs.Info(dialog, "Could not save theme", error.Message);
                }
            };
            cancel.Click += (_, _) => dialog.Close();

            Populate(original);
            await dialog.ShowDialog(this);
        }
    }
}
