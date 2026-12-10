// SPDX-License-Identifier: GPL-3.0-or-later
using System;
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

public class StudioProfilesTests : IDisposable
{
    private readonly string root;
    private readonly string file;

    public StudioProfilesTests()
    {
        root = Path.Combine(Path.GetTempPath(), "gmpdt-studio-profiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        file = Path.Combine(root, "studio-profiles.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session(StudioProfileStore store)
        {
            Window = new MainWindow { StudioProfiles = store };
            Window.InitializeStudioLayout();
            Window.Show();
            Relayout();
        }

        public void Relayout()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public Grid LayoutGrid => Window.GetLogicalDescendants().OfType<Grid>()
            .First(grid => grid.ColumnDefinitions.Count == 5 &&
                           grid.Children.Any(child => child.Name == "ToolsPanel"));

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Saved_Profile_Reapplies_Visibility_And_Preserved_Widths()
    {
        using var s = new Session(new StudioProfileStore(file));
        var columns = s.LayoutGrid.ColumnDefinitions;

        // Simulate the widths a user leaves behind after dragging the splitters.
        columns[0].Width = new GridLength(180);
        columns[4].Width = new GridLength(340);
        s.Relayout();

        // Collapse the inspector, which should remember 340 for later.
        s.Window.SetStudioInspectorVisible(false);
        s.Relayout();

        Assert.True(s.Window.SaveStudioLayoutProfile("Focus"));
        Assert.True(File.Exists(file));

        s.Window.RestoreDefaultStudioLayout();
        s.Relayout();
        Assert.Equal(100, columns[0].Width.Value);
        Assert.Equal(276, columns[4].Width.Value);
        Assert.True(s.Window.StudioInspectorVisible);

        Assert.True(s.Window.ApplyStudioLayoutProfile("Focus"));
        s.Relayout();

        Assert.Equal(180, columns[0].Width.Value);
        Assert.True(s.Window.StudioToolsVisible);
        Assert.False(s.Window.StudioInspectorVisible);
        Assert.True(s.Window.FindControl<DockPanel>("ToolsPanel").IsVisible);
        Assert.False(s.Window.FindControl<Grid>("InspectorPanel").IsVisible);

        // Re-showing the inspector should use the width preserved when it was saved.
        s.Window.SetStudioInspectorVisible(true);
        s.Relayout();
        Assert.Equal(340, columns[4].Width.Value);
    }

    [AvaloniaFact]
    public void Applying_Missing_Profile_Reports_False_And_Leaves_Layout_Default()
    {
        using var s = new Session(new StudioProfileStore(file));
        var columns = s.LayoutGrid.ColumnDefinitions;

        Assert.False(s.Window.ApplyStudioLayoutProfile("Does Not Exist"));
        s.Relayout();

        Assert.Equal(100, columns[0].Width.Value);
        Assert.Equal(276, columns[4].Width.Value);
        Assert.True(s.Window.StudioToolsVisible);
        Assert.True(s.Window.StudioInspectorVisible);
    }

    [AvaloniaFact]
    public void Studio_Menu_Keeps_Top_Level_Items_And_Nests_Layout_Commands()
    {
        // Pre-seed a saved name so the menu is populated from disk at build time.
        new StudioProfileStore(file).Save(new StudioProfile("Bench", true, true, 100, 300));

        using var s = new Session(new StudioProfileStore(file));
        var menu = s.Window.GetLogicalDescendants().OfType<Menu>().First();
        var studio = menu.Items.OfType<MenuItem>()
            .Single(item => AutomationProperties.GetName(item) == "Studio");

        Assert.Equal(new[] { "Show Tools", "Show Inspector", "Wide Canvas", "Restore Default Layout" },
            studio.Items.OfType<MenuItem>().Select(item => AutomationProperties.GetName(item)).Take(4));

        var restore = Assert.Single(studio.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Restore Default Layout");
        var children = restore.Items.OfType<MenuItem>()
            .Select(item => AutomationProperties.GetName(item)).ToList();
        Assert.Contains("Restore Defaults", children);
        Assert.Contains("Save Layout", children);
        Assert.Contains("Manage Layouts", children);
        Assert.Contains("Bench", children);
    }

    [AvaloniaFact]
    public void ManageLayoutsRenamesAndDeletesThroughTheMenu()
    {
        var store = new StudioProfileStore(file);
        store.Save(new StudioProfile("Bench", true, true, 150, 340, true, "CLH", 3));
        using var s = new Session(store);
        var menu = s.Window.GetLogicalDescendants().OfType<Menu>().First();
        var studio = Assert.Single(menu.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Studio");
        var layouts = Assert.Single(studio.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Restore Default Layout");
        var manage = Assert.Single(layouts.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Manage Layouts");

        manage.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(s.Window.OwnedWindows);
        Click(dialog, "Rename…");
        var prompt = Assert.Single(dialog.OwnedWindows);
        Assert.Single(prompt.GetLogicalDescendants().OfType<TextBox>()).Text = "Painting";
        Click(prompt, "OK");

        Assert.Null(new StudioProfileStore(file).Find("Bench"));
        var renamed = new StudioProfileStore(file).Find("Painting");
        Assert.NotNull(renamed);
        Assert.Equal(340, renamed.InspectorWidth);
        Assert.Equal("CLH", renamed.InspectorOrder);
        Assert.Equal(3, renamed.FloatingPanels);
        Assert.Contains(layouts.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Painting");

        Click(dialog, "Delete…");
        Click(Assert.Single(dialog.OwnedWindows), "Cancel");
        Assert.NotNull(store.Find("Painting"));
        Click(dialog, "Delete…");
        Click(Assert.Single(dialog.OwnedWindows), "OK");
        Assert.Empty(new StudioProfileStore(file).Load());
        Assert.DoesNotContain(layouts.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Painting");
        Click(dialog, "Close");

        static void Click(Window owner, string label)
        {
            var button = Assert.Single(owner.GetLogicalDescendants().OfType<Button>(), item => Equals(item.Content, label));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void Store_Persists_Profile_To_Json_And_Reloads()
    {
        var store = new StudioProfileStore(file);
        Assert.True(store.Save(new StudioProfile("Work", true, false, 150, 320)));

        var reopened = new StudioProfileStore(file);
        var loaded = reopened.Load();
        Assert.Single(loaded);
        Assert.Equal("Work", loaded[0].Name);
        Assert.True(loaded[0].ToolsVisible);
        Assert.False(loaded[0].InspectorVisible);
        Assert.Equal(150, loaded[0].ToolsWidth);
        Assert.Equal(320, loaded[0].InspectorWidth);
    }

    [Fact]
    public void Saving_Same_Name_Replaces_The_Existing_Entry()
    {
        var store = new StudioProfileStore(file);
        store.Save(new StudioProfile("Shared", true, true, 120, 280));
        var replacement = new StudioProfile("shared", false, false, 210, 400);
        Assert.False(new StudioProfileStore(file).Save(replacement, replace: false));
        Assert.Equal(120, store.Find("Shared").ToolsWidth);
        store.Save(replacement);

        var loaded = store.Load();
        Assert.Single(loaded);
        Assert.Equal("shared", loaded[0].Name);
        Assert.False(loaded[0].ToolsVisible);
        Assert.Equal(210, loaded[0].ToolsWidth);
    }

    [Fact]
    public void RenameRejectsNameCollisionAndHandlesCaseChanges()
    {
        var store = new StudioProfileStore(file);
        store.Save(new StudioProfile("Paint", true, true, 140, 300));
        store.Save(new StudioProfile("Photo", false, true, 100, 340));
        Assert.Throws<ArgumentException>(() => store.Rename("Paint", " pHoTo "));
        Assert.True(store.Rename("paint", "PAINT"));
        Assert.False(store.Rename("Missing", "New"));

        Assert.Equal("PAINT", store.Find("Paint").Name);
        Assert.Equal(140, store.Find("Paint").ToolsWidth);
        Assert.Equal(340, store.Find("Photo").InspectorWidth);
    }

    [Fact]
    public void Save_Clamps_OutOfRange_And_NonFinite_Widths()
    {
        var store = new StudioProfileStore(file);
        store.Save(new StudioProfile("Huge", true, true, 9999, double.PositiveInfinity));

        var huge = store.Find("Huge");
        Assert.NotNull(huge);
        Assert.Equal(StudioProfileStore.MaxToolsWidth, huge.ToolsWidth);
        Assert.Equal(StudioProfileStore.DefaultInspectorWidth, huge.InspectorWidth);

        store.Save(new StudioProfile("Tiny", true, true, -10, double.NaN));
        var tiny = store.Find("Tiny");
        Assert.NotNull(tiny);
        Assert.Equal(StudioProfileStore.MinToolsWidth, tiny.ToolsWidth);
        Assert.Equal(StudioProfileStore.DefaultInspectorWidth, tiny.InspectorWidth);
    }

    [Fact]
    public void Save_Rejects_Blank_And_Overlong_Names()
    {
        var store = new StudioProfileStore(file);
        Assert.Throws<ArgumentException>(() => store.Save(new StudioProfile("   ", true, true, 100, 276)));
        Assert.Throws<ArgumentException>(() =>
            store.Save(new StudioProfile(new string('x', StudioProfileStore.MaxNameLength + 1), true, true, 100, 276)));
    }

    [Fact]
    public void Load_Clamps_OutOfRange_Numeric_Widths_And_Skips_Duplicate_And_Blank_Names()
    {
        File.WriteAllText(file, """
        {
          "version": 1,
          "profiles": [
            { "name": "Wide", "toolsVisible": true, "inspectorVisible": true, "toolsWidth": 9999, "inspectorWidth": -50 },
            { "name": "wide", "toolsVisible": false, "inspectorVisible": false, "toolsWidth": 120, "inspectorWidth": 300 },
            { "name": "   ", "toolsVisible": true, "inspectorVisible": true, "toolsWidth": 120, "inspectorWidth": 300 },
            { "name": "", "toolsVisible": true, "inspectorVisible": true, "toolsWidth": 120, "inspectorWidth": 300 }
          ]
        }
        """);

        var loaded = new StudioProfileStore(file).Load();
        var only = Assert.Single(loaded);
        Assert.Equal("Wide", only.Name);
        Assert.Equal(StudioProfileStore.MaxToolsWidth, only.ToolsWidth);
        Assert.Equal(StudioProfileStore.MinInspectorWidth, only.InspectorWidth);
    }

    [Fact]
    public void Corrupt_File_Falls_Back_To_Empty_And_Heals_On_Next_Save()
    {
        File.WriteAllText(file, "{ this is not valid json ");
        var store = new StudioProfileStore(file);

        Assert.Empty(store.Load());

        Assert.True(store.Save(new StudioProfile("Recovered", true, true, 100, 276)));
        Assert.Single(store.Load());
    }

    [Fact]
    public void Missing_File_Loads_Empty()
    {
        var store = new StudioProfileStore(Path.Combine(root, "missing.json"));
        Assert.Empty(store.Load());
    }

    [Fact]
    public void Oversized_File_Is_Rejected_Without_Unbounded_Read()
    {
        File.WriteAllBytes(file, new byte[1024 * 1024]);
        Assert.Empty(new StudioProfileStore(file).Load());
    }

    [Fact]
    public void Default_Store_Lives_Under_App_Local_Gmpdt_Folder()
    {
        var store = StudioProfileStore.CreateDefault();
        Assert.NotNull(store);
        Assert.EndsWith(Path.Combine("GMPDT", "studio-profiles.json"), store.FilePath);
    }
}
