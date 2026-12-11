// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
    /// space. Live layout state lasts for the window session; only profiles a user
    /// explicitly saves are written to disk, and none are applied automatically.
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
        private WrapPanel illustrationQuickTools;
        private bool IllustrationShortcutsVisible => illustrationQuickTools?.IsVisible == true;
        private MenuItem studioShowShortcutsItem;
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
        private MenuItem studioLayoutMenu;
        private readonly List<object> studioProfileMenuEntries = new();

        private StudioProfileStore studioProfiles;

        private bool studioInitialized;
        private bool studioToolsVisible = true;
        private bool studioInspectorVisible = true;
        private double studioToolsWidth = DefaultToolsWidth;
        private double studioInspectorWidth = DefaultInspectorWidth;

        /// <summary>True once the Studio menu and panel hooks have been installed.</summary>
        public bool StudioLayoutInitialized => studioInitialized;

        /// <summary>
        /// Store backing the named layout profiles. Assign a store before initialization to
        /// redirect it (for example, to a temporary file in tests).
        /// </summary>
        public StudioProfileStore StudioProfiles
        {
            get => studioProfiles;
            set => studioProfiles = value;
        }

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

            InitializeWorkspaceDocking();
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
            if (!visible) RedockAllStudioPanels();
            else if (hiddenWorkspacePanels == StudioProfile.AllInspectorPanels)
            {
                // All individual panes were hidden. Group Show must bring controls back.
                hiddenWorkspacePanels = 0;
                SetWorkspacePanelOrder(workspacePanelOrder);
            }
            ApplyDockedInspectorVisibility();
            SyncStudioMenuState();
        }

        /// <summary>Wide Canvas preset: collapses both side columns so the canvas fills the frame.</summary>
        public void ShowWideCanvas()
        {
            if (!EnsureStudioLayout()) return;
            SetIllustrationQuickToolsVisible(false);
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

            SetIllustrationQuickToolsVisible(false);
            ResetWorkspaceDocking();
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

        /// <summary>Optional roomier tools and layer panels. The startup layout stays unchanged.</summary>
        public void ApplyIllustrationWorkspace()
        {
            if (!EnsureStudioLayout()) return;
            SetIllustrationQuickToolsVisible(true);
            ResetWorkspaceDocking();
            studioToolsWidth = 132;
            studioInspectorWidth = 340;
            studioToolsVisible = studioInspectorVisible = true;
            ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
                studioToolsPanel, true, studioToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
            ApplySide(studioInspectorColumn, studioInspectorSplitterColumn, studioInspectorSplitter,
                studioInspectorPanel, true, studioInspectorWidth, DefaultInspectorMinWidth, DefaultInspectorMaxWidth);
            SyncStudioMenuState();
        }

        private void SetIllustrationQuickToolsVisible(bool visible)
        {
            if (illustrationQuickTools == null && visible && Content is DockPanel dock)
            {
                illustrationQuickTools = new WrapPanel { Name = "IllustrationQuickTools",
                    Margin = new Thickness(8, 4), ItemSpacing = 6, LineSpacing = 3 };
                AutomationProperties.SetName(illustrationQuickTools, "Illustration tools");
                Add("Reference Image…", OnOpenReferenceImage);
                Add("Drawing Ruler…", OnConfigureRuler);
                Add("Clip to Below", OnToggleClipping);
                Add("Screentone…", OnAddScreentoneLayer);
                Add("Comic Page…", OnCreateComicPage);
                Add("Timeline…", (_, _) => ShowAnimationTimeline());
                DockPanel.SetDock(illustrationQuickTools, Dock.Top);
                dock.Children.Insert(dock.Children.Count - 1, illustrationQuickTools);
            }
            if (illustrationQuickTools != null) illustrationQuickTools.IsVisible = visible;

            void Add(string label, EventHandler<Avalonia.Interactivity.RoutedEventArgs> handler)
            {
                var button = new Button { Content = label };
                button.Click += handler;
                illustrationQuickTools.Children.Add(button);
            }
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
            studioLayoutMenu = BuildLayoutMenu();

            var studio = new MenuItem { Header = "_Studio" };
            AutomationProperties.SetName(studio, "Studio");
            studio.Items.Add(studioShowToolsItem);
            studio.Items.Add(studioShowInspectorItem);
            studio.Items.Add(new Separator());
            studio.Items.Add(wideCanvas);
            studio.Items.Add(studioLayoutMenu);
            studio.Items.Add(new Separator());
            var artwork = new MenuItem { Header = "Local Artwork _Gallery…" };
            AutomationProperties.SetName(artwork, "Local Artwork Gallery");
            artwork.Click += OnBrowseArtwork;
            foreach (var motion in CreateStudioMotionMenuItems()) studio.Items.Add(motion);
            studio.Items.Add(artwork);
            AddStudioCommand("Create _Comic Page…", "Create Comic Page", OnCreateComicPage);
            AddStudioCommand("Create Cover _Spread…", "Create Cover Spread", OnCreateComicCover);
            AddStudioCommand("Export Comic _Print PNG…", "Export Comic Print PNG", OnExportComicPrint);
            AddStudioCommand("_Divide Comic Panel…", "Divide Comic Panel", OnDivideComicPanel);
            AddStudioCommand("Edit Comic Panel _Borders…", "Edit Comic Panel Borders", OnEditComicPanelBorders);
            AddStudioCommand("_Open Comic Project…", "Open Comic Project", OnOpenComicProject);
            AddStudioCommand("Save _Comic Project…", "Save Comic Project", OnSaveComicProject);
            AddStudioCommand("Export Comic Project _Pages…", "Export Comic Project Pages", OnExportComicProjectPages);
            AddStudioCommand("Export Open Tabs as Comic _Pages…", "Export Open Tabs as Comic Pages", OnExportComicPages);
            AddStudioCommand("Toggle _Manuscript Guides", "Toggle Manuscript Guides", OnToggleManuscriptGuides);
            AddStudioCommand("Toggle _Paper Preview", "Toggle Paper Preview", OnTogglePaperPreview);
            AddStudioCommand("Place _QR Code…", "Place QR Code", OnPlaceQrCode);
            AddStudioCommand("Export _CMYK TIFF…", "Export CMYK TIFF", OnExportCmyk);
            AddStudioCommand("CMYK _Soft Proof…", "CMYK Soft Proof", OnShowSoftProof);
            AddCmykProfileCommands(studio);
            studio.Items.Add(CreateItem("_Illustration Workspace", "Illustration Workspace", ApplyIllustrationWorkspace));
            studio.Items.Add(BuildWorkspaceDockingMenu());

            void AddStudioCommand(string header, string name, EventHandler<Avalonia.Interactivity.RoutedEventArgs> handler)
            {
                var item = new MenuItem { Header = header };
                AutomationProperties.SetName(item, name);
                item.Click += handler;
                studio.Items.Add(item);
            }

            // Place Studio directly before Settings, keeping the drawing commands together.
            int insertIndex = items.Count;
            for (int index = 0; index < items.Count; index++)
            {
                if (items[index] is MenuItem item && item.Header is string header &&
                    header.Replace("_", string.Empty) == "Settings")
                {
                    insertIndex = index;
                    break;
                }
            }
            AddCommandMenuIcons(studio);
            items.Insert(insertIndex, studio);

            // Populate any previously saved names so they are reachable after a restart,
            // but never apply one automatically.
            RefreshStudioProfileEntries();
        }

        private MenuItem BuildLayoutMenu()
        {
            var menu = new MenuItem { Header = "_Workspace Layouts" };
            AutomationProperties.SetName(menu, "Workspace Layouts");
            var starters = new MenuItem { Header = "Start from _Preset" };
            AutomationProperties.SetName(starters, "Start from Preset");
            foreach (var (layout, tip) in StudioLayoutStarters.Choices)
            {
                var item = CreateItem(layout.Name, layout.Name, () => ApplyStudioLayout(layout));
                ToolTip.SetTip(item, tip);
                starters.Items.Add(item);
            }
            menu.Items.Add(starters);
            menu.Items.Add(CreateItem("Restore _Defaults", "Restore Defaults", RestoreDefaultStudioLayout));

            var saveLayoutItem = new MenuItem { Header = "_Save Layout…" };
            AutomationProperties.SetName(saveLayoutItem, "Save Layout");
            saveLayoutItem.Click += async (_, _) => await SaveStudioLayoutProfileAsync();
            menu.Items.Add(new Separator());
            menu.Items.Add(saveLayoutItem);
            var manageLayoutItem = new MenuItem { Header = "_Manage Layouts…" };
            AutomationProperties.SetName(manageLayoutItem, "Manage Layouts");
            manageLayoutItem.Click += async (_, _) => await ManageStudioLayoutProfilesAsync();
            menu.Items.Add(manageLayoutItem);
            return menu;
        }

        /// <summary>Captures the current Tools/Inspector visibility and widths under a name.</summary>
        public bool SaveStudioLayoutProfile(string name) => SaveStudioLayoutProfile(name, replace: true);

        private bool SaveStudioLayoutProfile(string name, bool replace)
        {
            if (!EnsureStudioLayout()) return false;
            var store = EnsureStudioProfiles();
            if (store == null) return false;

            string normalized = name?.Trim();
            if (string.IsNullOrEmpty(normalized))
                throw new ArgumentException("Give the layout a name.", nameof(name));

            // Read the live width while a panel is visible; otherwise keep the width it
            // preserved when it was collapsed.
            double toolsWidth = studioToolsVisible
                ? ReadColumnWidth(studioToolsColumn, studioToolsWidth)
                : studioToolsWidth;
            double inspectorWidth = studioInspectorVisible
                ? ReadColumnWidth(studioInspectorColumn, studioInspectorWidth)
                : studioInspectorWidth;

            return store.Save(new StudioProfile(normalized, studioToolsVisible, studioInspectorVisible,
                toolsWidth, inspectorWidth, studioSidesSwapped, WorkspacePanelOrderKey(), FloatingWorkspacePanelMask())
                { IllustrationShortcuts = IllustrationShortcutsVisible, HiddenPanels = hiddenWorkspacePanels }, replace);
        }

        /// <summary>Applies a saved profile by name, restoring visibility and panel widths.</summary>
        public bool ApplyStudioLayoutProfile(string name)
        {
            if (!EnsureStudioLayout()) return false;
            var store = EnsureStudioProfiles();
            if (store == null) return false;
            var profile = store.Find(name);
            if (profile == null) return false;
            ApplyStudioLayout(profile);
            return true;
        }

        // Named snapshots and built-in starters use the same real panel controls.
        // Applying either is session-only and does not write back to any profile.
        private void ApplyStudioLayout(StudioProfile profile)
        {
            RedockAllStudioPanels();
            SetStudioSidesSwapped(profile.DockSwapped);
            hiddenWorkspacePanels = profile.HiddenPanels;
            SetWorkspacePanelOrder(profile.InspectorOrder);
            SetIllustrationQuickToolsVisible(profile.IllustrationShortcuts);
            studioToolsVisible = profile.ToolsVisible;
            studioInspectorVisible = profile.InspectorVisible && hiddenWorkspacePanels != StudioProfile.AllInspectorPanels;
            studioToolsWidth = profile.ToolsWidth;
            studioInspectorWidth = profile.InspectorWidth;

            ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
                studioToolsPanel, studioToolsVisible, studioToolsWidth,
                DefaultToolsMinWidth, DefaultToolsMaxWidth);
            ApplyDockedInspectorVisibility();
            if (studioInspectorVisible && IsVisible) RestoreFloatingWorkspacePanels(profile.FloatingPanels);
            SyncStudioMenuState();
        }

        private StudioProfileStore EnsureStudioProfiles() => studioProfiles ??= StudioProfileStore.CreateDefault();

        private async Task SaveStudioLayoutProfileAsync()
        {
            var name = await Dialogs.Prompt(this, "Save Layout", "Layout name", "Layout");
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            try
            {
                if (EnsureStudioProfiles() == null)
                {
                    await Dialogs.Info(this, "Save Layout", "Layout profiles are unavailable on this system.");
                    return;
                }
                if (!SaveStudioLayoutProfile(name, replace: false))
                {
                    if (!await Dialogs.Confirm(this, "Replace Layout?", $"Replace the saved layout “{name}” with your current layout?")) return;
                    SaveStudioLayoutProfile(name);
                }
                RefreshStudioProfileEntries();
            }
            catch (Exception error)
            {
                await Dialogs.Info(this, "Save Layout Failed", error.Message);
            }
        }

        private async Task ApplyStudioLayoutProfileAsync(string name)
        {
            try
            {
                if (!ApplyStudioLayoutProfile(name))
                    await Dialogs.Info(this, "Apply Layout", $"The saved layout \"{name}\" is no longer available.");
            }
            catch (Exception error)
            {
                await Dialogs.Info(this, "Apply Layout Failed", error.Message);
            }
        }

        private void RefreshStudioProfileEntries()
        {
            if (studioLayoutMenu == null) return;
            foreach (var entry in studioProfileMenuEntries)
                studioLayoutMenu.Items.Remove(entry);
            studioProfileMenuEntries.Clear();

            var store = EnsureStudioProfiles();
            if (store == null) return;

            var profiles = store.Load();
            if (profiles.Count == 0) return;

            var separator = new Separator();
            studioLayoutMenu.Items.Add(separator);
            studioProfileMenuEntries.Add(separator);

            foreach (var profile in profiles.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                string name = profile.Name;
                var item = new MenuItem { Header = name.Replace("_", "__"), Icon = OriginalMenuIcon(EditorIcons.Get("Workspace Panels")) };
                AutomationProperties.SetName(item, name);
                item.Click += async (_, _) => await ApplyStudioLayoutProfileAsync(name);
                studioLayoutMenu.Items.Add(item);
                studioProfileMenuEntries.Add(item);
            }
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
            if (studioShowShortcutsItem != null) studioShowShortcutsItem.IsChecked = IllustrationShortcutsVisible;
            SyncWorkspacePanelsCommand();
        }
    }
}
