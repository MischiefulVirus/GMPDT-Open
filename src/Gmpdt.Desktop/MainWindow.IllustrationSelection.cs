// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SColor = System.Drawing.Color;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        // ------------------------------------------------- illustration selection
        private bool featherSelectionPending;

        internal async void OnSelectColorRange(object sender, RoutedEventArgs e)
        {
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null) return;

            if (await ShowColorRangeDialog() is not { } options) return;

            EndInteractions();
            FinishCanvasDraft();
            if (!StillOnDocument(tab, document)) return;

            bool compareAlpha = options.CompareAlpha;
            int tolerance = options.Tolerance;
            bool sampleImage = SampleImage;
            var selectionMode = SelectionOption;

            var values = Px.Get(sampleImage ? document.Composite() : document.Active.Bmp);
            var mask = new byte[values.Length];
            var color = primary;
            for (int i = 0; i < values.Length; i++)
            {
                int p = values[i];
                // Per-channel tolerance, matching the WinForms check (not a Euclidean distance).
                if (Math.Abs(((p >> 16) & 255) - color.R) <= tolerance &&
                    Math.Abs(((p >> 8) & 255) - color.G) <= tolerance &&
                    Math.Abs((p & 255) - color.B) <= tolerance &&
                    (!compareAlpha || Math.Abs((p >>> 24) - color.A) <= tolerance))
                    mask[i] = 255;
            }

            document.SetSelection(mask, selectionMode);
            document.Commit("Color Range Selection", pixels: false, selectionOnly: true);
            view.Refresh();
            UpdateStatus();
        }

        internal async void OnExpandSelection(object sender, RoutedEventArgs e) => await ResizeSelection(true);

        internal async void OnContractSelection(object sender, RoutedEventArgs e) => await ResizeSelection(false);

        internal async void OnFeatherSelection(object sender, RoutedEventArgs e)
        {
            const string title = "Feather Selection";
            var tab = activeTab;
            var document = tab?.Document;
            if (document?.Mask == null || featherSelectionPending) return;

            featherSelectionPending = true;
            try
            {
                if (await ShowPixelRadiusDialog(title, SelectionMask.MaxFeatherRadius) is not { } radius ||
                    !StillOnDocument(tab, document)) return;

                EndInteractions();
                FinishCanvasDraft();
                var source = document.Mask;
                if (source == null) return;

                int width = document.W, height = document.H, history = document.HI;
                byte[] mask;
                try { mask = await Task.Run(() => SelectionMask.Feather(source, width, height, radius)); }
                catch (OutOfMemoryException)
                {
                    if (StillOnDocument(tab, document))
                        await Dialogs.Info(this, title, "There is not enough memory to feather this selection.");
                    return;
                }
                if (!StillOnDocument(tab, document) || !ReferenceEquals(document.Mask, source) ||
                    document.HI != history || painting || selecting || HasCanvasDraft || ReferenceEquals(mask, source))
                    return;

                document.SetSelection(mask, SelMode.Replace);
                document.Commit(title, pixels: false, selectionOnly: true);
                view.Refresh();
                UpdateStatus();
            }
            finally { featherSelectionPending = false; }
        }

        private async Task ResizeSelection(bool expand)
        {
            var tab = activeTab;
            var document = tab?.Document;
            // WinForms returns before opening the dialog when there is no mask to grow or shrink.
            if (document?.Mask == null) return;

            string title = expand ? "Expand Selection" : "Contract Selection";
            if (await ShowPixelRadiusDialog(title) is not { } radius) return;

            EndInteractions();
            FinishCanvasDraft();
            if (!StillOnDocument(tab, document) || document.Mask == null) return;

            var mask = SelectionMask.Morph(document.Mask, document.W, document.H, radius, expand);
            document.Mask = AnyNonZero(mask) ? mask : null;
            document.Commit(title, pixels: false, selectionOnly: true);
            view.Refresh();
            UpdateStatus();
        }

        internal void OnFillEnclosedAreas(object sender, RoutedEventArgs e) => SurroundingFill(false);

        internal void OnEraseEnclosedAreas(object sender, RoutedEventArgs e) => SurroundingFill(true);

        private void SurroundingFill(bool erase)
        {
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null || document.Active.Settings.Adjustment != null) return;

            EndInteractions();
            FinishCanvasDraft();
            if (!StillOnDocument(tab, document)) return;

            var layer = document.Active;
            if (layer.Settings.Adjustment != null) return;

            var pixels = Px.Get(layer.Bmp);
            int w = document.W, h = document.H;
            var mask = document.Mask;
            var area = new byte[pixels.Length];
            var queue = new Queue<int>();

            bool Open(int i) => (pixels[i] >>> 24) < 128 && (mask == null || mask[i] > 0);
            void Mark(int x, int y)
            {
                if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
                int i = y * w + x;
                if (area[i] != 0 || !Open(i)) return;
                area[i] = 1;
                queue.Enqueue(i);
            }

            // Four-way transparent-region flood: seed from the canvas border and from the
            // boundary of the current selection, exactly like SurroundingFill in PaintingTools.cs.
            for (int x = 0; x < w; x++) { Mark(x, 0); Mark(x, h - 1); }
            for (int y = 0; y < h; y++) { Mark(0, y); Mark(w - 1, y); }
            if (mask != null)
                for (int y = 1; y < h - 1; y++)
                    for (int x = 1; x < w - 1; x++)
                    {
                        int i = y * w + x;
                        if (mask[i] > 0 && (mask[i - 1] == 0 || mask[i + 1] == 0 || mask[i - w] == 0 || mask[i + w] == 0))
                            Mark(x, y);
                    }
            while (queue.Count > 0)
            {
                int i = queue.Dequeue(), x = i % w, y = i / w;
                Mark(x - 1, y); Mark(x + 1, y); Mark(x, y - 1); Mark(x, y + 1);
            }

            for (int i = 0; i < area.Length; i++)
                area[i] = area[i] == 0 && Open(i) ? (byte)255 : (byte)0;

            string title = erase ? "Erase Enclosed Areas" : "Fill Enclosed Areas";
            ApplySurroundingArea(document, layer, area, primary, erase, title);
        }

        // Mirrors PaintingTools.ApplyArea: respects selection coverage and the layer alpha lock,
        // then records the whole operation as a single history entry.
        private void ApplySurroundingArea(Document document, Layer layer, byte[] mask, SColor color,
            bool erase, string title)
        {
            if (layer.Settings.Adjustment != null) return;
            var pixels = Px.Get(layer.Bmp);
            var selection = document.Mask;
            int ink = color.ToArgb();
            for (int i = 0; i < pixels.Length; i++)
            {
                int amount = selection == null ? mask[i] : (mask[i] * selection[i] + 127) / 255;
                if (amount == 0) continue;
                int before = pixels[i];
                int result = erase
                    ? (before & 0xFFFFFF) | (((before >>> 24) * (255 - amount) / 255) << 24)
                    : Px.Over(before, (ink & 0xFFFFFF) | (((ink >>> 24) * amount / 255) << 24));
                pixels[i] = layer.Settings.AlphaLock ? Px.WithOriginalAlpha(before, result) : result;
            }
            Px.Set(layer.Bmp, pixels);
            document.Commit(title, preserveLayerAlpha: false);
        }

        private bool StillOnDocument(EditorTab tab, Document document) =>
            !windowClosed && activeTab == tab && ReferenceEquals(doc, document) && documents.Contains(tab);

        private static bool AnyNonZero(byte[] values)
        {
            foreach (var value in values) if (value != 0) return true;
            return false;
        }

        // ------------------------------------------------------------ dialogs

        private async Task<(int Tolerance, bool CompareAlpha)?> ShowColorRangeDialog()
        {
            var window = DialogShell("Select range around primary color", 360, 205);

            var tolerance = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 255,
                Increment = 1,
                Value = 32,
                FormatString = "0",
                ClipValueToMinMax = true,
            };
            AutomationProperties.SetName(tolerance, "Color tolerance");

            var compareAlpha = new CheckBox { Content = "Compare alpha", IsChecked = false };
            AutomationProperties.SetName(compareAlpha, "Compare alpha");

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 10,
            };
            var label = new TextBlock { Text = "Color tolerance", VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(label);
            Grid.SetColumn(tolerance, 1);
            grid.Children.Add(tolerance);
            Grid.SetRow(compareAlpha, 1);
            grid.Children.Add(compareAlpha);

            var stack = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
            stack.Children.Add(grid);
            var buttons = DialogButtons(out var ok, out var cancel);
            stack.Children.Add(buttons);
            window.Content = stack;

            bool accepted = false;
            ok.Click += (_, _) => { accepted = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();

            await window.ShowDialog(this);
            if (!accepted) return null;
            return ((int)Math.Clamp(Math.Round(tolerance.Value ?? 32), 0, 255), compareAlpha.IsChecked == true);
        }

        private async Task<int?> ShowPixelRadiusDialog(string title, int maximum = 400)
        {
            var window = DialogShell(title, 320, 175);

            var radius = new NumericUpDown
            {
                Minimum = 1,
                Maximum = maximum,
                Increment = 1,
                Value = 5,
                FormatString = "0",
                ClipValueToMinMax = true,
            };
            AutomationProperties.SetName(radius, "Pixels");

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto"),
                ColumnSpacing = 10,
                RowSpacing = 10,
            };
            var label = new TextBlock { Text = "Pixels", VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(label);
            Grid.SetColumn(radius, 1);
            grid.Children.Add(radius);

            var stack = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
            stack.Children.Add(grid);
            var buttons = DialogButtons(out var ok, out var cancel);
            stack.Children.Add(buttons);
            window.Content = stack;

            bool accepted = false;
            ok.Click += (_, _) => { accepted = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();

            await window.ShowDialog(this);
            if (!accepted) return null;
            return (int)Math.Clamp(Math.Round(radius.Value ?? 5), 1, maximum);
        }

        private static Window DialogShell(string title, double width, double height) => new()
        {
            Title = title,
            Width = width,
            Height = height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#252525")),
        };

        private static StackPanel DialogButtons(out Button ok, out Button cancel)
        {
            ok = new Button
            {
                Content = "OK", MinWidth = 84, IsDefault = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            cancel = new Button
            {
                Content = "Cancel", MinWidth = 84, IsCancel = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
            };
            row.Children.Add(cancel);
            row.Children.Add(ok);
            return row;
        }
    }
}
