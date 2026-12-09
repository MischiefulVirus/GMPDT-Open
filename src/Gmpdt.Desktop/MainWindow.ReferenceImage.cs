// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private Window referenceWindow;
        private bool openingReferenceImage;

        private async void OnOpenReferenceImage(object sender, RoutedEventArgs e)
        {
            if (openingReferenceImage || windowClosed) return;
            openingReferenceImage = true;
            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Open Reference Image",
                    AllowMultiple = false,
                    FileTypeFilter = RasterImportTypes(),
                });
                if (files.Count == 0 || windowClosed) return;

                using var file = files[0];
                string path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path))
                    throw new IOException("Choose an image stored on this computer.");
                await ShowReferenceImageAsync(path);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not open reference image", error.Message);
            }
            finally { openingReferenceImage = false; }
        }

        private static System.Drawing.Bitmap LoadReferenceBitmap(string path)
        {
            try { return ImageCodecs.Load(path); }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("The selected file could not be decoded as an image.", error);
            }
        }

        // Shared ImageCodecs handles the same raster formats as other imports. Do not create or
        // activate a Document: references are independent of the canvas and undo history.
        internal async Task ShowReferenceImageAsync(string path)
        {
            if (windowClosed) return;
            using var encoded = await Task.Run(() =>
            {
                using var decoded = LoadReferenceBitmap(path);
                var png = new MemoryStream();
                try
                {
                    decoded.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                    png.Position = 0;
                    return png;
                }
                catch { png.Dispose(); throw; }
            });
            if (windowClosed) return;

            var bitmap = new Bitmap(encoded);
            var picture = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            var window = new Window
            {
                Title = "Reference • " + Path.GetFileName(path),
                Width = 425,
                Height = 455,
                ShowInTaskbar = false,
                Topmost = true,
                Background = Brushes.Black,
                Content = picture,
            };

            void ReleaseImage()
            {
                if (ReferenceEquals(referenceWindow, window)) referenceWindow = null;
                picture.Source = null;
                bitmap.Dispose();
            }

            window.Closed += (_, _) => ReleaseImage();
            try { window.Show(this); }
            catch
            {
                ReleaseImage();
                throw;
            }

            // Replace only once loading and showing succeeds; a bad file leaves the old view up.
            var previous = referenceWindow;
            referenceWindow = window;
            previous?.Close();
        }
    }
}
