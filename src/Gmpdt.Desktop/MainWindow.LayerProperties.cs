// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private bool layerPropertiesOpen;

        private async void OnLayerProperties(object sender, RoutedEventArgs e) =>
            await ShowLayerProperties();

        private async Task ShowLayerProperties()
        {
            if (layerPropertiesOpen || ActivePrecisionPane != null) return;
            layerPropertiesOpen = true;
            try
            {
                CommitLayerOpacity();
                await ShowLayerPropertiesCore();
            }
            finally { layerPropertiesOpen = false; }
        }

        /// <summary>
        /// Layer Properties previews visibility, blend and opacity on the canvas and layer row.
        /// The name is assigned only on OK. Preview changes never write history.
        /// </summary>
        private async Task ShowLayerPropertiesCore()
        {
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null || document.Layers.Count == 0 || document.HI < 0) return;

            var layer = document.Active;
            int layerIndex = document.Cur;
            var snapshot = document.Hist[document.HI];
            var originalBlend = layer.Blend;
            bool originalVisible = layer.Visible;
            float originalOpacity = layer.Opacity;
            decimal shownOpacity = Math.Round((decimal)originalOpacity * 100m, 2);

            bool StillValid() =>
                !windowClosed && documents.Contains(tab) && activeTab == tab &&
                ReferenceEquals(tab.Document, document) &&
                document.Cur == layerIndex && ReferenceEquals(document.Active, layer) &&
                document.HI >= 0 && ReferenceEquals(document.Hist[document.HI], snapshot);

            var window = new Window
            {
                Title = "Layer Properties",
                Width = 420,
                Height = 300,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };

            var name = new TextBox { Text = layer.Name };
            AutomationProperties.SetName(name, "Layer name");
            var visible = new CheckBox { Content = "Visible", IsChecked = layer.Visible };
            AutomationProperties.SetName(visible, "Layer visible");
            var opacity = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 100,
                Increment = 1,
                Value = shownOpacity,
                FormatString = "0.##",
                ClipValueToMinMax = true,
            };
            AutomationProperties.SetName(opacity, "Layer opacity");
            var opacitySlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                SmallChange = 1,
                LargeChange = 10,
                Value = (double)shownOpacity,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(opacitySlider, "Layer opacity slider");
            var opacityControls = new Grid { ColumnDefinitions = new ColumnDefinitions("*,100"), ColumnSpacing = 8 };
            Grid.SetColumn(opacity, 1);
            opacityControls.Children.Add(opacitySlider);
            opacityControls.Children.Add(opacity);
            var blend = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(blend, "Layer blend mode");
            OptionPreview.ApplyBlend(blend);
            blend.SelectedIndex = (int)originalBlend;

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 10,
            };
            void AddField(int row, string label, Control control)
            {
                var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(caption, row);
                grid.Children.Add(caption);
                Grid.SetRow(control, row);
                Grid.SetColumn(control, 1);
                grid.Children.Add(control);
            }
            AddField(0, "Name", name);
            AddField(1, "", visible);
            AddField(2, "Layer opacity (%)", opacityControls);
            AddField(3, "Blend mode", blend);

            var ok = new Button
            {
                Content = "OK", MinWidth = 84, IsDefault = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var cancel = new Button
            {
                Content = "Cancel", MinWidth = 84, IsCancel = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);

            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
            panel.Children.Add(grid);
            panel.Children.Add(buttons);
            window.Content = panel;

            // The formatted number represents the exact original until it actually changes.
            float ReadOpacity() => opacity.Value is { } percent && percent != shownOpacity
                ? (float)(percent / 100m) : originalOpacity;

            bool accepted = false, closed = false, syncing = true;
            void RefreshPreview()
            {
                if (syncing || closed || !StillValid()) return;
                var nextBlend = blend.SelectedIndex >= 0 ? (BlendMode)blend.SelectedIndex : originalBlend;
                float nextOpacity = ReadOpacity();
                bool nextVisible = visible.IsChecked == true;
                if (nextBlend == layer.Blend && nextOpacity == layer.Opacity && nextVisible == layer.Visible) return;
                layer.Visible = nextVisible;
                layer.Blend = nextBlend;
                layer.Opacity = nextOpacity;
                document.InvalidateComposite();
                view.Refresh();
                RebuildLayerList();
            }
            visible.IsCheckedChanged += (_, _) => RefreshPreview();
            blend.SelectionChanged += (_, _) => RefreshPreview();
            opacity.ValueChanged += (_, _) =>
            {
                if (syncing || closed || !StillValid() || opacity.Value is not { } percent) return;
                syncing = true;
                try { opacitySlider.Value = (double)percent; }
                finally { syncing = false; }
                RefreshPreview();
            };
            opacitySlider.ValueChanged += (_, _) =>
            {
                if (syncing || closed || !StillValid()) return;
                syncing = true;
                try { opacity.Value = Math.Round((decimal)opacitySlider.Value, 2); }
                finally { syncing = false; }
                RefreshPreview();
            };
            ok.Click += (_, _) => { accepted = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            window.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Escape) return;
                args.Handled = true;
                window.Close();
            };
            window.Opened += (_, _) =>
            {
                syncing = false;
                name.Focus();
            };

            try
            {
                await window.ShowDialog(this);
            }
            finally
            {
                closed = true;
            }

            if (accepted && StillValid())
            {
                string nextName = name.Text ?? layer.Name;
                bool nextVisible = visible.IsChecked == true;
                float nextOpacity = ReadOpacity();
                var nextBlend = blend.SelectedIndex >= 0 ? (BlendMode)blend.SelectedIndex : originalBlend;
                // Compare previewed properties to their pre-dialog values.
                if (nextName == layer.Name && nextVisible == originalVisible &&
                    nextOpacity == originalOpacity && nextBlend == originalBlend) return;

                layer.Name = nextName;
                layer.Visible = nextVisible;
                layer.Opacity = nextOpacity;
                layer.Blend = nextBlend;
                document.Commit("Layer Properties", pixels: false);
                return;
            }

            // Cancelled, or the document/layer/history changed while the dialog was open:
            // never leave the live preview behind.
            layer.Visible = originalVisible;
            layer.Blend = originalBlend;
            layer.Opacity = originalOpacity;
            if (!windowClosed && documents.Contains(tab) && ReferenceEquals(tab.Document, document))
            {
                document.InvalidateComposite();
                if (activeTab == tab && doc == document)
                {
                    view.Refresh();
                    RebuildLayerList();
                }
            }
        }
    }
}
