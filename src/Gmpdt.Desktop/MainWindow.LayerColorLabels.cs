// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly IReadOnlyDictionary<LayerColorLabel, IBrush> LayerColorLabelPalette =
            new Dictionary<LayerColorLabel, IBrush>
            {
                [LayerColorLabel.Red] = new SolidColorBrush(Color.Parse("#EF6565")),
                [LayerColorLabel.Orange] = new SolidColorBrush(Color.Parse("#F4A653")),
                [LayerColorLabel.Yellow] = new SolidColorBrush(Color.Parse("#F5D66E")),
                [LayerColorLabel.Green] = new SolidColorBrush(Color.Parse("#87CF78")),
                [LayerColorLabel.Cyan] = new SolidColorBrush(Color.Parse("#66D5CB")),
                [LayerColorLabel.Blue] = new SolidColorBrush(Color.Parse("#78A8F4")),
                [LayerColorLabel.Purple] = new SolidColorBrush(Color.Parse("#B99BF2")),
                [LayerColorLabel.Pink] = new SolidColorBrush(Color.Parse("#F293C5")),
                [LayerColorLabel.Gray] = new SolidColorBrush(Color.Parse("#AEB6C1"))
            };

        private static IBrush LayerColorLabelBrush(LayerColorLabel label) =>
            LayerColorLabelPalette.TryGetValue(label, out var brush) ? brush : null;

        private void InitializeLayerColorLabels()
        {
            var layersMenu = this.GetLogicalDescendants().OfType<MenuItem>()
                .FirstOrDefault(item => Equals(item.Header, "_Layers"));
            if (layersMenu == null) return;

            var layerLabels = BuildLabelMenu("Layer _Color Label", folder: false);
            var folderLabels = BuildLabelMenu("Apply Label to _Folder", folder: true);
            ToolTip.SetTip(folderLabels, "Apply the same label to every layer in the selected layer's folder.");

            var options = new MenuItem { Header = "C_olor Labels" };
            ToolTip.SetTip(options, "Organize layers with labels without affecting the artwork.");
            options.Items.Add(layerLabels);
            options.Items.Add(folderLabels);
            layersMenu.Items.Add(options);
            layersMenu.SubmenuOpened += (_, _) => SyncMenus();
            options.SubmenuOpened += (_, _) => SyncMenus();
            // Start with the same state used when the popup opens.
            SyncMenus();

            void SyncMenus()
            {
                options.IsEnabled = doc?.Layers.Count > 0;
                layerLabels.IsEnabled = options.IsEnabled;
                folderLabels.IsEnabled = options.IsEnabled && doc.Active.Settings.FolderId != null;
            }
        }

        private MenuItem BuildLabelMenu(string header, bool folder)
        {
            var submenu = new MenuItem { Header = header };
            var choices = new Dictionary<LayerColorLabel, MenuItem>();
            foreach (var label in Enum.GetValues<LayerColorLabel>())
            {
                string display = label == LayerColorLabel.None ? "Clear label" : label.ToString();
                var option = new MenuItem { Header = display, ToggleType = MenuItemToggleType.CheckBox };
                AutomationProperties.SetName(option, $"{(folder ? "Folder" : "Layer")} color label: {display}");
                var brush = LayerColorLabelBrush(label);
                if (brush != null)
                    option.Icon = new Border { Width = 11, Height = 11, Background = brush };
                option.Click += (_, _) =>
                {
                    SetLayerColorLabel(label, folder);
                    SyncSelectedLabel();
                };
                submenu.Items.Add(option);
                choices.Add(label, option);
            }

            submenu.SubmenuOpened += (_, _) => SyncSelectedLabel();
            return submenu;

            void SyncSelectedLabel()
            {
                if (doc == null)
                    return;

                LayerColorLabel? current = null;
                if (!folder)
                    current = doc.Active.Settings.ColorLabel;
                else
                {
                    var members = LayerFolderMembers(doc);
                    if (members.Length > 0 && members.All(layer => layer.Settings.ColorLabel == members[0].Settings.ColorLabel))
                        current = members[0].Settings.ColorLabel;
                }

                foreach (var pair in choices)
                    pair.Value.IsChecked = current == pair.Key;
            }
        }

        private void SetLayerColorLabel(LayerColorLabel label, bool folder)
        {
            var document = doc;
            if (document == null) return;
            var members = folder ? LayerFolderMembers(document) : new[] { document.Active };
            if (members.Length == 0 || members.All(layer => layer.Settings.ColorLabel == label)) return;

            FinishPendingOperation();
            if (doc != document || members.Any(layer => !document.Layers.Contains(layer))) return;

            foreach (var layer in members)
                layer.Settings = layer.Settings with { ColorLabel = label };

            document.Commit(folder ? "Set Folder Color Labels" : "Set Layer Color Label", pixels: false, keepText: true);
        }
    }
}
