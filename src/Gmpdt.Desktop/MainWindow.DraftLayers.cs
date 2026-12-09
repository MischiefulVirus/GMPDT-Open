// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private void InitializeDraftLayers()
    {
        var menu = this.GetLogicalDescendants().OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, "_Layers"));
        if (menu == null) return;
        var item = new MenuItem { Header = "Mark Active Layer as _Draft", ToggleType = MenuItemToggleType.CheckBox };
        AutomationProperties.SetName(item, "Mark Active Layer as Draft");
        menu.SubmenuOpened += (_, _) => Sync();
        item.Click += (_, _) =>
        {
            if (doc == null) return;
            SetActiveLayerDraft(!doc.Active.Settings.Draft);
            Sync();
        };
        ToolTip.SetTip(item, "Keep this layer editable but exclude it from rendered exports.");
        menu.Items.Add(item);

        void Sync()
        {
            item.IsEnabled = doc != null;
            item.IsChecked = doc?.Active.Settings.Draft == true;
        }
    }

    internal void SetActiveLayerDraft(bool draft)
    {
        if (doc == null || doc.Active.Settings.Draft == draft) return;
        FinishPendingOperation();
        doc.Active.Settings = doc.Active.Settings with { Draft = draft };
        doc.Commit(draft ? "Mark Draft Layer" : "Include Layer in Export", pixels: false, keepText: true);
    }
}
