// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private BrushPreset brushPreset = BrushPreset.Builtins[0];
        private static readonly BrushPreset[] PanePresets = BrushPreset.Builtins
            .Where(p => p.Name is "Round" or "Soft Airbrush" or "Hard Overlay Glaze").ToArray();

        private void InitializeBrushPane()
        {
            var list = this.FindControl<ListBox>("BrushPaneList");
            if (list == null) return;
            var previews = new Bitmap[PanePresets.Length];
            for (int i = 0; i < PanePresets.Length; i++)
            {
                var preset = PanePresets[i];
                using var swatch = BrushPresetRaster.RenderPreview(preset);
                var preview = previews[i] = CreateThumbnail(swatch, 185, 24);
                var row = new DockPanel { Height = 46, Margin = new Thickness(5, 0, 2, 0) };
                var label = new TextBlock { Text = preset.Name, FontSize = 11, Margin = new Thickness(0, 1, 0, 1) };
                DockPanel.SetDock(label, Dock.Top);
                row.Children.Add(label);
                row.Children.Add(new Image { Source = preview, Width = 185, Height = 24,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
                var item = new ListBoxItem { Content = row };
                AutomationProperties.SetName(item, preset.Name);
                list.Items.Add(item);
            }
            Closed += (_, _) =>
            {
                foreach (var preview in previews) preview?.Dispose();
            };
            list.SelectedIndex = Math.Max(0, Array.IndexOf(PanePresets, brushPreset));
        }

        private void OnBrushPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int index = (sender as ListBox)?.SelectedIndex ?? -1;
            if (index < 0 || index >= PanePresets.Length) return;
            brushPreset = PanePresets[index];
            this.FindControl<TextBlock>("BrushPaneDetails").Text =
                $"{brushPreset.Name}\nTaper {brushPreset.Taper:P0}  ·  Stabilization {brushPreset.Stabilization:P0}";
            OnBrushPresetSelected(brushPreset);
        }
    }
}
