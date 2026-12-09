// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EditorThemeParityTests
{
    [Fact]
    public void Reads_Original_WinForms_Theme_And_Saves_Compatible_Atomic_Json()
    {
        using var scratch = new Scratch();
        string old = scratch.File("legacy.json");
        string current = scratch.File("unified.json");
        File.WriteAllText(old, """
            { "version": 1, "colors": { "Window": "#1B1419", "text": " #FFF0F5 " } }
            """);
        var imported = EditorThemePreferences.Load(current, old);
        Assert.Equal("#1B1419", EditorThemePalette.Hex(imported[EditorThemeRole.Window]));
        Assert.Equal("#FFF0F5", EditorThemePalette.Hex(imported[EditorThemeRole.Text]));
        Assert.Equal(EditorThemePalette.Black[EditorThemeRole.Border], imported[EditorThemeRole.Border]);

        imported.Write(current);
        using var json = JsonDocument.Parse(File.ReadAllText(current));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        var colors = json.RootElement.GetProperty("colors");
        Assert.Equal(EditorThemePalette.Roles.Count, colors.EnumerateObject().Count());
        Assert.Equal("#1B1419", colors.GetProperty("window").GetString());
        Assert.True(EditorThemePalette.Read(current).SameColors(imported));
        Assert.Equal(2, Directory.GetFiles(scratch.Path).Length);
    }

    [Theory]
    [InlineData("{\"version\":2,\"colors\":{}}")]
    [InlineData("{\"version\":1,\"colors\":{\"window\":\"#FFFFFF\",\"WINDOW\":\"#CBCBCB\"}}")]
    [InlineData("{\"version\":1,\"colors\":{\"window\":\"#80FFFFFF\"}}")]
    [InlineData("{\"version\":1,\"colors\":{\"unused\":\"#FFFFFF\"}}")]
    public void Rejects_Invalid_Or_Incompatible_Theme(string input)
    {
        using var scratch = new Scratch();
        string path = scratch.File("invalid.json");
        File.WriteAllText(path, input);
        Assert.Throws<InvalidDataException>(() => EditorThemePalette.Read(path));
        Assert.True(EditorThemePreferences.Load(path).SameColors(EditorThemePalette.Black));
    }

    [Fact]
    public void File_Read_Is_Bounded()
    {
        using var scratch = new Scratch();
        string path = scratch.File("oversize.json");
        File.WriteAllBytes(path, new byte[64 * 1024 + 1]);
        Assert.Throws<InvalidDataException>(() => EditorThemePalette.Read(path));
    }

    [AvaloniaFact]
    public async Task Preview_Updates_Resources_But_Invalid_Inputs_Disable_Apply_And_Cancel_Restores_Previous()
    {
        using var scratch = new Scratch();
        var window = new MainWindow();
        window.Show();
        var prior = EditorThemePalette.Presets[0].Palette;
        window.ApplyEditorTheme(prior);
        try
        {
            string path = scratch.File("theme.json");
            var lifetime = window.EditEditorThemeAsync(path);
            var dialog = Assert.Single(window.OwnedWindows);
            var preset = Find<ComboBox>(dialog, "Theme preset");
            preset.SelectedIndex = 3;
            Dispatcher.UIThread.RunJobs();
            var preview = EditorThemePalette.Presets[2].Palette;
            Assert.True(window.CurrentEditorTheme.SameColors(preview));
            Assert.Equal(preview[EditorThemeRole.Accent],
                Assert.IsType<SolidColorBrush>(window.Resources["GmpdtThemeAccent"]).Color);
            Assert.Equal(preview[EditorThemeRole.Window],
                Assert.IsType<SolidColorBrush>(window.Background).Color);
            Assert.Equal(preview[EditorThemeRole.Window],
                Assert.IsType<SolidColorBrush>(dialog.Background).Color);
            Assert.False(File.Exists(path));

            var invalid = Find<TextBox>(dialog, "Window and menus hex color");
            invalid.Text = "#bad";
            Dispatcher.UIThread.RunJobs();
            Assert.False(Button(dialog, "Apply").IsEnabled);
            Assert.False(Button(dialog, "Export…").IsEnabled);
            Assert.True(window.CurrentEditorTheme.SameColors(preview));
            Click(dialog, "Cancel");
            await lifetime;
            Assert.True(window.CurrentEditorTheme.SameColors(prior));
            Assert.False(File.Exists(path));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Apply_Persists_Custom_Theme_And_Reset_Is_Only_Preview_Until_Applied()
    {
        using var scratch = new Scratch();
        var window = new MainWindow();
        window.Show();
        window.ApplyEditorTheme(EditorThemePalette.Black);
        try
        {
            string path = scratch.File("settings/theme.json");
            var lifetime = window.EditEditorThemeAsync(path);
            var dialog = Assert.Single(window.OwnedWindows);
            Find<TextBox>(dialog, "Window and menus hex color").Text = "#105090";
            Dispatcher.UIThread.RunJobs();
            Assert.True(Button(dialog, "Apply").IsEnabled);
            Assert.False(File.Exists(path));
            Click(dialog, "Apply");
            await lifetime;

            var applied = window.CurrentEditorTheme;
            Assert.True(EditorThemePalette.Read(path).SameColors(applied));
            Assert.Equal("#105090", EditorThemePalette.Hex(applied[EditorThemeRole.Window]));

            lifetime = window.EditEditorThemeAsync(path);
            dialog = Assert.Single(window.OwnedWindows);
            Click(dialog, "Reset to Black");
            Assert.True(window.CurrentEditorTheme.SameColors(EditorThemePalette.Black));
            Assert.True(EditorThemePalette.Read(path).SameColors(applied));
            Click(dialog, "Cancel");
            await lifetime;
            Assert.True(window.CurrentEditorTheme.SameColors(applied));
        }
        finally { window.Close(); }
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        Assert.Single(window.GetLogicalDescendants().OfType<T>(), x => AutomationProperties.GetName(x) == name);

    private static Button Button(Window window, string label) =>
        Assert.Single(window.GetLogicalDescendants().OfType<Button>(), x => Equals(x.Content, label));

    private static void Click(Window window, string label)
    {
        Button(window, label).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Scratch : IDisposable
    {
        internal string Path { get; } = Directory.CreateTempSubdirectory("gmpdt-theme-tests-").FullName;
        internal string File(string name) => System.IO.Path.Combine(Path, name);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
