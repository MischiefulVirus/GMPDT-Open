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
        /// F4 Layer Properties, matching the WinForms dialog contract: blend changes preview
        /// on the composited canvas and layer row; name, visibility and opacity are assigned
        /// only on OK. The preview never writes history or the dirty flag.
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
            var blend = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(blend, "Layer blend mode");
            foreach (BlendMode mode in Enum.GetValues<BlendMode>())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                row.Children.Add(OriginalMenuIcon(EditorIcons.ForBlend(mode)));
                row.Children.Add(new TextBlock { Text = mode.ToString(), VerticalAlignment = VerticalAlignment.Center });
                blend.Items.Add(new ComboBoxItem
                {
                    Content = row,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                });
            }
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
            AddField(2, "Layer opacity (%)", opacity);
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

            bool accepted = false, closed = false, syncing = true;
            blend.SelectionChanged += (_, _) =>
            {
                if (syncing || closed || blend.SelectedIndex < 0 || !StillValid()) return;
                layer.Blend = (BlendMode)blend.SelectedIndex;
                document.InvalidateComposite();
                view.Refresh();
                RebuildLayerList();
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
                decimal enteredOpacity = opacity.Value ?? shownOpacity;
                // Display formatting must not round an existing opacity simply by opening the dialog.
                float nextOpacity = enteredOpacity == shownOpacity ? originalOpacity : (float)(enteredOpacity / 100m);
                var nextBlend = blend.SelectedIndex >= 0 ? (BlendMode)blend.SelectedIndex : originalBlend;
                // layer.Blend can contain the live preview, so compare to its pre-dialog value.
                if (nextName == layer.Name && nextVisible == layer.Visible &&
                    nextOpacity == originalOpacity && nextBlend == originalBlend) return;

                layer.Name = nextName;
                layer.Visible = nextVisible;
                layer.Opacity = nextOpacity;
                layer.Blend = nextBlend;
                document.Commit("Layer Properties", pixels: false);
                return;
            }

            // Cancelled, or the document/layer/history changed while the dialog was open:
            // never leave the live blend preview behind.
            layer.Blend = originalBlend;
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
