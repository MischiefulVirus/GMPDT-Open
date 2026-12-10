// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private const string DefaultLayerFolderName = "Layer Folder";

        private async void OnCreateLayerFolder(object sender, RoutedEventArgs e) => await CreateLayerFolderAsync();
        private async void OnOffsetLayerFolder(object sender, RoutedEventArgs e) => await OffsetLayerFolderAsync();
        private void OnUngroupLayerFolder(object sender, RoutedEventArgs e) => UngroupLayerFolder();
        private async void OnMoveLayerFolderUp(object sender, RoutedEventArgs e) => await MoveLayerFolderAsync(1);
        private async void OnMoveLayerFolderDown(object sender, RoutedEventArgs e) => await MoveLayerFolderAsync(-1);
        private void OnToggleFolderVisibility(object sender, RoutedEventArgs e) => ToggleFolderVisibility();

        internal async Task CreateLayerFolderAsync()
        {
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null || document.Cur <= 0) return;

            int index = document.Cur;
            var selected = document.Active;
            var below = document.Layers[index - 1];
            if (selected.Settings.FolderId != null || below.Settings.FolderId != null)
            {
                await Dialogs.Info(this, "Create folder", "Select two adjacent layers outside an existing folder.");
                return;
            }

            var name = new TextBox { Text = DefaultLayerFolderName, MaxLength = 100, MinWidth = 220 };
            var accepted = await ShowLayerFolderDialog("New layer folder", ("Name", name));
            if (!accepted || !OriginalPairStillCurrent()) return;

            EndInteractions();
            FinishCanvasDraft();
            if (!OriginalPairStillCurrent()) return;

            string folderName = name.Text?.Trim();
            if (string.IsNullOrEmpty(folderName)) folderName = DefaultLayerFolderName;
            string folderId = Guid.NewGuid().ToString("N");
            selected.Settings = selected.Settings with { FolderId = folderId, FolderName = folderName };
            below.Settings = below.Settings with { FolderId = folderId, FolderName = folderName };
            document.Commit("Create Layer Folder", false);
            view.Refresh();

            bool OriginalPairStillCurrent() =>
                ActiveLayerStillCurrent(tab, document, selected, index) &&
                ReferenceEquals(document.Layers[index - 1], below) &&
                selected.Settings.FolderId == null && below.Settings.FolderId == null;
        }

        private static Layer[] LayerFolderMembers(Document document)
        {
            var id = document?.Active.Settings.FolderId;
            return id == null ? Array.Empty<Layer>() : document.Layers.Where(layer => layer.Settings.FolderId == id).ToArray();
        }

        internal void UngroupLayerFolder()
        {
            EndInteractions();
            FinishCanvasDraft();
            var document = doc;
            var members = LayerFolderMembers(document);
            if (members.Length == 0) return;

            foreach (var layer in members)
                layer.Settings = layer.Settings with { FolderId = null, FolderName = null };
            document.Commit("Ungroup Layer Folder", false);
            view.Refresh();
        }

        internal void ToggleFolderVisibility()
        {
            EndInteractions();
            FinishCanvasDraft();
            var document = doc;
            var members = LayerFolderMembers(document);
            if (members.Length == 0) return;

            bool show = !members.Any(layer => layer.Visible);
            foreach (var layer in members) layer.Visible = show;
            document.Commit("Layer Folder Visibility", false);
            view.Refresh();
        }

        internal async Task MoveLayerFolderAsync(int direction)
        {
            if (direction is not (-1 or 1)) return;
            EndInteractions();
            FinishCanvasDraft();
            var document = doc;
            var members = LayerFolderMembers(document);
            if (members.Length == 0) return;

            int first = document.Layers.IndexOf(members[0]);
            int last = document.Layers.IndexOf(members[^1]);
            if (last - first + 1 != members.Length)
            {
                await Dialogs.Info(this, "Move folder", "Make the folder's layers adjacent before reordering the folder.");
                return;
            }

            int adjacent = direction > 0 ? last + 1 : first - 1;
            if (adjacent < 0 || adjacent >= document.Layers.Count) return;

            string group = document.Layers[adjacent].Settings.FolderId;
            int count = 1;
            while (group != null && adjacent + direction * count >= 0 &&
                adjacent + direction * count < document.Layers.Count &&
                document.Layers[adjacent + direction * count].Settings.FolderId == group)
                count++;

            var selected = document.Active;
            document.Layers.RemoveRange(first, members.Length);
            document.Layers.InsertRange(first + direction * count, members);
            document.Cur = document.Layers.IndexOf(selected);
            document.Commit("Move Layer Folder", false);
            view.Refresh();
        }

        internal async Task OffsetLayerFolderAsync()
        {
            var tab = activeTab;
            var document = tab?.Document;
            var originalMembers = LayerFolderMembers(document);
            if (originalMembers.Length == 0) return;
            int index = document.Cur;
            var selected = document.Active;
            string group = selected.Settings.FolderId;

            static NumericUpDown OffsetNumber() => new()
            {
                Minimum = -20000, Maximum = 20000, Value = 0, Increment = 1, FormatString = "0", MinWidth = 100,
            };
            var x = OffsetNumber();
            var y = OffsetNumber();
            var accepted = await ShowLayerFolderDialog("Offset layer folder", ("Horizontal pixels", x), ("Vertical pixels", y));
            if (!accepted || !OriginalFolderStillCurrent()) return;

            EndInteractions();
            FinishCanvasDraft();
            if (!OriginalFolderStillCurrent()) return;
            int dx = (int)(x.Value ?? 0), dy = (int)(y.Value ?? 0);
            if (dx == 0 && dy == 0) return;

            // Prepare all replacements first. If any allocation or render fails, the folder
            // and the current history remain untouched. Adjustment layers have no raster.
            var prepared = new List<(Layer Layer, SD.Bitmap Bitmap, LayerSettings Settings, byte[] Mask)>();
            try
            {
                foreach (var layer in originalMembers)
                {
                    var mask = Document.OffsetRasterMask(layer, dx, dy);
                    if (layer.Settings.Adjustment != null)
                    {
                        if (mask != null) prepared.Add((layer, null, layer.Settings, mask));
                        continue;
                    }
                    var settings = OffsetFolderLayerSettings(layer.Settings, dx, dy);
                    if (settings.ComicPanels is { } borders)
                    {
                        var translated = borders with { Panels = borders.Panels
                            .Select(panel => panel with { X = panel.X + dx, Y = panel.Y + dy }).ToArray() };
                        if (!translated.IsValid(document.W, document.H))
                            throw new InvalidOperationException("This offset would cut off an editable comic panel border.");
                        settings = settings with { ComicPanels = translated };
                    }
                    var bitmap = settings.VectorInk?.Render(document.W, document.H) ?? Px.Make(document.W, document.H);
                    prepared.Add((layer, bitmap, settings, mask));
                    if (settings.VectorInk != null) continue;
                    using var graphics = SD.Graphics.FromImage(bitmap);
                    graphics.CompositingMode = SD2D.CompositingMode.SourceCopy;
                    graphics.DrawImageUnscaled(layer.Bmp, dx, dy);
                }
            }
            catch (Exception error)
            {
                foreach (var entry in prepared) entry.Bitmap?.Dispose();
                await Dialogs.Info(this, "Offset layer folder", error.Message);
                return;
            }

            foreach (var entry in prepared)
            {
                if (entry.Bitmap != null)
                {
                    entry.Layer.Bmp.Dispose();
                    entry.Layer.Bmp = entry.Bitmap;
                    entry.Layer.Dirty = true;
                }
                entry.Layer.Settings = entry.Settings;
                entry.Layer.RasterMask = entry.Mask;
            }
            document.Commit("Offset Layer Folder", false);
            view.Refresh();

            bool OriginalFolderStillCurrent() =>
                ActiveLayerStillCurrent(tab, document, selected, index) &&
                selected.Settings.FolderId == group &&
                LayerFolderMembers(document).SequenceEqual(originalMembers);
        }

        private static LayerSettings OffsetFolderLayerSettings(LayerSettings settings, int dx, int dy)
        {
            if (settings.HasArtworkFrame)
                settings = settings.MapArtwork((x, y) => (x + dx, y + dy));
            var text = settings.Text;
            if (text != null) settings = settings with { Text = text with { X = text.X + dx, Y = text.Y + dy } };
            if (settings.VectorInk is { } ink)
                settings = settings with { VectorInk = ink.Offset(dx, dy) ??
                    throw new InvalidOperationException("The editable ink offset is out of range.") };
            var shape = settings.Shape;
            if (shape == null) return settings;

            var geometry = (float[])shape.Geometry?.Clone();
            if (geometry != null)
            {
                for (int i = 0; i + 1 < geometry.Length; i += 2)
                {
                    if (i == 10) continue; // Saved source bounds size is a length, not a point.
                    geometry[i] += dx;
                    geometry[i + 1] += dy;
                }
            }
            return settings with { Shape = shape with { X = shape.X + dx, Y = shape.Y + dy, Geometry = geometry } };
        }

        private async Task<bool> ShowLayerFolderDialog(string title,
            params (string Label, Control Input)[] fields)
        {
            var dialog = new Window
            {
                Title = title, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
                ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            var panel = new StackPanel { Spacing = 12, Margin = new Thickness(18) };
            foreach (var (label, input) in fields)
            {
                AutomationProperties.SetName(input, label);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("135,8,*") };
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(input, 2);
                row.Children.Add(input);
                panel.Children.Add(row);
            }
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84 };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 84 };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            panel.Children.Add(buttons);
            dialog.Content = panel;
            bool accepted = false;
            ok.Click += (_, _) => { accepted = true; dialog.Close(); };
            cancel.Click += (_, _) => dialog.Close();
            dialog.Opened += (_, _) => fields[0].Input.Focus();
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key != Avalonia.Input.Key.Escape) return;
                e.Handled = true;
                dialog.Close();
            };
            await dialog.ShowDialog(this);
            return accepted;
        }
    }
}
