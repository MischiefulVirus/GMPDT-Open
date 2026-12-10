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

    private static void SaveLayoutAs(MainWindow editor, string name)
    {
        Click(editor, "Save Layout");
        var dialog = Assert.Single(editor.OwnedWindows, window => window.Title == "Save Layout");
        dialog.GetLogicalDescendants().OfType<TextBox>().Single().Text = name;
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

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
    public void IndividualPaneSwitchesReclaimRowsAndTheLastSwitchReleasesTheWholeColumn()
    {
        var editor = Show();
        try
        {
            var inspector = editor.FindControl<Grid>("InspectorPanel");
            var parent = (Grid)inspector.Parent;
            var layers = Panel(editor.FindControl<ListBox>("LayerList"));
            var history = Panel(editor.FindControl<ListBox>("HistoryList"));
            var colors = inspector.Children.Single(child => Grid.GetRow(child) == 2);
            var doc = editor.FindControl<DocumentView>("View").Document;
            int snapshot = doc.HI;
            parent.ColumnDefinitions[4].Width = new GridLength(348);

            Click(editor, "Show History");
            Click(editor, "Show Colors");
            Assert.True(layers.IsVisible);
            Assert.False(history.IsVisible);
            Assert.False(colors.IsVisible);
            Assert.Single(inspector.RowDefinitions);
            Assert.Equal(0, Grid.GetRow(layers));
            Assert.Equal(348, parent.ColumnDefinitions[4].Width.Value);

            Click(editor, "Show Layers");
            Assert.False(editor.StudioInspectorVisible);
            Assert.False(inspector.IsVisible);
            Assert.Empty(inspector.RowDefinitions);
            Assert.Equal(0, parent.ColumnDefinitions[3].Width.Value);
            Assert.Equal(0, parent.ColumnDefinitions[4].Width.Value);

            Click(editor, "Show Layers");
            Assert.True(editor.StudioInspectorVisible);
            Assert.Single(inspector.RowDefinitions);
            Assert.Same(layers, Panel(editor.FindControl<ListBox>("LayerList")));
            Assert.Equal(348, parent.ColumnDefinitions[4].Width.Value);
            Click(editor, "Show Layers");
            Click(editor, "Show Inspector");
            Assert.Equal(3, inspector.RowDefinitions.Count);
            Assert.All(inspector.Children, panel => Assert.True(panel.IsVisible));

            // Movement skips a hidden pane instead of appearing to do nothing.
            Click(editor, "Show Layers");
            Click(editor, "Move Colors Up");
            Assert.Equal(0, Grid.GetRow(colors));
            Click(editor, "Reset Panel Positions");
            Assert.Equal(3, inspector.RowDefinitions.Count);
            Assert.Equal(0, Grid.GetRow(history));
            Assert.True(layers.IsVisible);

            Assert.Equal(snapshot, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { editor.Close(); }
    }

    [AvaloniaFact]
    public void HiddenAndFloatedPanesRoundTripWithoutEmptyDocksOrDuplicateControls()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-pane-visibility-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = Show(path);
            try
            {
                var inspector = first.FindControl<Grid>("InspectorPanel");
                var layers = Panel(first.FindControl<ListBox>("LayerList"));
                Click(first, "Float Layers");
                Assert.Same(layers, Assert.Single(first.OwnedWindows).Content);
                Click(first, "Show Layers");
                Assert.Empty(first.OwnedWindows);
                Assert.Same(inspector, layers.Parent);
                Assert.False(layers.IsVisible);
                Click(first, "Show Layers");
                Assert.Same(inspector, layers.Parent);
                Assert.True(layers.IsVisible);

                Click(first, "Float Layers");
                Click(first, "Show History");
                Click(first, "Show Colors");
                Assert.False(inspector.IsVisible);
                Assert.True(first.StudioInspectorVisible); // Layers is still visible in its own window.
                SaveLayoutAs(first, "Floating layers");
                var saved = new StudioProfileStore(path).Find("Floating layers");
                Assert.Equal(5, saved.HiddenPanels); // History and Colors
                Assert.Equal(2, saved.FloatingPanels); // Layers
            }
            finally { first.Close(); }

            var reopened = Show(path);
            try
            {
                var inspector = reopened.FindControl<Grid>("InspectorPanel");
                Assert.True(inspector.IsVisible);
                Assert.Equal(3, inspector.RowDefinitions.Count); // The default startup stays intact.
                Click(reopened, "Floating layers");
                Assert.False(inspector.IsVisible);
                Assert.Empty(inspector.RowDefinitions);
                var host = Assert.Single(reopened.OwnedWindows);
                Assert.Equal("GMPDT — Layers", host.Title);
                host.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.True(inspector.IsVisible);
                Assert.Single(inspector.RowDefinitions);
                Click(reopened, "Show Inspector");
                Click(reopened, "Show Inspector");
                Assert.Single(inspector.RowDefinitions); // The group switch keeps the chosen subset.
                Assert.True(Panel(reopened.FindControl<ListBox>("LayerList")).IsVisible);
            }
            finally { reopened.Close(); }
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void ShowAllRestoresMissingPanesWithoutResettingPlacementOrAWorkingFloat()
    {
        var editor = Show();
        try
        {
            var inspector = editor.FindControl<Grid>("InspectorPanel");
            var workspace = (Grid)inspector.Parent;
            var layers = Panel(editor.FindControl<ListBox>("LayerList"));
            var history = Panel(editor.FindControl<ListBox>("HistoryList"));
            var colors = inspector.Children.Single(c => Grid.GetRow(c) == 2);
            var doc = editor.FindControl<DocumentView>("View").Document;
            int undo = doc.HI;
            Click(editor, "Photoshop-inspired editing"); // Colors / History / Layers
            Click(editor, "Swap Tools and Inspector");
            workspace.ColumnDefinitions[0].Width = new GridLength(374);
            Click(editor, "Float Layers");
            var floatHost = Assert.Single(editor.OwnedWindows);
            Click(editor, "Show History");
            Assert.Single(inspector.RowDefinitions);
            Click(editor, "Show All Inspector Panels");
            Assert.Same(floatHost, Assert.Single(editor.OwnedWindows));
            Assert.Same(layers, floatHost.Content);
            Assert.Equal(0, Grid.GetColumn(inspector));
            Assert.Equal(374, workspace.ColumnDefinitions[0].Width.Value);
            Assert.Equal((0, 1), (Grid.GetRow(colors), Grid.GetRow(history)));
            Assert.Equal(2, inspector.RowDefinitions.Count);
            Assert.True(history.IsVisible);

            Click(editor, "Show Inspector");
            Assert.Empty(editor.OwnedWindows);
            Click(editor, "Show History");
            Assert.Single(inspector.RowDefinitions);
            Assert.True(history.IsVisible);
            Assert.False(layers.IsVisible || colors.IsVisible);
            Click(editor, "Show All Inspector Panels");
            Assert.Equal((0, 1, 2), (Grid.GetRow(colors), Grid.GetRow(history), Grid.GetRow(layers)));
            Assert.Equal(374, workspace.ColumnDefinitions[0].Width.Value);

            Click(editor, "Show Colors");
            Click(editor, "FireAlpaca-inspired drawing");
            Assert.Equal((0, 1, 2), (Grid.GetRow(layers), Grid.GetRow(colors), Grid.GetRow(history)));
            Assert.All(inspector.Children, panel => Assert.True(panel.IsVisible));
            Assert.True(Shortcuts(editor)!.IsVisible);
            Assert.Equal(undo, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { editor.Close(); }
    }

    [AvaloniaFact]
    public void MissingOrInvalidVisibilityMaskKeepsLegacyPanesAndAllHiddenProfilesCanRecover()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-legacy-visibility-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """
                {"version":1,"profiles":[
                  {"name":"Old","toolsVisible":true,"inspectorVisible":true,"toolsWidth":100,"inspectorWidth":312},
                  {"name":"Invalid","toolsVisible":true,"inspectorVisible":true,"toolsWidth":100,"inspectorWidth":340,"hiddenPanels":99},
                  {"name":"All hidden","toolsVisible":true,"inspectorVisible":true,"toolsWidth":100,"inspectorWidth":372,"hiddenPanels":7,"floatingPanels":7}
                ]}
                """);
            var editor = Show(path);
            try
            {
                var inspector = editor.FindControl<Grid>("InspectorPanel");
                var workspace = (Grid)inspector.Parent;
                foreach (var (name, width) in new[] { ("Old", 312), ("Invalid", 340) })
                {
                    Click(editor, "All hidden");
                    Assert.False(inspector.IsVisible);
                    Assert.Empty(inspector.RowDefinitions);
                    Assert.Empty(editor.OwnedWindows); // Hidden wins over conflicting floating flags.
                    Click(editor, name);
                    Assert.True(inspector.IsVisible);
                    Assert.Equal(width, workspace.ColumnDefinitions[4].Width.Value);
                    Assert.Equal(3, inspector.RowDefinitions.Count);
                }
                Click(editor, "All hidden");
                Click(editor, "Show All Inspector Panels");
                Assert.Equal(372, workspace.ColumnDefinitions[4].Width.Value);
                Assert.Equal(3, inspector.RowDefinitions.Count);
            }
            finally { editor.Close(); }
        }
        finally { File.Delete(path); }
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
                SaveLayoutAs(first, "My drawing desk");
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
