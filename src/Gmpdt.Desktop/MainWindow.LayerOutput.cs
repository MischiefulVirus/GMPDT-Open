// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;
using SDI = System.Drawing.Imaging;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly FilePickerFileType LayerPngFileType = new("PNG image")
        {
            Patterns = new[] { "*.png" },
            MimeTypes = new[] { "image/png" },
            AppleUniformTypeIdentifiers = new[] { "public.png" },
        };

        private async void OnExportActiveLayer(object sender, RoutedEventArgs e)
        {
            var document = doc;
            if (document == null) return;
            FinishCanvasDraft();
            if (windowClosed || doc != document) return;
            var layer = document.Active;
            if (layer.Settings.Draft)
            {
                await Dialogs.Info(this, "Export layer", "Draft layers are not exported. Remove the draft flag first.");
                return;
            }
            if (layer.Settings.Adjustment != null)
            {
                await Dialogs.Info(this, "Export layer",
                    "Adjustment layers contain effect settings. Export the composite to include their output.");
                return;
            }

            try
            {
                using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Export Active Layer as PNG",
                    SuggestedStartLocation = await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Pictures),
                    SuggestedFileName = LayerOutputFileStem(layer.Name),
                    DefaultExtension = "png",
                    FileTypeChoices = new[] { LayerPngFileType },
                    // Confirm the actual filename after any extension is added.
                    ShowOverwritePrompt = false,
                });
                if (file == null || windowClosed || doc != document || document.Active != layer) return;

                await ExportPickedActiveLayerAsync(document, layer, file.TryGetLocalPath());
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not export layer", error.Message);
            }
        }

        internal async Task ExportPickedActiveLayerAsync(Document document, Layer layer, string path)
        {
            if (windowClosed || doc != document || document.Active != layer) return;
            if (string.IsNullOrEmpty(path))
                throw new IOException("Choose a local file for the layer PNG.");
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".png";
            bool overwrite = File.Exists(path);
            if (overwrite && !await Dialogs.Confirm(this, "Replace existing layer PNG?",
                $"Replace {Path.GetFileName(path)} with the exported layer?")) return;
            if (windowClosed || doc != document || document.Active != layer
                || layer.Settings.Draft || layer.Settings.Adjustment != null) return;

            using var bitmap = Px.Clone(layer.Bmp);
            // Commit only after encoding succeeds, and don't overwrite a late-arriving file.
            await Task.Run(() => AtomicDocumentWrite.Write(path,
                staging => bitmap.Save(staging, SDI.ImageFormat.Png), overwrite));
        }

        private async void OnExportAllLayers(object sender, RoutedEventArgs e)
        {
            var document = doc;
            if (document == null) return;
            FinishCanvasDraft();
            if (windowClosed || doc != document) return;
            try
            {
                var results = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Export individual layer PNGs",
                    SuggestedStartLocation = await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Pictures),
                    AllowMultiple = false,
                });
                if (results.Count == 0) return;
                using var folder = results[0];
                if (windowClosed || doc != document) return;
                var path = folder.TryGetLocalPath();
                if (string.IsNullOrEmpty(path))
                    throw new IOException("Choose a local folder for the layer PNGs.");
                ExportLayerOutput(document, path);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not export layers", error.Message);
            }
        }

        // Use the union of platform-specific invalid characters and WinForms' Windows set,
        // so exported layer names are usable on both platforms.
        internal static string LayerOutputFileStem(string name)
        {
            const string windowsInvalid = "<>:\"/\\|?*";
            char[] platformInvalid = Path.GetInvalidFileNameChars();
            string stem = string.Concat((name ?? "").Select(ch => ch < 32 ||
                windowsInvalid.Contains(ch) || platformInvalid.Contains(ch) ? '_' : ch)).Trim().TrimEnd('.');
            if (stem.Length == 0) return "Layer";
            if (stem.Length > 96)
                stem = stem[..(char.IsHighSurrogate(stem[95]) ? 95 : 96)];

            string device = stem.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (device is "CON" or "PRN" or "AUX" or "NUL" ||
                (device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) ||
                    device.StartsWith("LPT", StringComparison.Ordinal)) && device[3] is >= '1' and <= '9'))
                stem = "_" + stem[..Math.Min(95, stem.Length)];
            return stem;
        }

        internal static IReadOnlyList<string> ExportLayerOutput(Document document, string directory)
        {
            var written = new List<string>();
            int number = 0;
            foreach (var layer in document.Layers)
            {
                if (layer.Settings.Adjustment != null || layer.Settings.Draft) continue;
                string stem = Path.Combine(directory,
                    $"{(++number).ToString("00", System.Globalization.CultureInfo.InvariantCulture)} {LayerOutputFileStem(layer.Name)}");
                // Encode once to an exclusively owned temporary file, then move without
                // overwriting. Checking File.Exists alone would lose the race with a new file.
                string staging = Path.Combine(directory, ".gmpdt-layer-" + Guid.NewGuid().ToString("N") + ".tmp");
                bool ownsStaging = false;
                try
                {
                    using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        ownsStaging = true;
                        layer.Bmp.Save(stream, SDI.ImageFormat.Png);
                    }

                    for (int suffix = 1; ; suffix++)
                    {
                        string target = suffix == 1 ? stem + ".png" : stem + $" ({suffix}).png";
                        try
                        {
                            File.Move(staging, target, overwrite: false);
                            ownsStaging = false;
                            written.Add(target);
                            break;
                        }
                        catch (IOException) when (File.Exists(target) || Directory.Exists(target))
                        {
                            // Another entry took this name; preserve it and try the following suffix.
                        }
                    }
                }
                finally
                {
                    if (ownsStaging) File.Delete(staging);
                }
            }
            return written;
        }

        private async void OnAddScreentoneLayer(object sender, RoutedEventArgs e) => await AddScreentoneLayerAsync();

        internal async Task AddScreentoneLayerAsync()
        {
            var document = doc;
            if (document == null) return;

            var spacing = ScreentoneNumber("Spacing", 12, 2, 128);
            var size = ScreentoneNumber("Dot size %", 40, 5, 100);
            var fields = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                ColumnSpacing = 12,
                RowSpacing = 8,
            };
            AddField("Spacing", spacing, 0);
            AddField("Dot size %", size, 1);

            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
            var dialog = new Window
            {
                Title = "Screentone layer",
                Width = 355,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Spacing = 14,
                    Children =
                    {
                        fields,
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                            Spacing = 8, Children = { cancel, ok },
                        },
                    },
                },
            };

            (int Spacing, int Size)? result = null;
            ok.Click += (_, _) =>
            {
                if (spacing.Value is not decimal pixels || size.Value is not decimal percent) return;
                result = ((int)pixels, (int)percent);
                dialog.Close();
            };
            cancel.Click += (_, _) => dialog.Close();
            await dialog.ShowDialog(this);
            if (result is not { } chosen || windowClosed || doc != document) return;
            try
            {
                FinishCanvasDraft();
                if (!windowClosed && doc == document)
                    InsertScreentoneLayer(document, primary, chosen.Spacing, chosen.Size);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not add screentone layer", error.Message);
            }

            void AddField(string label, Control field, int row)
            {
                var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(caption, row);
                Grid.SetRow(field, row);
                Grid.SetColumn(field, 1);
                fields.Children.Add(caption);
                fields.Children.Add(field);
            }
        }

        private static NumericUpDown ScreentoneNumber(string name, int value, int minimum, int maximum)
        {
            var field = new NumericUpDown
            {
                Value = value,
                Minimum = minimum,
                Maximum = maximum,
                Increment = 1,
                FormatString = "0",
                ClipValueToMinMax = true,
            };
            AutomationProperties.SetName(field, name);
            return field;
        }

        internal static void InsertScreentoneLayer(Document document, SD.Color color, int spacing, int sizePercent)
        {
            if (spacing is < 2 or > 128) throw new ArgumentOutOfRangeException(nameof(spacing));
            if (sizePercent is < 5 or > 100) throw new ArgumentOutOfRangeException(nameof(sizePercent));

            var bitmap = Px.Make(document.W, document.H);
            bool inserted = false;
            try
            {
                float diameter = spacing * (float)sizePercent / 100;
                using (var graphics = SD.Graphics.FromImage(bitmap))
                using (var ink = new SD.SolidBrush(color))
                {
                    graphics.SmoothingMode = SD2D.SmoothingMode.AntiAlias;
                    for (int y = 0; y < document.H; y += spacing)
                        for (int x = y / spacing % 2 * (spacing / 2); x < document.W; x += spacing)
                            graphics.FillEllipse(ink, x - diameter / 2, y - diameter / 2, diameter, diameter);
                }
                if (document.Mask != null)
                {
                    var pixels = Px.Get(bitmap);
                    for (int i = 0; i < pixels.Length; i++) pixels[i] = Px.Lerp(0, pixels[i], document.Mask[i]);
                    Px.Set(bitmap, pixels);
                }
                int layerIndex = document.Cur + 1;
                document.Layers.Insert(layerIndex, new Layer(bitmap, "Screentone"));
                inserted = true;
                document.Cur = layerIndex;
                document.Commit("Add Screentone Layer");
            }
            finally
            {
                if (!inserted) bitmap.Dispose();
            }
        }
    }
}
