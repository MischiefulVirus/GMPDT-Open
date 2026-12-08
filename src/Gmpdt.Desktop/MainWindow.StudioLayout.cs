// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace PaintClone
{
    /// <summary>
    /// First real Studio layout surface for the Avalonia port. It keeps the familiar
    /// WinForms default arrangement (100px tools, 276px inspector) but turns the side
    /// panels into an explicit, toggleable workspace so the canvas can reclaim their
    /// space. Nothing here is persisted: layout state lives only for the window session.
    /// </summary>
    public sealed partial class MainWindow
    {
        private const double DefaultToolsWidth = 100;
        private const double DefaultToolsMinWidth = 55;
        private const double DefaultToolsMaxWidth = 225;
        private const double DefaultInspectorWidth = 276;
        private const double DefaultInspectorMinWidth = 260;
        private const double DefaultInspectorMaxWidth = 520;
        private const double SideSplitterWidth = 5;

        private Menu studioMenu;
        private Grid studioLayoutGrid;
        private ColumnDefinition studioToolsColumn;
        private ColumnDefinition studioToolsSplitterColumn;
        private ColumnDefinition studioInspectorSplitterColumn;
        private ColumnDefinition studioInspectorColumn;
        private GridSplitter studioToolsSplitter;
        private GridSplitter studioInspectorSplitter;
        private Control studioToolsPanel;
        private Control studioInspectorPanel;
        private MenuItem studioShowToolsItem;
        private MenuItem studioShowInspectorItem;

        private bool studioInitialized;
        private bool studioToolsVisible = true;
        private bool studioInspectorVisible = true;
        private double studioToolsWidth = DefaultToolsWidth;
        private double studioInspectorWidth = DefaultInspectorWidth;

        /// <summary>True once the Studio menu and panel hooks have been installed.</summary>
        public bool StudioLayoutInitialized => studioInitialized;

        /// <summary>Whether the Tools column is currently expanded.</summary>
        public bool StudioToolsVisible => studioToolsVisible;

        /// <summary>Whether the History/Layers/Colors inspector column is currently expanded.</summary>
        public bool StudioInspectorVisible => studioInspectorVisible;

        /// <summary>
        /// Installs the Studio menu and captures the live side-panel widths. Safe to call
        /// more than once; the first successful call wins so app startup stays idempotent.
        /// </summary>
        public void InitializeStudioLayout()
        {
            if (studioInitialized) return;
            if (!TryResolveStudioLayout()) return;

            studioToolsWidth = ReadColumnWidth(studioToolsColumn, DefaultToolsWidth);
            studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, DefaultInspectorWidth);
            studioToolsVisible = true;
            studioInspectorVisible = true;

            ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
                studioToolsPanel, true, studioToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
            ApplySide(studioInspectorColumn, studioInspectorSplitterColumn, studioInspectorSplitter,
                studioInspectorPanel, true, studioInspectorWidth, DefaultInspectorMinWidth, DefaultInspectorMaxWidth);

            BuildStudioMenu();
            studioInitialized = true;
            SyncStudioMenuState();
        }

        /// <summary>Expands or collapses the Tools column, preserving the user's width.</summary>
        public void SetStudioToolsVisible(bool visible)
        {
            if (!EnsureStudioLayout() || visible == studioToolsVisible)
            {
                SyncStudioMenuState();
                return;
            }

            if (!visible) studioToolsWidth = ReadColumnWidth(studioToolsColumn, studioToolsWidth);
            studioToolsVisible = visible;
            ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
                studioToolsPanel, visible, studioToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
            SyncStudioMenuState();
        }

        /// <summary>Expands or collapses the History/Layers/Colors column, preserving width.</summary>
        public void SetStudioInspectorVisible(bool visible)
        {
            if (!EnsureStudioLayout() || visible == studioInspectorVisible)
            {
                SyncStudioMenuState();
                return;
            }

            if (!visible) studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, studioInspectorWidth);
            studioInspectorVisible = visible;
            ApplySide(studioInspectorColumn, studioInspectorSplitterColumn, studioInspectorSplitter,
                studioInspectorPanel, visible, studioInspectorWidth, DefaultInspectorMinWidth, DefaultInspectorMaxWidth);
            SyncStudioMenuState();
        }

        /// <summary>Wide Canvas preset: collapses both side columns so the canvas fills the frame.</summary>
        public void ShowWideCanvas()
        {
            if (!EnsureStudioLayout()) return;
            SetStudioToolsVisible(false);
            SetStudioInspectorVisible(false);
            SyncStudioMenuState();
        }

        /// <summary>
        /// Restores the original WinForms layout: 100px tools, 276px inspector, the original
        /// min/max constraints, both panels visible and both splitters back in place.
        /// </summary>
        public void RestoreDefaultStudioLayout()
        {
            if (!EnsureStudioLayout()) return;

            studioToolsWidth = DefaultToolsWidth;
            studioInspectorWidth = DefaultInspectorWidth;
            studioToolsVisible = true;
            studioInspectorVisible = true;

            ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
                studioToolsPanel, true, DefaultToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
            ApplySide(studioInspectorColumn, studioInspectorSplitterColumn, studioInspectorSplitter,
                studioInspectorPanel, true, DefaultInspectorWidth, DefaultInspectorMinWidth, DefaultInspectorMaxWidth);
            SyncStudioMenuState();
        }

        private bool EnsureStudioLayout()
        {
            if (!studioInitialized) InitializeStudioLayout();
            return studioInitialized;
        }

        private bool TryResolveStudioLayout()
        {
            if (Content is not DockPanel dock) return false;

            studioMenu = dock.Children.OfType<Menu>().FirstOrDefault()
                ?? this.GetLogicalDescendants().OfType<Menu>().FirstOrDefault();

            studioLayoutGrid = this.GetLogicalDescendants().OfType<Grid>()
                .FirstOrDefault(grid => grid.ColumnDefinitions.Count == 5 &&
                    grid.Children.Any(child => child.Name == "ToolsPanel"));
            if (studioMenu == null || studioLayoutGrid == null) return false;

            studioToolsColumn = studioLayoutGrid.ColumnDefinitions[0];
            studioToolsSplitterColumn = studioLayoutGrid.ColumnDefinitions[1];
            studioInspectorSplitterColumn = studioLayoutGrid.ColumnDefinitions[3];
            studioInspectorColumn = studioLayoutGrid.ColumnDefinitions[4];

            studioToolsPanel = this.FindControl<Control>("ToolsPanel");
            studioInspectorPanel = this.FindControl<Control>("InspectorPanel");
            studioToolsSplitter = studioLayoutGrid.Children.OfType<GridSplitter>()
                .FirstOrDefault(splitter => Grid.GetColumn(splitter) == 1);
            studioInspectorSplitter = studioLayoutGrid.Children.OfType<GridSplitter>()
                .FirstOrDefault(splitter => Grid.GetColumn(splitter) == 3);

            return studioToolsPanel != null && studioInspectorPanel != null;
        }

        private static double ReadColumnWidth(ColumnDefinition column, double fallback)
        {
            if (column == null) return fallback;
            // The XAML defaults and the GridSplitter both keep these columns on absolute
            // pixel widths, so Width.Value is the width the user currently sees.
            if (column.Width.IsAbsolute && column.Width.Value > 0) return column.Width.Value;
            return fallback;
        }

        private static void ApplySide(ColumnDefinition panelColumn, ColumnDefinition splitterColumn,
            GridSplitter splitter, Control panel, bool visible, double width, double minWidth, double maxWidth)
        {
            if (visible)
            {
                // Restore constraints and the saved width before revealing the panel so the
                // canvas never sees a transient zero-width reflow.
                panelColumn.MinWidth = minWidth;
                panelColumn.MaxWidth = maxWidth;
                panelColumn.Width = new GridLength(Math.Clamp(width, minWidth, maxWidth));
                splitterColumn.Width = new GridLength(SideSplitterWidth);
            }
            else
            {
                // Collapse the panel and its companion splitter column. Dropping MinWidth is
                // what lets the canvas actually consume the freed pixels instead of a gap.
                panelColumn.MinWidth = 0;
                panelColumn.Width = new GridLength(0);
                splitterColumn.Width = new GridLength(0);
            }

            if (splitter != null) splitter.IsVisible = visible;
            if (panel != null) panel.IsVisible = visible;
        }

        private void BuildStudioMenu()
        {
            if (studioMenu == null) return;
            var items = studioMenu.Items;

            studioShowToolsItem = CreateCheckItem("Show _Tools", "Show Tools", studioToolsVisible);
            studioShowToolsItem.Click += (_, _) =>
            {
                SetStudioToolsVisible(!studioToolsVisible);
                // Re-assert the check mark after the menu finishes its own toggle handling.
                Dispatcher.UIThread.Post(SyncStudioMenuState);
            };

            studioShowInspectorItem = CreateCheckItem("Show _Inspector", "Show Inspector", studioInspectorVisible);
            studioShowInspectorItem.Click += (_, _) =>
            {
                SetStudioInspectorVisible(!studioInspectorVisible);
                Dispatcher.UIThread.Post(SyncStudioMenuState);
            };

            var wideCanvas = CreateItem("_Wide Canvas", "Wide Canvas", ShowWideCanvas);
            var restoreDefaults = CreateItem("_Restore Default Layout", "Restore Default Layout",
                RestoreDefaultStudioLayout);

            var studio = new MenuItem { Header = "_Studio" };
            AutomationProperties.SetName(studio, "Studio");
            studio.Items.Add(studioShowToolsItem);
            studio.Items.Add(studioShowInspectorItem);
            studio.Items.Add(new Separator());
            studio.Items.Add(wideCanvas);
            studio.Items.Add(restoreDefaults);

            // Place Studio directly before Help, matching the WinForms top-level order.
            int insertIndex = items.Count;
            for (int index = 0; index < items.Count; index++)
            {
                if (items[index] is MenuItem item && item.Header is string header &&
                    header.Replace("_", string.Empty) == "Help")
                {
                    insertIndex = index;
                    break;
                }
            }
            items.Insert(insertIndex, studio);
        }

        private static MenuItem CreateItem(string header, string name, Action activate)
        {
            var item = new MenuItem { Header = header };
            AutomationProperties.SetName(item, name);
            item.Click += (_, _) => activate();
            return item;
        }

        private static MenuItem CreateCheckItem(string header, string name, bool isChecked)
        {
            var item = CreateItem(header, name, () => { });
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = isChecked;
            return item;
        }

        private void SyncStudioMenuState()
        {
            if (studioShowToolsItem != null) studioShowToolsItem.IsChecked = studioToolsVisible;
            if (studioShowInspectorItem != null) studioShowInspectorItem.IsChecked = studioInspectorVisible;
        }
    }
}
