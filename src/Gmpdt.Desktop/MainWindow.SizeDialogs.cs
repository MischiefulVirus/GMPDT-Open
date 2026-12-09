// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private const int MaxImageDimension = 20000;
        private static readonly string[] CanvasAnchors =
        {
            "Top Left", "Top", "Top Right", "Left", "Center", "Right",
            "Bottom Left", "Bottom", "Bottom Right",
        };
        private bool imageSizeDialogOpen;

        private Task ShowResizeDialog() => ShowImageSizeDialog(resize: true);

        private Task ShowCanvasSizeDialog() => ShowImageSizeDialog(resize: false);

        private async Task ShowImageSizeDialog(bool resize)
        {
            if (windowClosed || imageSizeDialogOpen || activeTab is not { } tab || doc is not { } document)
                return;

            int originalWidth = document.W, originalHeight = document.H;
            var width = ImageDimension("Width", originalWidth);
            var height = ImageDimension("Height", originalHeight);
            string optionsLabel = resize ? "Resampling" : "Anchor";
            var options = new ComboBox
            {
                ItemsSource = resize ? ImageResampling.Names : CanvasAnchors,
                SelectedIndex = resize ? 0 : 4,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(options, resize ? "Image resampling" : "Anchor");

            var window = new Window
            {
                Title = resize ? "Resize" : "Canvas Size",
                Width = 390,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
            var fields = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions(resize ? "Auto,Auto,Auto,Auto" : "Auto,Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 8,
            };
            void AddRow(string label, Control input, int row)
            {
                if (label != null)
                {
                    var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetRow(text, row);
                    fields.Children.Add(text);
                }
                Grid.SetColumn(input, 1);
                Grid.SetRow(input, row);
                fields.Children.Add(input);
            }

            AddRow("Width", width, 0);
            AddRow("Height", height, 1);
            AddRow(optionsLabel, options, 2);
            if (resize)
            {
                var maintain = new CheckBox { Content = "Maintain aspect ratio", IsChecked = true };
                AddRow(null, maintain, 3);
                bool syncing = false;
                void SyncAspect(NumericUpDown other, decimal? value, int numerator, int denominator)
                {
                    if (syncing || maintain.IsChecked != true || value is null) return;
                    syncing = true;
                    try
                    {
                        other.Value = Math.Clamp(Math.Round(value.Value * numerator / denominator), 1, MaxImageDimension);
                    }
                    finally { syncing = false; }
                }
                width.ValueChanged += (_, _) => SyncAspect(height, width.Value, originalHeight, originalWidth);
                height.ValueChanged += (_, _) => SyncAspect(width, height.Value, originalWidth, originalHeight);
            }

            var ok = new Button
            {
                Content = "OK",
                IsDefault = true,
                MinWidth = 80,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var cancel = new Button
            {
                Content = "Cancel",
                IsCancel = true,
                MinWidth = 80,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { ok, cancel },
            };
            window.Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(16),
                Children = { fields, buttons },
            };

            (int Width, int Height, int Option)? result = null;
            ok.Click += (_, _) =>
            {
                if (options.SelectedIndex < 0 || width.Value is not decimal w || height.Value is not decimal h)
                    return;
                result = ((int)w, (int)h, options.SelectedIndex);
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();

            imageSizeDialogOpen = true;
            try
            {
                await window.ShowDialog(this);
            }
            finally
            {
                imageSizeDialogOpen = false;
            }
            if (result is not { } target || windowClosed || activeTab != tab || doc != document ||
                document.W != originalWidth || document.H != originalHeight)
                return;

            if (resize)
                document.Resize(target.Width, target.Height, ImageResampling.At(target.Option));
            else
                document.CanvasSize(target.Width, target.Height, target.Option % 3, target.Option / 3);
            view.Fit(shrinkOnly: true);
            view.Refresh();
            UpdateStatus();
        }

        private static NumericUpDown ImageDimension(string name, int value)
        {
            var input = new NumericUpDown
            {
                Minimum = 1,
                Maximum = MaxImageDimension,
                Value = Math.Clamp(value, 1, MaxImageDimension),
                Increment = 1,
                FormatString = "0",
                ParsingNumberStyle = NumberStyles.Integer,
                ClipValueToMinMax = true,
                Width = 110,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(input, name);
            return input;
        }
    }
}
