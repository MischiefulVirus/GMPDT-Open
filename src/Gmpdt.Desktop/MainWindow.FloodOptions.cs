// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private ComboBoxItem floodReferenceMode;
        private StackPanel floodOptions;
        private NumericUpDown closeGaps;
        private Button designateFloodReference;
        private Button designateFloodFolder;
        private TextBlock closeGapsLabel;
        private TextBlock floodReferenceLabel;
        private bool restoreReferenceSampling;

        private bool IsFloodTool => tool is PaintTool.PaintBucket or PaintTool.EraserBucket or PaintTool.MagicWand;

        private bool CanSampleReference => IsFloodTool || tool == PaintTool.ColorPicker;
        private bool SamplesReference => floodReferenceMode != null &&
            ReferenceEquals(this.FindControl<ComboBox>("SamplingMode")?.SelectedItem, floodReferenceMode);

        private void UpdateFloodOptionsForTool()
        {
            var panel = this.FindControl<StackPanel>("SamplingOptions");
            var mode = this.FindControl<ComboBox>("SamplingMode");
            panel.IsVisible = CanSampleReference;

            if (floodOptions == null)
            {
                floodReferenceMode = new ComboBoxItem { Content = "Reference layer/folder" };
                closeGaps = new NumericUpDown
                {
                    Minimum = 0, Maximum = 32, Value = 0, Increment = 1, Width = 62,
                    FormatString = "0", Height = 26, MinHeight = 26, ClipValueToMinMax = true,
                };
                AutomationProperties.SetName(closeGaps, "Close gaps (pixels)");
                ToolTip.SetTip(closeGaps, "Bridge short breaks in line art when finding a contiguous region. 0 keeps normal behavior.");
                designateFloodReference = new Button { Content = "Use Active as Reference", Height = 26, MinHeight = 26 };
                designateFloodReference.Click += (_, _) => ToggleActiveFloodReference();
                designateFloodFolder = new Button { Content = "Use Active Folder", Height = 26, MinHeight = 26 };
                AutomationProperties.SetName(designateFloodFolder, "Use active layer folder as reference");
                designateFloodFolder.Click += (_, _) => SetActiveFloodReference(folder: true);
                closeGapsLabel = new TextBlock { Text = "Close gaps (px):", VerticalAlignment = VerticalAlignment.Center };
                floodReferenceLabel = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 160,
                    TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                };
                floodOptions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    Children =
                    {
                        closeGapsLabel, closeGaps, designateFloodReference, designateFloodFolder, floodReferenceLabel,
                    },
                };
                panel.Children.Add(floodOptions);
                mode.SelectionChanged += (_, _) => SyncFloodOptions();
                this.FindControl<ComboBox>("ContiguousMode").SelectionChanged += (_, _) => SyncFloodOptions();
            }

            if (CanSampleReference && !mode.Items.Contains(floodReferenceMode))
            {
                mode.Items.Add(floodReferenceMode);
                mode.Width = 165;
                if (restoreReferenceSampling) mode.SelectedItem = floodReferenceMode;
            }
            else if (!CanSampleReference && mode.Items.Contains(floodReferenceMode))
            {
                restoreReferenceSampling = ReferenceEquals(mode.SelectedItem, floodReferenceMode);
                if (restoreReferenceSampling) mode.SelectedIndex = 0;
                mode.Items.Remove(floodReferenceMode);
                mode.Width = 110;
            }

            SyncFloodOptions();
        }

        private Layer FindFloodReference(Document document) =>
            document?.Layers.LastOrDefault(layer => layer.Settings.FloodReference && layer.Settings.Adjustment == null);

        private void SyncFloodOptions()
        {
            if (floodOptions == null) return;
            floodOptions.IsVisible = CanSampleReference;
            closeGapsLabel.IsVisible = closeGaps.IsVisible = IsFloodTool;
            closeGaps.IsEnabled = FloodContiguous;
            bool useReference = CanSampleReference && SamplesReference;
            var reference = FindFloodReference(doc);
            var active = doc?.Active;
            var activeFolder = active?.Settings.FolderId;
            bool useFolder = reference?.Settings.FloodReferenceFolder == true && reference.Settings.FolderId != null;
            designateFloodReference.IsVisible = useReference;
            designateFloodFolder.IsVisible = useReference && activeFolder != null;
            floodReferenceLabel.IsVisible = useReference;
            if (!useReference) return;

            designateFloodReference.IsEnabled = active != null && active.Settings.Adjustment == null;
            designateFloodFolder.IsEnabled = designateFloodReference.IsEnabled && activeFolder != null;
            designateFloodReference.Content = !useFolder && reference != null && ReferenceEquals(reference, active)
                ? "Clear Reference" : "Use Active as Reference";
            designateFloodFolder.Content = useFolder && reference.Settings.FolderId == activeFolder
                ? "Clear Folder Reference" : "Use Active Folder";
            floodReferenceLabel.Text = reference == null ? "No reference selected" : useFolder
                ? reference.Settings.FolderName ?? "Reference folder" : reference.Name;
            ToolTip.SetTip(floodReferenceLabel, floodReferenceLabel.Text);
        }

        internal void ToggleActiveFloodReference() => SetActiveFloodReference(folder: false);

        internal void SetActiveFloodReference(bool folder)
        {
            if (doc == null || doc.Active.Settings.Adjustment != null || folder && doc.Active.Settings.FolderId == null) return;
            EndInteractions();
            FinishCanvasDraft();
            var active = doc.Active;
            var current = FindFloodReference(doc);
            string folderId = folder ? active.Settings.FolderId : null;
            bool marked = current != null && (folder
                ? current.Settings.FloodReferenceFolder && current.Settings.FolderId == folderId
                : ReferenceEquals(current, active) && !current.Settings.FloodReferenceFolder);
            foreach (var layer in doc.Layers)
            {
                bool next = !marked && ReferenceEquals(layer, active);
                bool nextFolder = next && folder;
                if (layer.Settings.FloodReference != next || layer.Settings.FloodReferenceFolder != nextFolder)
                    layer.Settings = layer.Settings with { FloodReference = next, FloodReferenceFolder = nextFolder };
            }
            doc.Commit(marked ? "Clear Flood Reference" : folder ? "Set Folder as Flood Reference" : "Set Flood Reference", pixels: false);
            SyncFloodOptions();
        }

        private System.Drawing.Color? SampleReferencePixel(Document document, int x, int y)
        {
            var reference = FindFloodReference(document);
            if (reference == null) return null;
            if (reference.Settings.FloodReferenceFolder && reference.Settings.FolderId is string folder)
            {
                using var composite = Document.Compose(document.Layers.Where(layer => layer.Settings.FolderId == folder), document.W, document.H);
                return composite.GetPixel(x, y);
            }
            return reference.Bmp.GetPixel(x, y);
        }

        private int[] GetReferencePixels(Document document, int[] knownActivePixels = null)
        {
            var reference = FindFloodReference(document);
            if (reference == null) return null;
            if (reference.Settings.FloodReferenceFolder && reference.Settings.FolderId is string folder)
            {
                using var composite = Document.Compose(document.Layers.Where(layer => layer.Settings.FolderId == folder), document.W, document.H);
                return Px.Get(composite);
            }
            return ReferenceEquals(reference, document.Active) && knownActivePixels != null
                ? knownActivePixels : Px.Get(reference.Bmp);
        }

        // Return null for an unconfigured reference rather than silently flooding the wrong layer.
        private byte[] CreateToolFloodMask(Document document, int x, int y, int[] knownActivePixels = null)
        {
            int[] pixels = SamplesReference ? GetReferencePixels(document, knownActivePixels)
                : SampleImage ? Px.Get(document.Composite()) : knownActivePixels ?? Px.Get(document.Active.Bmp);
            if (pixels == null) return null;
            return FloodGapClosing.FindRegion(pixels, document.W, document.H, x, y,
                FloodTolerance, FloodContiguous, (int)(closeGaps?.Value ?? 0m));
        }
    }

    internal static class FloodGapClosing
    {
        internal static byte[] FindRegion(int[] pixels, int width, int height, int x, int y,
            int tolerance, bool contiguous, int gapSize)
        {
            gapSize = Math.Clamp(gapSize, 0, 32);
            if (gapSize == 0 || !contiguous || x < 0 || x >= width || y < 0 || y >= height)
                return Px.Flood(pixels, width, height, x, y, tolerance, contiguous);

            int seedIndex = y * width + x;
            int seed = pixels[seedIndex];
            int threshold = (int)(tolerance * 2.55);
            bool Matches(int argb) =>
                Math.Abs((argb >>> 24) - (seed >>> 24)) <= threshold &&
                Math.Abs(((argb >> 16) & 255) - ((seed >> 16) & 255)) <= threshold &&
                Math.Abs(((argb >> 8) & 255) - ((seed >> 8) & 255)) <= threshold &&
                Math.Abs((argb & 255) - (seed & 255)) <= threshold;

            // The matcher works relative to the seed (including a transparent line-art background).
            // Bridge only runs bracketed by original boundary pixels, never from another bridge or
            // to the edge of the image. Do not modify either the reference or the painted layer.
            int[] barriers = new int[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
                if (!Matches(pixels[i])) barriers[i] = 1;
            void Bridge(int start, int stride, int length)
            {
                int previous = -1;
                for (int j = 0, i = start; j < length; j++, i += stride)
                {
                    if (barriers[i] != 1) continue;
                    int open = j - previous - 1;
                    if (previous > 0 && j + 1 < length && open > 0 && open <= gapSize &&
                        barriers[start + (previous - 1) * stride] == 1 && barriers[i + stride] == 1)
                        for (int k = i - open * stride; k < i; k += stride) barriers[k] = 2;
                    previous = j;
                }
            }
            for (int row = 0; row < height; row++) Bridge(row * width, 1, width);
            for (int column = 0; column < width; column++) Bridge(column, width, height);

            return barriers[seedIndex] == 0
                ? Px.Flood(barriers, width, height, x, y, 0, true)
                : new byte[pixels.Length];
        }
    }
}
