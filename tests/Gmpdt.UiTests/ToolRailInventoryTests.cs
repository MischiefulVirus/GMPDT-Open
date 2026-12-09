// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ToolRailInventoryTests
{
    [AvaloniaFact]
    public void OriginalToolRailOrderAndCuratedShapeSlotsMatchWinForms()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var rail = window.FindControl<ListBox>("ToolBox")!;
            var items = rail.Items.OfType<ListBoxItem>().ToArray();
            // App.cs BuildTools + BuildUI: all non-shape tools and first 5 shapes.
            Assert.Equal(new[]
            {
                "Rectangle Select", "Ellipse Select", "Lasso Select", "Magic Wand",
                "Move Selected Pixels", "Move Selection", "Zoom", "Pan", "Paint Bucket", "Gradient",
                "Paintbrush", "Eraser", "Recolor", "Pencil", "Color Picker", "Pick Layer", "Smudge Brush",
                "Blur Brush", "Liquify Push", "Lasso Fill", "Lasso Eraser", "Eraser Bucket", "Selection Brush",
                "Ruler Anchor", "Clone Stamp", "Text", "Line", "Rectangle", "Rounded Rectangle", "Ellipse",
                "Freeform Shape",
            }, items.Select(item => AutomationProperties.GetName(item)));
            Assert.All(items, item => Assert.NotNull(Assert.IsType<Image>(item.Content).Source));

            var presets = window.FindControl<ComboBox>("ShapePreset")!;
            Assert.Equal(OriginalShapeGeometry.Names, presets.Items.OfType<ComboBoxItem>().Select(item => (string)item.Content));
            rail.SelectedItem = items.Single(item => AutomationProperties.GetName(item) == "Freeform Shape");
            window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
            Assert.Equal("Triangle", window.FindControl<TextBlock>("CurrentTool")!.Text);
            Assert.Equal("Rectangle", AutomationProperties.GetName((ListBoxItem)rail.SelectedItem));
            presets.SelectedIndex = 31;
            Assert.Equal("Heart", window.FindControl<TextBlock>("CurrentTool")!.Text);
            window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
            Assert.Equal("Line", window.FindControl<TextBlock>("CurrentTool")!.Text);
        }
        finally { window.Close(); }
    }
}
