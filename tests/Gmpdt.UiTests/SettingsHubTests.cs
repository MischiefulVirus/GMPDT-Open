// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class SettingsHubTests
{
    [AvaloniaFact]
    public async Task SettingsMenuOpensOneOwnedDialogWithCategorizedPreferences()
    {
        var editor = new MainWindow { ResolveInstalledUpdateBuild = () => null };
        editor.Show();
        try
        {
            var menu = editor.FindControl<MenuItem>("OpenSettingsMenu")!;
            Assert.True(menu.IsEnabled);
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(editor.OwnedWindows);
            Assert.Equal("Settings", dialog.Title);
            var nav = Assert.Single(dialog.GetLogicalDescendants().OfType<ListBox>(),
                list => list.Name == "SettingsCategories");
            Assert.Equal(new[] { "User Interface", "Pen & Tablet", "Graphics", "Updates", "Recovery", "Plugins", "Automation" },
                nav.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName));
            Assert.Equal(0, nav.SelectedIndex);
            using (var frame = dialog.CaptureRenderedFrame())
            {
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("GMPDT_TEST_SETTINGS_CAPTURE") is { Length: > 0 } output)
                    frame.Save(output, PngBitmapEncoderOptions.Default);
            }
            Assert.Contains(dialog.GetLogicalDescendants().OfType<ComboBox>(),
                control => AutomationProperties.GetName(control) == "Theme preset");

            await editor.ShowEditorSettingsAsync("plugins");
            Assert.Same(dialog, Assert.Single(editor.OwnedWindows));
            Assert.Contains(dialog.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Manage Plugins…"));
            nav.SelectedIndex = 2;
            Assert.Contains(dialog.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Graphics Diagnostics…"));
            nav.SelectedIndex = 6;
            var mcp = Assert.Single(dialog.GetLogicalDescendants().OfType<CheckBox>(),
                item => Equals(item.Content, "Enable local MCP control"));
            Assert.False(mcp.IsChecked);
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(editor.OwnedWindows);
        }
        finally { editor.Close(); }
    }

    [Fact]
    public void TenDistinctMitAdaptationsAreAddedWithoutChangingEarlierPresets()
    {
        string[] added =
        {
            "Nord",
            "Dracula",
            "Solarized Dark",
            "Ayu Mirage",
            "Tokyo Night Storm",
            "Rosé Pine Moon",
            "One Dark Pro",
            "Catppuccin Frappé",
            "Catppuccin Macchiato",
            "Catppuccin Mocha",
        };
        var presets = EditorThemePalette.Presets;
        Assert.Equal(17, presets.Count);
        Assert.Equal(new[] { "Cherry Blossom", "Willow", "Wisteria", "Yellow Rose", "Autumn Maple", "Snow", "Red Plum" },
            presets.Take(7).Select(item => item.Name));
        Assert.Equal(added, presets.Skip(7).Select(item => item.Name));
        Assert.Equal(17, presets.Select(item => item.Palette[EditorThemeRole.Window]).Distinct().Count());
        Assert.Equal("#000000", EditorThemePalette.Hex(EditorThemePalette.Black[EditorThemeRole.Window]));
    }
}