// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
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

        private async void OnImportLayer(object sender, RoutedEventArgs e)
        {
            var document = doc;
            if (document == null || windowClosed) return;

            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Open",
                    AllowMultiple = false,
                    FileTypeFilter = RasterImportTypes(),
                });
                if (files.Count == 0) return;

                using var file = files[0];
                if (windowClosed || doc != document) return;
                var path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path))
                    throw new InvalidOperationException("Choose a local image file.");
                await ImportLayerFromFileAsync(path);
            }
            catch (Exception error)
            {
                if (!windowClosed && doc == document)
                    await Dialogs.Info(this, "Could not import layer", error.Message);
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
