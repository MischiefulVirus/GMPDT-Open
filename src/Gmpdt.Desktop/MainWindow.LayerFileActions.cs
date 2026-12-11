// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static FilePickerFileType[] RasterImportTypes()
        {
            // The original Import From File and reference picker use ImportFilter, not the
            // Open filter that also offers layered OpenRaster projects.
            var entries = ImageCodecs.ImportFilter.Split('|');
            return new[]
            {
                new FilePickerFileType(entries[0]) { Patterns = entries[1].Split(';') },
                new FilePickerFileType(entries[2]) { Patterns = new[] { "*" } },
            };
        }

        private async void OnImportLayer(object sender, RoutedEventArgs e) =>
            await ImportLayerWithPickerAsync(async () =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Open",
                    AllowMultiple = false,
                    FileTypeFilter = RasterImportTypes(),
                });
                if (files.Count == 0) return null;

                using var file = files[0];
                return file.TryGetLocalPath() ?? string.Empty;
            });

        internal async Task<bool> ImportLayerWithPickerAsync(Func<Task<string>> pickPath)
        {
            var document = doc;
            if (document == null || windowClosed) return false;
            var targetLayer = document.Active;

            try
            {
                string path = await pickPath();
                if (path == null || windowClosed || doc != document) return false;
                if (document.Active != targetLayer)
                {
                    this.FindControl<TextBlock>("StatusLeft").Text =
                        "Import canceled: the active layer changed. Import again on the intended layer.";
                    return false;
                }
                if (string.IsNullOrEmpty(path))
                    throw new InvalidOperationException("Choose a local image file.");
                return await ImportLayerFromFileAsync(path);
            }
            catch (Exception error)
            {
                if (!windowClosed && doc == document)
                    await Dialogs.Info(this, "Could not import layer", error.Message);
                return false;
            }
        }

        internal Task<bool> ImportLayerFromFileAsync(string path)
        {
            if (doc == null || windowClosed || string.IsNullOrEmpty(path))
                return Task.FromResult(false);

            // WinForms finishes a pending canvas edit after picker acceptance but before
            // decoding. It does not finish a live gradient: starting placement cancels that.
            FinishShape();
            FinishPlacement();
            FinishSelectionTransform();

            // Use the raster decoder even if the user chooses All files. WinForms loads an
            // ORA composite for canvas drops, but Import From File has no such special case.
            var bitmap = DocumentIo.OpenLocalRaster(path);
            return StagePlacedBitmapAsync(bitmap, Path.GetFileNameWithoutExtension(path),
                newLayer: true, SD.PointF.Empty);
        }

        private void OnFlipLayerHorizontal(object sender, RoutedEventArgs e) => FlipActiveLayer(true);
        private void OnFlipLayerVertical(object sender, RoutedEventArgs e) => FlipActiveLayer(false);

        private void FlipActiveLayer(bool horizontal)
        {
            if (doc == null || windowClosed) return;
            doc.FlipLayer(horizontal);
            view.Refresh();
        }
    }
}
