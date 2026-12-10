// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class DropdownOptionPreviewTests
{
    private static OptionPreview VerifyRow(Control row, string label)
    {
        var grid = Assert.IsType<Grid>(row);
        Assert.Equal(label, Assert.Single(grid.Children.OfType<TextBlock>()).Text);
        var glyph = Assert.Single(grid.Children.OfType<OptionPreview>());
        Assert.False(glyph.IsHitTestVisible);
        Assert.False(glyph.Focusable);
        return glyph;
    }

    [AvaloniaFact]
    public void Blend_previews_show_real_overlap_without_changing_keyboard_selection()
    {
        var editor = new MainWindow();
        try
        {
            editor.Show();
            Dispatcher.UIThread.RunJobs();
            var modes = editor.FindControl<ComboBox>("BlendBox");
            Assert.Equal(Enum.GetNames<BlendMode>(), modes.Items.Cast<string>());
            var normal = VerifyRow(modes.ItemTemplate.Build("Normal"), "Normal");
            var multiply = VerifyRow(modes.ItemTemplate.Build("Multiply"), "Multiply");
            Assert.NotEqual(normal.Colors[1], multiply.Colors[1]);
            Assert.Equal(normal.Colors[0], multiply.Colors[0]);
            Assert.Equal(normal.Colors[2], multiply.Colors[2]);
            Assert.Equal(Color.FromUInt32(unchecked((uint)LayerBlending.Composite(
                unchecked((int)multiply.Colors[0].ToUInt32()), unchecked((int)multiply.Colors[2].ToUInt32()), .72f, BlendMode.Multiply))),
                multiply.Colors[1]);
            modes.Focus();
            editor.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Multiply", modes.SelectedItem);
            Assert.Equal(BlendMode.Multiply, editor.FindControl<DocumentView>("View").Document.Active.Blend);
            VerifyRow(modes.SelectionBoxItemTemplate.Build(modes.SelectedItem), "Multiply");
            using (editor.CaptureRenderedFrame()) { }
            var selected = Assert.Single(modes.GetVisualDescendants().OfType<OptionPreview>(),
                preview => preview.IsEffectivelyVisible);
            Assert.Equal(multiply.Colors[1], selected.Colors[1]);
            Assert.Equal("Blend mode", AutomationProperties.GetName(modes));
            modes.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            using (editor.CaptureRenderedFrame()) { }
            var row = Assert.IsType<ComboBoxItem>(modes.ContainerFromIndex((int)BlendMode.Multiply));
            Assert.Equal("Multiply", ControlAutomationPeer.CreatePeerForElement(row).GetName());
            modes.IsDropDownOpen = false;
        }
        finally
        {
            editor.ExecuteAutomation("close_tab", System.Text.Json.JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            editor.Close();
        }
    }

    [AvaloniaFact]
    public void Every_blend_mode_has_distinct_in_bounds_line_art()
    {
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mode in Enum.GetValues<BlendMode>())
        {
            Assert.True(signatures.Add(OptionPreview.BlendGlyphPath(mode)), mode.ToString());
            var glyph = OptionPreview.Blend(mode);
            Assert.NotNull(glyph.Shape);
            Assert.InRange(glyph.Shape.Bounds.Width, 5, 17);
            Assert.InRange(glyph.Shape.Bounds.Height, 4, 15);
            Assert.InRange(glyph.Shape.Bounds.Left, 0.75, 14);
            Assert.InRange(glyph.Shape.Bounds.Top, 0.75, 13);
            Assert.InRange(glyph.Shape.Bounds.Right, 4, 17);
            Assert.InRange(glyph.Shape.Bounds.Bottom, 5, 15.25);
        }
    }

    [AvaloniaFact]
    public void All_shape_options_keep_current_order_and_render_geometry_and_dash_patterns()
    {
        var editor = new MainWindow();
        try
        {
            editor.Show();
            editor.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var shapes = editor.FindControl<ComboBox>("ShapePreset");
            Assert.Equal(OriginalShapeGeometry.Names, shapes.Items.Cast<string>());
            foreach (string shapeName in shapes.Items.Cast<string>())
            {
                var preview = VerifyRow(shapes.ItemTemplate.Build(shapeName), shapeName);
                Assert.NotNull(preview.Shape);
                Assert.True(preview.Shape.Bounds.Width > 0 && preview.Shape.Bounds.Height > 0, shapeName);
            }
            shapes.SelectedIndex = 9;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Star", shapes.SelectedItem);
            VerifyRow(shapes.SelectionBoxItemTemplate.Build(shapes.SelectedItem), "Star");

            var lines = editor.FindControl<ComboBox>("LineStyle");
            Assert.Equal(new[] { "Solid line", "Dashed", "Dotted", "Dash dot", "Dash dot dot" }, lines.Items.Cast<string>());
            Assert.Null(VerifyRow(lines.ItemTemplate.Build("Solid line"), "Solid line").LinePattern);
            Assert.Equal(new double[] { 3, 1 }, VerifyRow(lines.ItemTemplate.Build("Dashed"), "Dashed").LinePattern.Dashes);
            Assert.Equal(new double[] { 1, 1 }, VerifyRow(lines.ItemTemplate.Build("Dotted"), "Dotted").LinePattern.Dashes);
            lines.SelectedIndex = 4;
            Assert.Equal(new double[] { 3, 1, 1, 1, 1, 1 },
                VerifyRow(lines.SelectionBoxItemTemplate.Build(lines.SelectedItem), "Dash dot dot").LinePattern.Dashes);
        }
        finally
        {
            editor.ExecuteAutomation("close_tab", System.Text.Json.JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            editor.Close();
        }
    }

    [AvaloniaFact]
    public void Palette_presets_keep_names_checkmarks_and_real_swatch_colors()
    {
        string store = Path.Combine(Path.GetTempPath(), "gmpdt-palette-previews-" + Guid.NewGuid().ToString("N"));
        var editor = new MainWindow { PaletteImportStore = new PaletteStore(store) };
        try
        {
            editor.Show();
            Dispatcher.UIThread.RunJobs();
            var button = editor.GetLogicalDescendants().OfType<Button>().Single(control => AutomationProperties.GetName(control) == "Palette");
            var items = Assert.IsType<MenuFlyout>(button.Flyout).ItemsSource.OfType<MenuItem>().ToArray();
            var solarized = items.Single(item => Equals(item.Header, "Professional palettes")).Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, "Solarized"));
            Assert.True(items[0].IsChecked);
            Assert.False(solarized.IsChecked);
            var glyph = VerifyRow(solarized.HeaderTemplate.Build(solarized.Header), "Solarized");
            var expected = PaletteLibrary.BuiltIns.Single(preset => preset.Name == "Solarized").Colors.Select(swatch =>
                Color.FromUInt32(unchecked((uint)swatch.Color.ToArgb()))).ToArray();
            Assert.Equal(5, glyph.Colors.Count);
            Assert.All(glyph.Colors, color => Assert.Contains(color, expected));
            Assert.Equal(expected[0], glyph.Colors[0]);
            Assert.Equal(expected[^1], glyph.Colors[^1]);
            Assert.Equal(MenuItemToggleType.CheckBox, solarized.ToggleType);
            Assert.Equal("Solarized", AutomationProperties.GetName(solarized));
            solarized.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.True(solarized.IsChecked);
            Assert.False(items[0].IsChecked);
            Assert.Equal("Solarized", editor.PaletteName);
            Assert.False(items.Single(item => Equals(item.Header, "Imported palettes")).IsEnabled);

            Directory.CreateDirectory(store);
            string external = Path.Combine(store, "Probe.hex");
            File.WriteAllText(external, "#112233\n#AABBCC\n");
            Assert.True(editor.TryImportPaletteFile(external, append: false, out var error), error);
            var imported = Assert.IsType<MenuFlyout>(button.Flyout).ItemsSource.OfType<MenuItem>()
                .Single(item => Equals(item.Header, "Imported palettes"));
            var preset = Assert.Single(imported.Items.OfType<MenuItem>());
            Assert.Equal("Probe", AutomationProperties.GetName(preset));
            Assert.True(preset.IsChecked);
            var importedGlyph = VerifyRow(preset.HeaderTemplate.Build(preset.Header), "Probe");
            Assert.Equal(new[] { Color.Parse("#112233"), Color.Parse("#AABBCC") }, importedGlyph.Colors);
        }
        finally
        {
            editor.ExecuteAutomation("close_tab", System.Text.Json.JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            editor.Close();
            if (Directory.Exists(store))
            {
                foreach (string file in Directory.EnumerateFiles(store)) File.Delete(file);
                Directory.Delete(store);
            }
        }
    }
}