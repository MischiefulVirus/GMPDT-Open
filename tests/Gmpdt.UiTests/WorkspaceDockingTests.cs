// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class WorkspaceDockingTests
{
    private static MainWindow Show(string path = null)
    {
        var editor = new MainWindow();
        if (path != null) editor.StudioProfiles = new StudioProfileStore(path);
        editor.InitializeStudioLayout();
        editor.Show();
        Dispatcher.UIThread.RunJobs();
        using var frame = editor.CaptureRenderedFrame();
        return editor;
    }

    private static void Click(MainWindow editor, string name)
    {
        var menu = editor.GetLogicalDescendants().OfType<Menu>().First();
        var item = AllItems(menu.Items.OfType<MenuItem>())
            .Single(control => AutomationProperties.GetName(control) == name);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static IEnumerable<MenuItem> AllItems(IEnumerable<MenuItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in AllItems(item.Items.OfType<MenuItem>())) yield return child;
        }
    }

    private static Control Panel(ListBox list) => list.GetLogicalAncestors().OfType<DockPanel>().First();

    [AvaloniaFact]
    public void SwappingSidesCarriesTheExistingPanelsAndTheirWidths()
    {
        var editor = Show();
        try
        {
            var tools = editor.FindControl<DockPanel>("ToolsPanel");
            var inspector = editor.FindControl<Grid>("InspectorPanel");
            var parent = (Grid)tools.Parent;
            var canvas = editor.FindControl<DocumentView>("View");
            var document = canvas.Document;
            parent.ColumnDefinitions[0].Width = new GridLength(155);
            parent.ColumnDefinitions[4].Width = new GridLength(325);

            Click(editor, "Swap Tools and Inspector");
            Assert.Equal(4, Grid.GetColumn(tools));
            Assert.Equal(0, Grid.GetColumn(inspector));
            Assert.Equal(155, parent.ColumnDefinitions[4].Width.Value);
            Assert.Equal(325, parent.ColumnDefinitions[0].Width.Value);
            Assert.Same(document, canvas.Document);

            Click(editor, "Reset Panel Positions");
            Assert.Equal(0, Grid.GetColumn(tools));
            Assert.Equal(4, Grid.GetColumn(inspector));
            Assert.Equal(155, parent.ColumnDefinitions[0].Width.Value);
            Assert.False(document.Dirty);
        }
        finally { editor.Close(); }
    }

    [AvaloniaFact]
    public void FloatMovesTheRealLayerControlsAndClosingRedocksInNewOrder()
    {
        var editor = Show();
        try
        {
            var layers = editor.FindControl<ListBox>("LayerList");
            var layersPanel = Panel(layers);
            var inspector = editor.FindControl<Grid>("InspectorPanel");
            var doc = editor.FindControl<DocumentView>("View").Document;
            int history = doc.HI;

            Click(editor, "Move Layers Up");
            Assert.Equal(0, Grid.GetRow(layersPanel));
            Assert.Same(inspector, layersPanel.Parent);
            Click(editor, "Float Layers");
            var host = Assert.Single(editor.OwnedWindows);
            Assert.Same(layersPanel, host.Content);
            Assert.Same(layers, editor.FindControl<ListBox>("LayerList"));
            Assert.DoesNotContain(layersPanel, inspector.Children);
            Assert.Equal(2, inspector.RowDefinitions.Count);
            using (var frame = host.CaptureRenderedFrame()) Assert.NotNull(frame);

            host.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(editor.OwnedWindows);
            Assert.Same(inspector, layersPanel.Parent);
            Assert.Equal(0, Grid.GetRow(layersPanel));
            Assert.Equal(3, inspector.RowDefinitions.Count);
            Assert.Equal(history, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { editor.Close(); }
    }

    [AvaloniaFact]
    public void IllustrationShortcutsCanBeToggledWithoutResettingPanelsAndRestoredByName()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-shortcuts-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // A profile written by a previous version doesn't have a shortcut setting.
            File.WriteAllText(path, """
                {"version":1,"profiles":[{"name":"Plain","toolsVisible":true,"inspectorVisible":true,
                "toolsWidth":100,"inspectorWidth":276}]}
                """);
            var first = Show(path);
            try
            {
                var tools = first.FindControl<DockPanel>("ToolsPanel");
                var layout = (Grid)tools.Parent;
                Click(first, "Swap Tools and Inspector");
                layout.ColumnDefinitions[4].Width = new GridLength(163);
                Click(first, "Float Layers");
                var floatingLayers = Assert.Single(first.OwnedWindows);
                Click(first, "Show Illustration Shortcuts");
                Assert.True(Shortcuts(first)!.IsVisible);
                Assert.Equal(4, Grid.GetColumn(tools));
                Assert.Equal(163, layout.ColumnDefinitions[4].Width.Value);
                Assert.Same(floatingLayers, Assert.Single(first.OwnedWindows));
                Assert.True(first.SaveStudioLayoutProfile("Paint"));
            }
            finally { first.Close(); }

            var reopened = Show(path);
            try
            {
                var document = reopened.FindControl<DocumentView>("View").Document;
                Assert.Null(Shortcuts(reopened)); // Named profiles are opt-in, even after restart.
                Click(reopened, "Paint");
                var strip = Shortcuts(reopened)!;
                Assert.True(strip.IsVisible);
                Assert.Contains(strip.Children.OfType<Button>(), item => Equals(item.Content, "Drawing Ruler…"));
                Click(reopened, "Plain");
                Assert.False(strip.IsVisible);
                Click(reopened, "Paint");
                Assert.Same(strip, Shortcuts(reopened));
                Assert.True(strip.IsVisible);
                Click(reopened, "Show Illustration Shortcuts");
                Assert.False(strip.IsVisible);
                Assert.False(document.Dirty);
            }
            finally { reopened.Close(); }
        }
        finally { File.Delete(path); }
    }

    private static WrapPanel Shortcuts(MainWindow editor) =>
        ((DockPanel)editor.Content).Children.OfType<WrapPanel>()
            .SingleOrDefault(panel => panel.Name == "IllustrationQuickTools");

    [AvaloniaFact]
    public void NamedProfileRestoresDockingAndFloatingButStartupStaysDefault()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-dock-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = Show(path);
            try
            {
                Click(first, "Swap Tools and Inspector");
                Click(first, "Move History Down");
                Click(first, "Float Colors");
                Assert.True(first.SaveStudioLayoutProfile("Painting"));
            }
            finally { first.Close(); }

            var editor = Show(path);
            try
            {
                var layers = editor.FindControl<ListBox>("LayerList");
                var panel = Panel(layers);
                var tools = editor.FindControl<DockPanel>("ToolsPanel");
                Assert.Empty(editor.OwnedWindows);
                Assert.Equal(0, Grid.GetColumn(tools));
                Assert.Equal(1, Grid.GetRow(panel));

                Assert.True(editor.ApplyStudioLayoutProfile("Painting"));
                Assert.Equal(4, Grid.GetColumn(tools));
                Assert.Equal(0, Grid.GetRow(panel));
                Assert.Equal("GMPDT — Colors", Assert.Single(editor.OwnedWindows).Title);
                editor.ShowWideCanvas();
                Assert.Empty(editor.OwnedWindows);
            }
            finally { editor.Close(); }
        }
        finally { File.Delete(path); }
    }
}
