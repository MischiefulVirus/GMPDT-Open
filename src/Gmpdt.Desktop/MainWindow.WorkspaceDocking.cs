// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Styling;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed record WorkspacePanel(char Key, string Name, Control Control, RowDefinition Row, int Flag);
    private WorkspacePanel[] workspacePanels = Array.Empty<WorkspacePanel>();
    private string workspacePanelOrder = "HLC";
    private bool studioSidesSwapped;
    private readonly Dictionary<char, Window> floatingStudioPanels = new();

    private void InitializeWorkspaceDocking()
    {
        if (studioInspectorPanel is not Grid inspector || inspector.RowDefinitions.Count != 3) return;
        var captions = new[] { "History", "Layers", "Colors" };
        var panels = new WorkspacePanel[3];
        for (int i = 0; i < panels.Length; ++i)
        {
            var original = inspector.Children.SingleOrDefault(child => Grid.GetRow(child) == i);
            if (original == null) return;
            panels[i] = new WorkspacePanel("HLC"[i], captions[i], original, inspector.RowDefinitions[i], 1 << i);
        }
        workspacePanels = panels;
    }

    private MenuItem BuildWorkspaceDockingMenu()
    {
        var menu = new MenuItem { Header = "_Arrange Panels" };
        AutomationProperties.SetName(menu, "Arrange Panels");
        menu.Items.Add(CreateItem("_Swap Tools and Inspector", "Swap Tools and Inspector",
            () => SetStudioSidesSwapped(!studioSidesSwapped)));
        var reset = CreateItem("Reset _Panel Positions", "Reset Panel Positions", ResetWorkspaceDocking);
        menu.Items.Add(reset);
        studioShowShortcutsItem = CreateCheckItem("Show Illustration _Shortcuts", "Show Illustration Shortcuts", IllustrationShortcutsVisible);
        studioShowShortcutsItem.Click += (_, _) =>
        {
            SetIllustrationQuickToolsVisible(!IllustrationShortcutsVisible);
            Avalonia.Threading.Dispatcher.UIThread.Post(SyncStudioMenuState);
        };
        menu.Items.Add(studioShowShortcutsItem);
        if (workspacePanels.Length == 0) return menu;
        menu.Items.Add(new Separator());

        foreach (var panel in workspacePanels)
        {
            var group = new MenuItem { Header = panel.Name };
            AutomationProperties.SetName(group, "Arrange " + panel.Name);
            var up = CreateItem("Move _Up", "Move " + panel.Name + " Up", () => MoveWorkspacePanel(panel.Key, -1));
            var down = CreateItem("Move _Down", "Move " + panel.Name + " Down", () => MoveWorkspacePanel(panel.Key, 1));
            var floating = CreateCheckItem("_Float Panel", "Float " + panel.Name, false);
            floating.Click += (_, _) => SetWorkspacePanelFloating(panel.Key,
                !floatingStudioPanels.ContainsKey(panel.Key));
            void Update()
            {
                int index = workspacePanelOrder.IndexOf(panel.Key);
                floating.IsEnabled = studioInspectorVisible;
                floating.IsChecked = floatingStudioPanels.ContainsKey(panel.Key);
                up.IsEnabled = index > 0;
                down.IsEnabled = index < workspacePanelOrder.Length - 1;
            }
            group.SubmenuOpened += (_, _) => Update();
            menu.SubmenuOpened += (_, _) => Update();
            group.Items.Add(up);
            group.Items.Add(down);
            group.Items.Add(floating);
            menu.Items.Add(group);
        }
        return menu;
    }

    private void SetStudioSidesSwapped(bool swapped)
    {
        if (studioLayoutGrid == null || swapped == studioSidesSwapped) return;
        studioToolsWidth = ReadColumnWidth(studioToolsColumn, studioToolsWidth);
        studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, studioInspectorWidth);
        studioSidesSwapped = swapped;

        int tool = swapped ? 4 : 0, inspect = swapped ? 0 : 4;
        int toolSplitter = swapped ? 3 : 1, inspectSplitter = swapped ? 1 : 3;
        studioToolsColumn = studioLayoutGrid.ColumnDefinitions[tool];
        studioInspectorColumn = studioLayoutGrid.ColumnDefinitions[inspect];
        studioToolsSplitterColumn = studioLayoutGrid.ColumnDefinitions[toolSplitter];
        studioInspectorSplitterColumn = studioLayoutGrid.ColumnDefinitions[inspectSplitter];
        Grid.SetColumn(studioToolsPanel, tool);
        Grid.SetColumn(studioInspectorPanel, inspect);
        if (studioToolsSplitter != null) Grid.SetColumn(studioToolsSplitter, toolSplitter);
        if (studioInspectorSplitter != null) Grid.SetColumn(studioInspectorSplitter, inspectSplitter);

        ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter, studioToolsPanel,
            studioToolsVisible, studioToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
        ApplyDockedInspectorVisibility();
    }

    private void ApplyDockedInspectorVisibility()
    {
        if (studioInspectorColumn == null) return;
        bool docked = workspacePanels.Length == 0 || floatingStudioPanels.Count < workspacePanels.Length;
        ApplySide(studioInspectorColumn, studioInspectorSplitterColumn, studioInspectorSplitter, studioInspectorPanel,
            studioInspectorVisible && docked, studioInspectorWidth, DefaultInspectorMinWidth, DefaultInspectorMaxWidth);
    }

    private string WorkspacePanelOrderKey() => workspacePanelOrder;
    private int FloatingWorkspacePanelMask() =>
        workspacePanels.Where(panel => floatingStudioPanels.ContainsKey(panel.Key)).Sum(panel => panel.Flag);

    private void MoveWorkspacePanel(char key, int delta)
    {
        var order = workspacePanelOrder.ToCharArray();
        int index = Array.IndexOf(order, key), target = index + delta;
        if (index < 0 || target < 0 || target >= order.Length) return;
        (order[index], order[target]) = (order[target], order[index]);
        SetWorkspacePanelOrder(new string(order));
    }

    private void SetWorkspacePanelOrder(string requestedOrder)
    {
        workspacePanelOrder = StudioProfile.NormalizeInspectorOrder(requestedOrder);
        if (workspacePanels.Length == 0 || studioInspectorPanel is not Grid inspector) return;
        inspector.RowDefinitions.Clear();
        foreach (char key in workspacePanelOrder)
        {
            if (floatingStudioPanels.ContainsKey(key)) continue;
            var item = workspacePanels.Single(panel => panel.Key == key);
            Grid.SetRow(item.Control, inspector.RowDefinitions.Count);
            inspector.RowDefinitions.Add(item.Row);
        }
    }

    private void ResetWorkspaceDocking()
    {
        RedockAllStudioPanels();
        SetStudioSidesSwapped(false);
        SetWorkspacePanelOrder("HLC");
    }

    private void RedockAllStudioPanels()
    {
        studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, studioInspectorWidth);
        foreach (var window in floatingStudioPanels.Values.ToArray()) window.Close();
        ApplyDockedInspectorVisibility();
    }

    private void RestoreFloatingWorkspacePanels(int mask)
    {
        foreach (var panel in workspacePanels)
            if ((mask & panel.Flag) != 0) SetWorkspacePanelFloating(panel.Key, true);
    }

    private void SetWorkspacePanelFloating(char key, bool floating)
    {
        if (floatingStudioPanels.TryGetValue(key, out var existing))
        {
            if (!floating) existing.Close();
            else existing.Activate();
            return;
        }
        if (!floating || !IsVisible || windowClosed || !studioInspectorVisible || studioInspectorPanel is not Grid inspector)
            return;
        var item = workspacePanels.FirstOrDefault(panel => panel.Key == key);
        if (item == null || !inspector.Children.Contains(item.Control)) return;
        studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, studioInspectorWidth);

        var host = new Window
        {
            Title = "GMPDT — " + item.Name,
            Width = Math.Max(300, studioInspectorWidth),
            Height = Math.Max(225, item.Control.Bounds.Height),
            MinWidth = 260,
            MinHeight = 145,
            FontSize = FontSize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        ConfigureStudioPanelHostStyles(host);
        SetThemeResources(host, CurrentEditorTheme);
        bool released = false;
        void Redock()
        {
            if (released) return;
            released = true;
            studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, studioInspectorWidth);
            host.Content = null;
            floatingStudioPanels.Remove(key);
            if (windowClosed) return;
            inspector.Children.Add(item.Control);
            SetWorkspacePanelOrder(workspacePanelOrder);
            ApplyDockedInspectorVisibility();
        }

        host.Closed += (_, _) => Redock();
        inspector.Children.Remove(item.Control);
        try
        {
            host.Content = item.Control;
            floatingStudioPanels.Add(key, host);
            host.Show(this);
        }
        catch
        {
            // If this compositor refuses an auxiliary window, do not strand the
            // only copy of this editor control in an unattached visual tree.
            Redock();
            if (host.IsVisible) host.Close();
            return;
        }
        SetWorkspacePanelOrder(workspacePanelOrder);
        ApplyDockedInspectorVisibility();
    }

    private void ThemeFloatingStudioPanels(EditorThemePalette theme)
    {
        foreach (var host in floatingStudioPanels.Values) SetThemeResources(host, theme);
    }

    private static void ConfigureStudioPanelHostStyles(Window host)
    {
        static DynamicResourceExtension Theme(string name) => new("GmpdtTheme" + name);
        host.Styles.Add(new Style(selector => selector.OfType<TextBlock>().Class("workspaceHeader"))
        {
            Setters =
            {
                new Setter(Layoutable.HeightProperty, 29d),
                new Setter(TextBlock.PaddingProperty, new Thickness(9, 6, 0, 0)),
                new Setter(TextBlock.BackgroundProperty, Theme("Raised")),
                new Setter(TextBlock.FontWeightProperty, Avalonia.Media.FontWeight.Bold),
            },
        });
        host.Styles.Add(new Style(selector => selector.OfType<ListBox>().Class("workspaceList"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Theme("Window")),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
            },
        });
        host.Styles.Add(new Style(selector => selector.OfType<Button>().Class("workspaceAction"))
        {
            Setters =
            {
                new Setter(Layoutable.WidthProperty, 30d),
                new Setter(Layoutable.HeightProperty, 29d),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.BackgroundProperty, Avalonia.Media.Brushes.Transparent),
            },
        });
    }
}
