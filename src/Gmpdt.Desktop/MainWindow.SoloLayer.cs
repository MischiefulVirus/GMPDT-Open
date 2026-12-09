// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed class SoloViewState { internal bool Enabled; }
    private readonly ConditionalWeakTable<Document, SoloViewState> soloLayerStates = new();
    private MenuItem soloLayerItem;

    private void InitializeSoloLayerView()
    {
        var menu = this.GetLogicalDescendants().OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, "_View"));
        if (menu == null) return;
        view.ShowOnlyActiveLayer = IsSoloLayerViewEnabled;
        soloLayerItem = new MenuItem
        {
            Header = "_Solo Active Layer",
            ToggleType = MenuItemToggleType.CheckBox,
        };
        AutomationProperties.SetName(soloLayerItem, "Solo Active Layer");
        menu.SubmenuOpened += (_, _) => UpdateSoloMenu();
        soloLayerItem.Click += (_, _) => SetSoloLayerView(doc != null && !IsSoloLayerViewEnabled(doc));
        menu.Items.Add(soloLayerItem);
    }

    internal bool IsSoloLayerViewEnabled(Document document) => document != null &&
        soloLayerStates.TryGetValue(document, out var value) && value.Enabled;

    internal void SetSoloLayerView(bool enabled)
    {
        if (doc != null)
        {
            soloLayerStates.GetValue(doc, _ => new SoloViewState()).Enabled = enabled;
            view.Refresh();
        }
        UpdateSoloMenu();
    }

    private void UpdateSoloMenu()
    {
        if (soloLayerItem == null) return;
        soloLayerItem.IsEnabled = doc != null;
        soloLayerItem.IsChecked = IsSoloLayerViewEnabled(doc);
    }
}
