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

    [AvaloniaFact]
    public void BuiltInStartersRedockExistingPanelsAndNeverWriteToTheProfileStore()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-starters-" + Guid.NewGuid().ToString("N") + ".json");
        var editor = Show(path);
        try
        {
            var tools = editor.FindControl<DockPanel>("ToolsPanel");
            var workspace = (Grid)tools.Parent;
            var inspector = editor.FindControl<Grid>("InspectorPanel");
            var layers = Panel(editor.FindControl<ListBox>("LayerList"));
            var history = Panel(editor.FindControl<ListBox>("HistoryList"));
            var colors = inspector.Children.Single(c => Grid.GetRow(c) == 2);
            var view = editor.FindControl<DocumentView>("View");
            var doc = view.Document;
            int undoPosition = doc.HI;
            Assert.Equal(100, workspace.ColumnDefinitions[0].Width.Value);
            Assert.Equal(0, Grid.GetRow(history));
            Assert.Null(Shortcuts(editor));

            var studio = editor.FindControl<Menu>("EditorMenu")!.Items.OfType<MenuItem>()
                .Single(item => AutomationProperties.GetName(item) == "Studio");
            var layouts = studio.Items.OfType<MenuItem>()
                .Single(item => AutomationProperties.GetName(item) == "Workspace Layouts");
            var starterMenu = layouts.Items.OfType<MenuItem>()
                .Single(item => AutomationProperties.GetName(item) == "Start from Preset");
            Assert.Equal(new[] { "FireAlpaca-inspired drawing", "Photoshop-inspired editing" },
                starterMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetName));

            Click(editor, "Swap Tools and Inspector");
            Click(editor, "Float Colors");
            Assert.Single(editor.OwnedWindows);
            Click(editor, "FireAlpaca-inspired drawing");
            Assert.Empty(editor.OwnedWindows);
            Assert.Equal(0, Grid.GetColumn(tools));
            Assert.Equal(4, Grid.GetColumn(inspector));
            Assert.Equal(144, workspace.ColumnDefinitions[0].Width.Value);
            Assert.Equal(320, workspace.ColumnDefinitions[4].Width.Value);
            Assert.Same(inspector, colors.Parent);
            Assert.Equal((0, 1, 2), (Grid.GetRow(layers), Grid.GetRow(colors), Grid.GetRow(history)));
            Assert.True(Shortcuts(editor)!.IsVisible);
            Click(editor, "Wide Canvas");
            Click(editor, "Photoshop-inspired editing");
            Assert.True(editor.StudioToolsVisible && editor.StudioInspectorVisible);
            Assert.Equal(64, workspace.ColumnDefinitions[0].Width.Value);
            Assert.Equal(300, workspace.ColumnDefinitions[4].Width.Value);
            Assert.Equal((0, 1, 2), (Grid.GetRow(colors), Grid.GetRow(history), Grid.GetRow(layers)));
            Assert.False(Shortcuts(editor)!.IsVisible);

            Click(editor, "Restore Defaults");
            Assert.Equal(100, workspace.ColumnDefinitions[0].Width.Value);
            Assert.Equal(276, workspace.ColumnDefinitions[4].Width.Value);
            Assert.Equal((0, 1, 2), (Grid.GetRow(history), Grid.GetRow(layers), Grid.GetRow(colors)));
            Assert.False(Shortcuts(editor)!.IsVisible);
            Assert.Same(doc, view.Document);
            Assert.Equal(undoPosition, doc.HI);
            Assert.False(doc.Dirty);
            Assert.False(File.Exists(path));
        }
        finally { editor.Close(); File.Delete(path); }
    }

    [AvaloniaFact]
    public void CustomizedStarterSavesByNameWithoutChangingBuiltInOrStartup()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-my-starter-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = Show(path);
            try
            {
                Click(first, "FireAlpaca-inspired drawing");
                var tools = first.FindControl<DockPanel>("ToolsPanel");
                var workspace = (Grid)tools.Parent;
                workspace.ColumnDefinitions[0].Width = new GridLength(166);
                Click(first, "Move Layers Down");
                Click(first, "Show Illustration Shortcuts");
                Click(first, "Save Layout");
                var dialog = Assert.Single(first.OwnedWindows);
                Assert.Equal("Save Layout", dialog.Title);
                dialog.GetLogicalDescendants().OfType<TextBox>().Single().Text = "My drawing desk";
                dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var saved = Assert.Single(new StudioProfileStore(path).Load());
                Assert.Equal("My drawing desk", saved.Name);
                Assert.Equal(166, saved.ToolsWidth);
                Assert.Equal("CLH", saved.InspectorOrder);
                Assert.False(saved.IllustrationShortcuts);

                Click(first, "FireAlpaca-inspired drawing");
                Assert.Equal(144, workspace.ColumnDefinitions[0].Width.Value);
                Assert.True(Shortcuts(first)!.IsVisible);
                Click(first, "My drawing desk");
                Assert.Equal(166, workspace.ColumnDefinitions[0].Width.Value);
                Assert.False(Shortcuts(first)!.IsVisible);
            }
            finally { first.Close(); }

            var reopened = Show(path);
            try
            {
                var workspace = (Grid)reopened.FindControl<DockPanel>("ToolsPanel").Parent;
                var layers = Panel(reopened.FindControl<ListBox>("LayerList"));
                Assert.Equal(100, workspace.ColumnDefinitions[0].Width.Value);
                Assert.Null(Shortcuts(reopened));
                Click(reopened, "My drawing desk");
                Assert.Equal(166, workspace.ColumnDefinitions[0].Width.Value);
                Assert.Equal(1, Grid.GetRow(layers));
                Assert.False(reopened.FindControl<DocumentView>("View").Document.Dirty);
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
