// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed class PrecisionTab(HighDepthPngPane pane) : WorkspaceTab
    {
        public HighDepthPngPane Pane { get; } = pane;
        public override string DisplayName => $"16-bit · {Pane.DisplayName}";
        public override bool Dirty => Pane.HasUnsavedChanges;
        public EventHandler? StateChanged { get; set; }
        public override Control PrimarySymbol { get; } = Badge();
        public override Control CreateOverflowSymbol() => Badge();

        private static Border Badge() => new()
        {
            Width = 32, Height = 24, CornerRadius = new CornerRadius(3),
            BorderBrush = Brushes.CadetBlue, BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "16", FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };

        public override void Dispose()
        {
            if (StateChanged != null) Pane.StateChanged -= StateChanged;
            Pane.Dispose();
        }
    }

    private readonly Dictionary<Control, bool> precisionSuspendedControls = new();
    private readonly Dictionary<MenuItem, KeyGesture> precisionSuspendedGestures = new();
    private HighDepthPngPane? ActivePrecisionPane => (activeWorkspaceTab as PrecisionTab)?.Pane;

    internal HighDepthPngPane? CreatePrecisionTab()
    {
        if (windowClosed) return null;
        var tab = new PrecisionTab(new HighDepthPngPane(this));
        tab.StateChanged = (_, _) =>
        {
            RefreshWorkspaceTabCaption(tab);
            if (tab == activeWorkspaceTab) RefreshPrecisionChrome();
        };
        tab.Pane.StateChanged += tab.StateChanged;
        AttachWorkspaceTab(tab);
        return tab.Pane;
    }

    internal void OpenPrecisionTab(HighDepthProject project, string name, PrecisionSaveTarget? target = null) =>
        CreatePrecisionTab()?.SetProject(project, name, target);

    private void MountPrecisionWorkspace()
    {
        var pane = ActivePrecisionPane;
        var host = this.FindControl<ContentControl>("PrecisionTabHost")!;
        if (!ReferenceEquals(host.Content, pane)) host.Content = pane;
        host.IsVisible = pane != null;
        view.IsVisible = pane == null;
        this.FindControl<TextBlock>("EmptyDocumentStrip")!.IsVisible = workspaceTabs.Count == 0;
        if (pane == null)
        {
            foreach (var (control, enabled) in precisionSuspendedControls) control.IsEnabled = enabled;
            precisionSuspendedControls.Clear();
            foreach (var (menu, gesture) in precisionSuspendedGestures) menu.InputGesture = gesture;
            precisionSuspendedGestures.Clear();
            return;
        }

        spaceDown = false;
        // Old actions must not dispatch through menus (their InputGesture can
        // execute independently of MainWindow's KeyDown handler) or toolbars.
        foreach (var name in new[] { "ToolsPanel", "InspectorPanel", "BrushPane", "RasterToolOptions", "ZoomSlider" })
            Suspend(this.FindControl<Control>(name));
        foreach (var button in this.FindControl<StackPanel>("ActionStrip")!.Children.OfType<Button>())
            if (button.Tag is not ("New" or "Open" or "Save" or "Undo" or "Redo"))
                Suspend(button);

        var mainMenu = this.GetLogicalDescendants().OfType<Menu>().FirstOrDefault();
        if (mainMenu != null)
            foreach (var group in mainMenu.Items.OfType<MenuItem>())
            {
                string name = MenuCaption(group);
                if (name is "File" or "Help" or "Settings") continue;
                if (name == "Edit")
                {
                    foreach (var action in group.Items.OfType<MenuItem>())
                        if (MenuCaption(action) is not ("Undo" or "Redo" or "Pen Pressure…")) SuspendMenu(action);
                }
                else SuspendMenu(group);
            }
        RefreshPrecisionChrome();

        void SuspendMenu(MenuItem menu)
        {
            Suspend(menu);
            // MenuItem accelerators can be registered on the TopLevel. Stop
            // registering raster gestures while their menu is suspended.
            if (menu.InputGesture is { } gesture)
            {
                precisionSuspendedGestures.TryAdd(menu, gesture);
                menu.InputGesture = null;
            }
            foreach (var child in menu.Items.OfType<MenuItem>()) SuspendMenu(child);
        }

        void Suspend(Control? control)
        {
            if (control == null) return;
            precisionSuspendedControls.TryAdd(control, control.IsEnabled);
            control.IsEnabled = false;
        }
    }

    private static string MenuCaption(MenuItem item) => (item.Header as string)?.Replace("_", "") ?? "";

    private void RefreshPrecisionChrome()
    {
        if (activeWorkspaceTab is not PrecisionTab tab) return;
        var pane = tab.Pane;
        var project = pane.CurrentProject;
        RefreshWorkspaceTabCaption(tab);
        Title = $"{tab.DisplayName}{(tab.Dirty ? "*" : "")} - GMPDT";
        this.FindControl<TextBlock>("StatusLeft")!.Text = "16-bit workspace";
        this.FindControl<TextBlock>("StatusSelection")!.Text = "";
        this.FindControl<TextBlock>("StatusPosition")!.Text = "";
        this.FindControl<TextBlock>("StatusSize")!.Text = project == null ? "" : $"{project.Width} × {project.Height}";
        this.FindControl<Button>("UndoAction")!.IsEnabled = pane.CanUndo;
        this.FindControl<Button>("RedoAction")!.IsEnabled = pane.CanRedo;
    }

    private static bool IsPrecisionSharedCommand(string id) =>
        id is "new" or "open" or "save" or "save-as" or "close" or "undo" or "redo";

    private static bool IsPrecisionSharedShortcut(KeyEventArgs e) =>
        (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.N or Key.O or Key.S or Key.W or Key.Z or Key.Y)
        || (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.S);
}
