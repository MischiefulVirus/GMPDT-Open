// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed class LayerSelectionState
    {
        internal long Primary;
        internal long Anchor;
        internal HashSet<long> Ids { get; } = new();
    }

    private readonly ConditionalWeakTable<Document, LayerSelectionState> layerSelections = new();
    private MenuItem layerGroupMenu;
    private bool movingSelectedLayers;

    internal Layer[] SelectedLayers => doc == null ? Array.Empty<Layer>() :
        layerSelections.TryGetValue(doc, out var state) && state.Primary == doc.Active.EditIdentity
            ? doc.Layers.Where(layer => state.Ids.Contains(layer.EditIdentity)).ToArray()
            : new[] { doc.Active };

    private LayerSelectionState CurrentLayerSelection() =>
        layerSelections.GetValue(doc, static _ => new LayerSelectionState());

    private void SelectLayerRows(ListBox list, LayerRow[] rows)
    {
        if (doc == null || rows == null || rows.Length == 0)
        {
            list.SelectedIndex = -1;
            UpdateLayerGroupMenuState();
            return;
        }
        var state = CurrentLayerSelection();
        long current = doc.Active.EditIdentity;
        if (state.Primary != current)
        {
            state.Ids.Clear();
            state.Primary = current;
            state.Anchor = current;
        }
        state.Ids.IntersectWith(rows.Select(row => row.Identity));
        state.Ids.Add(current);
        list.SelectedIndex = rows.Length - 1 - doc.Cur;
        foreach (var row in rows)
            if (row.Identity != current && state.Ids.Contains(row.Identity))
                list.SelectedItems.Add(row);
        UpdateLayerGroupMenuState();
    }

    private void ApplyLayerRowSelection(ListBox list, SelectionChangedEventArgs e)
    {
        var ids = list.SelectedItems.OfType<LayerRow>().Select(row => row.Identity).ToHashSet();
        long active = doc.Active.EditIdentity;
        long primary = e.AddedItems.OfType<LayerRow>().LastOrDefault()?.Identity ??
            (ids.Contains(active) ? active : (list.SelectedItem as LayerRow)?.Identity ?? active);
        if (ids.Count == 1) CurrentLayerSelection().Anchor = primary;
        ApplyLayerRowSelection(list, ids, primary);
    }

    private void LayerRowPointerPressed(object sender, PointerPressedEventArgs e)
    {
        if (syncing || doc == null || sender is not ListBox list ||
            e.Pointer.Type != PointerType.Mouse ||
            e.GetCurrentPoint(list).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is not Avalonia.Visual source)
            return;
        // Interactive children (the visibility eye or an editable field) own their clicks.
        var ancestors = source.GetSelfAndVisualAncestors().ToArray();
        if (ancestors.Any(visual => visual is Button or TextBox)) return;
        var container = ancestors.OfType<ListBoxItem>().FirstOrDefault();
        if (container?.DataContext is not LayerRow row || list.ItemsSource is not LayerRow[] rows)
            return;
        var state = CurrentLayerSelection();
        bool extend = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        bool toggle = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (!extend && !toggle)
        {
            state.Anchor = row.Identity;
            if (e.ClickCount == 2 && e.KeyModifiers == KeyModifiers.None)
            {
                // The second press opens the same dialog as F4, never the properties of
                // a different active row. A preexisting multi-selection need not be cleared.
                e.Handled = true;
                var document = doc;
                if (document.Active.EditIdentity != row.Identity)
                {
                    var selected = SelectedLayers.Select(layer => layer.EditIdentity).ToHashSet();
                    if (!selected.Contains(row.Identity)) selected.Clear();
                    selected.Add(row.Identity);
                    ApplyLayerRowSelection(list, selected, row.Identity);
                }
                if (doc == document && doc.Active.EditIdentity == row.Identity) OnLayerProperties(list, e);
            }
            return;
        }

        var ids = SelectedLayers.Select(layer => layer.EditIdentity).ToHashSet();
        long primary = row.Identity;
        if (extend)
        {
            int anchor = Array.FindIndex(rows, item => item.Identity == state.Anchor);
            if (anchor < 0) anchor = Array.FindIndex(rows, item => item.Identity == doc.Active.EditIdentity);
            int target = Array.IndexOf(rows, row);
            if (target < 0 || anchor < 0) return;
            if (!toggle) ids.Clear();
            for (int i = Math.Min(anchor, target); i <= Math.Max(anchor, target); i++)
                ids.Add(rows[i].Identity);
        }
        else
        {
            state.Anchor = row.Identity;
            if (!ids.Add(row.Identity) && ids.Count > 1)
            {
                ids.Remove(row.Identity);
                primary = ids.Contains(doc.Active.EditIdentity)
                    ? doc.Active.EditIdentity
                    : rows.First(item => ids.Contains(item.Identity)).Identity;
            }
        }
        // The explicit raster-layer selection anchor is independent of ListBox's focus
        // anchor, which may be re-created when the document refreshes its layer thumbnails.
        e.Handled = true;
        container.Focus();
        ApplyLayerRowSelection(list, ids, primary);
    }

    private void ApplyLayerRowSelection(ListBox list, HashSet<long> ids, long primary)
    {
        var document = doc;
        long active = document.Active.EditIdentity;
        if (primary != active)
        {
            EndMaskStroke(false);
            CancelAreaPainting();
            FinishRetouch();
            FinishRecolor();
            FinishCloneStamp();
            CancelCanvasDraft();
            CommitLayerOpacity();
        }
        if (doc != document) return;
        int index = document.Layers.FindIndex(layer => layer.EditIdentity == primary);
        if (index < 0) { RebuildLayerList(); return; }

        var state = CurrentLayerSelection();
        state.Ids.Clear();
        state.Ids.UnionWith(ids);
        state.Ids.Add(primary);
        state.Primary = primary;
        document.Cur = index;
        // Finishing the previous tool can trigger a document notification and a list
        // rebuild. Restore selection by identity if that happened mid-transition.
        if (!state.Ids.SetEquals(list.SelectedItems.OfType<LayerRow>().Select(row => row.Identity)))
            RebuildLayerList();
        UpdateLayerGroupMenuState();
        if (primary != active) SyncLayerControls();
        view.Refresh();
        UpdateStatus();
    }

    private void InitializeLayerGroupMenu()
    {
        this.FindControl<ListBox>("LayerList")?.AddHandler(InputElement.PointerPressedEvent,
            LayerRowPointerPressed, RoutingStrategies.Tunnel);
        var layersMenu = this.GetLogicalDescendants().OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, "_Layers"));
        if (layersMenu == null) return;

        layerGroupMenu = new MenuItem { Header = "Selected _Layers" };
        AutomationProperties.SetName(layerGroupMenu, "Selected Layers");
        ToolTip.SetTip(layerGroupMenu, "Select multiple rows in Layers with Ctrl or Shift.");
        var move = new MenuItem { Header = "_Move by Offset…" };
        AutomationProperties.SetName(move, "Move Selected Layers");
        move.Click += async (_, _) => await MoveSelectedLayersAsync();
        layerGroupMenu.Items.Add(move);
        layerGroupMenu.Items.Add(AlignmentMenu("Align to _Selection Bounds", toCanvas: false));
        layerGroupMenu.Items.Add(AlignmentMenu("Align to _Canvas", toCanvas: true));
        layerGroupMenu.Items.Add(new Separator());
        layerGroupMenu.Items.Add(Command("Flip _Horizontally", "Flip Selected Layers Horizontally", LayerGroupAction.FlipHorizontal));
        layerGroupMenu.Items.Add(Command("Flip _Vertically", "Flip Selected Layers Vertically", LayerGroupAction.FlipVertical));
        layerGroupMenu.Items.Add(Command("Rotate 90° _Clockwise", "Rotate Selected Layers Clockwise", LayerGroupAction.RotateClockwise));
        layerGroupMenu.Items.Add(Command("Rotate 90° C_ounterclockwise", "Rotate Selected Layers Counterclockwise", LayerGroupAction.RotateCounterclockwise));
        layersMenu.Items.Add(layerGroupMenu);
        layersMenu.SubmenuOpened += (_, _) => UpdateLayerGroupMenuState();
        UpdateLayerGroupMenuState();

        MenuItem AlignmentMenu(string header, bool toCanvas)
        {
            var menu = new MenuItem { Header = header };
            foreach (var (label, action) in new[]
            {
                ("Left", LayerGroupAction.AlignLeft), ("Center Horizontally", LayerGroupAction.AlignCenter),
                ("Right", LayerGroupAction.AlignRight), ("Top", LayerGroupAction.AlignTop),
                ("Center Vertically", LayerGroupAction.AlignMiddle), ("Bottom", LayerGroupAction.AlignBottom),
            })
                menu.Items.Add(Command(label, $"Align Selected Layers: {label} ({(toCanvas ? "Canvas" : "Selection Bounds")})", action, toCanvas));
            return menu;
        }

        MenuItem Command(string header, string title, LayerGroupAction action, bool toCanvas = false)
        {
            var button = new MenuItem { Header = header };
            AutomationProperties.SetName(button, title);
            button.Click += async (_, _) => await RunLayerGroupAction(action,
                action is >= LayerGroupAction.AlignLeft and <= LayerGroupAction.AlignBottom
                    ? $"Align Selected Layers: {header}" : title, toCanvas: toCanvas);
            return button;
        }
    }

    private void UpdateLayerGroupMenuState()
    {
        if (layerGroupMenu != null)
            layerGroupMenu.IsEnabled = SelectedLayers.Length >= 2;
    }

    internal async Task MoveSelectedLayersAsync()
    {
        var document = doc;
        var layers = SelectedLayers;
        if (document == null || layers.Length < 2 || movingSelectedLayers) return;
        NumericUpDown Offset(int bound) => new()
        {
            Minimum = -bound, Maximum = bound, Value = 0, Increment = 1, FormatString = "0", MinWidth = 110,
        };
        var x = Offset(document.W);
        var y = Offset(document.H);
        movingSelectedLayers = true;
        try
        {
            if (!await ShowLayerFolderDialog("Move selected layers", ("Horizontal pixels", x), ("Vertical pixels", y)) ||
                doc != document || !SelectedLayers.SequenceEqual(layers)) return;
            await RunLayerGroupAction(LayerGroupAction.Move, "Move Selected Layers", (int)(x.Value ?? 0), (int)(y.Value ?? 0));
        }
        finally { movingSelectedLayers = false; }
    }

    private async Task RunLayerGroupAction(LayerGroupAction action, string title, int x = 0, int y = 0, bool toCanvas = false)
    {
        var document = doc;
        var selection = SelectedLayers;
        if (document == null || selection.Length < 2) return;
        FinishPendingOperation();
        CommitLayerOpacity();
        if (doc != document || !SelectedLayers.SequenceEqual(selection)) return;
        try
        {
            LayerGroupTransform.Apply(document, selection, action, title, x, y, toCanvas);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or
            OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
        {
            if (!windowClosed) await Dialogs.Info(this, "Selected layers", error.Message);
        }
    }
}
