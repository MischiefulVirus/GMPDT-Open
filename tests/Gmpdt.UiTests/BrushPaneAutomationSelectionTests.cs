// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BrushPaneAutomationSelectionTests
{
    [AvaloniaFact]
    public void SelectingAcrossBuiltInCollectionsRevealsTheActiveBrush()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<ListBox>("BrushPaneList");
            var collection = window.FindControl<DockPanel>("BrushPane").GetVisualDescendants()
                .OfType<ComboBox>().First();
            var round = BrushPreset.Builtins.Single(preset => preset.Name == "Round");
            var watercolor = BrushPreset.Builtins.Single(preset => preset.Name == "Watercolor");

            Select(window, watercolor);
            Assert.Same(watercolor, window.CurrentBrush);
            Assert.Equal("Other brushes", collection.SelectedItem);
            Assert.Same(watercolor, Assert.IsType<ListBoxItem>(pane.SelectedItem).Tag);

            Select(window, round);
            Assert.Equal("Digital illustration", collection.SelectedItem);
            Assert.Same(round, Assert.IsType<ListBoxItem>(pane.SelectedItem).Tag);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SelectionPreservesMatchingSearchAndClearsOnlyAnExcludingSearch()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<ListBox>("BrushPaneList");
            var search = window.FindControl<DockPanel>("BrushPane").GetVisualDescendants()
                .OfType<TextBox>().Single(box => box.PlaceholderText == "Find a brush");
            var round = BrushPreset.Builtins.Single(preset => preset.Name == "Round");
            var watercolor = BrushPreset.Builtins.Single(preset => preset.Name == "Watercolor");
            search.Text = "Watercolor";
            Dispatcher.UIThread.RunJobs();

            Select(window, watercolor);
            Assert.Equal("Watercolor", search.Text);
            Assert.Same(watercolor, Assert.IsType<ListBoxItem>(pane.SelectedItem).Tag);

            Select(window, round);
            Assert.True(string.IsNullOrEmpty(search.Text));
            Assert.Same(round, Assert.IsType<ListBoxItem>(pane.SelectedItem).Tag);
        }
        finally { window.Close(); }
    }

    private static void Select(MainWindow window, BrushPreset preset) =>
        window.ExecuteAutomation("select_brush", JsonSerializer.SerializeToElement(new { name = preset.Name }));

    [AvaloniaFact]
    public void SelectingAnotherBrushInTheSameCollectionMovesThePaneHighlight()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<ListBox>("BrushPaneList");
            var family = AnimeBrushPresets.Collections[0];
            var first = family.Entries[0].Preset;
            var second = family.Entries[1].Preset;

            Select(first);
            Assert.Same(first, Assert.IsType<ListBoxItem>(pane.SelectedItem).Tag);
            var secondRow = pane.Items.OfType<ListBoxItem>().Single(row => ReferenceEquals(row.Tag, second));
            Select(second);
            Assert.Same(secondRow, pane.SelectedItem);
            Assert.StartsWith(second.Name, window.FindControl<TextBlock>("BrushPaneDetails").Text);

            void Select(BrushPreset preset) => window.ExecuteAutomation("select_brush",
                JsonSerializer.SerializeToElement(new { name = preset.Name }));
        }
        finally { window.Close(); }
    }
}
