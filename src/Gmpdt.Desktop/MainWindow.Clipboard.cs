// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone
{
    /// <summary>Decoded, non-premultiplied ARGB pixels taken from a clipboard image.</summary>
    internal sealed class ClipboardImage
    {
        public ClipboardImage(int width, int height, int[] pixels)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (pixels == null || pixels.Length != (long)width * height) throw new ArgumentException("Pixel buffer is too small.", nameof(pixels));
            Width = width;
            Height = height;
            Pixels = pixels;
        }

        public int Width { get; }
        public int Height { get; }
        public int[] Pixels { get; }
    }

    /// <summary>
    /// Clipboard seam used by the editor. The default implementation talks to the platform
    /// clipboard; headless tests supply an in-memory implementation instead.
    /// </summary>
    internal interface IImageClipboard
    {
        Task<ClipboardImage> ReadImageAsync();
        Task WritePngAsync(byte[] png);
    }

    public sealed partial class MainWindow
    {
        private Task clipboardPublication = Task.CompletedTask;
        private ClipboardImage clipboard;
        private IImageClipboard clipboardOverride;
        private IImageClipboard clipboardService;

        /// <summary>Replaces the platform clipboard. Intended for headless tests only.</summary>
        internal IImageClipboard ClipboardOverride
        {
            get => clipboardOverride;
            set => clipboardOverride = value;
        }

        private IImageClipboard ActiveClipboard =>
            clipboardOverride ?? (clipboardService ??= new AvaloniaImageClipboard(() => this.Clipboard));

        // ------------------------------------------------------------ edit commands
        private async void CopySelection(bool cut)
        {
            var document = doc;
            if (document == null) return;
            if (cut && !document.HasSel)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Select an area before cutting.";
                return;
            }

            var original = Px.Get(document.Active.Bmp);

            // Keep a synchronous in-app copy so repeated copy/paste inside GMPDT does not
            // depend on the platform clipboard round-trip.
            var copied = (int[])original.Clone();
            if (document.Mask != null)
            {
                for (int i = 0; i < copied.Length; i++)
                    if (document.Mask[i] == 0) copied[i] = 0;
            }
            clipboard = new ClipboardImage(document.W, document.H, copied);

            var publish = BuildPublishImage(document, copied);
            if (!cut)
                this.FindControl<TextBlock>("StatusLeft").Text = document.HasSel ? "Copied selection." : "Copied layer.";

            if (cut)
            {
                var erased = document.ApplyMask(original, new int[original.Length]);
                Px.Set(document.Active.Bmp, erased);
                document.Touch();
                document.Commit("Cut");
                view.Refresh();
            }

            var previous = clipboardPublication;
            clipboardPublication = PublishClipboardAsync(publish, previous);
            await clipboardPublication;
        }

        private async void PasteClipboard()
        {
            var document = doc;
            if (document == null) return;
            var tab = documents.Find(item => item.Document == document);

            var history = document.Hist[document.HI];
            ClipboardImage image = clipboard;
            if (image == null)
            {
                // Wait for any in-flight publication before reading the platform clipboard.
                await clipboardPublication;
                try { image = await ActiveClipboard.ReadImageAsync(); }
                catch (Exception) { image = null; }
            }

            // The document may have changed (or the window closed) while the platform
            // clipboard was being read; never paste into a stale editor surface.
            if (windowClosed || doc != document || tab == null || !documents.Contains(tab) ||
                document.Hist[document.HI] != history || painting) return;
            if (image == null || image.Width <= 0 || image.Height <= 0)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Clipboard does not contain an image.";
                return;
            }

            PlaceClipboardImage(document, image);
        }

        /// <summary>
        /// Places a clipboard image on a new layer. Smaller images are centred at their
        /// native size; images larger than the canvas are cropped around the centre.
        /// This is the fit/crop placement used for external and differently sized images.
        /// </summary>
        private void PlaceClipboardImage(Document document, ClipboardImage image)
        {
            document.AddLayer(false);
            var layer = document.Active;
            layer.Name = "Pasted";

            var target = new int[document.W * document.H];
            int offsetX = (document.W - image.Width) / 2;
            int offsetY = (document.H - image.Height) / 2;
            int x0 = Math.Max(0, offsetX), y0 = Math.Max(0, offsetY);
            int x1 = Math.Min(document.W, offsetX + image.Width);
            int y1 = Math.Min(document.H, offsetY + image.Height);
            for (int y = y0; y < y1; y++)
            {
                int sourceRow = (y - offsetY) * image.Width;
                int targetRow = y * document.W;
                for (int x = x0; x < x1; x++)
                    target[targetRow + x] = image.Pixels[sourceRow + (x - offsetX)];
            }

            Px.Set(layer.Bmp, target);
            document.Touch();
            document.Commit("Paste");
            view.Refresh();
        }

        private async Task PublishClipboardAsync(ClipboardImage image, Task previous)
        {
            try
            {
                await previous;
                var png = await Task.Run(() => EncodePng(image));
                if (windowClosed) return;
                await ActiveClipboard.WritePngAsync(png);
            }
            catch (Exception error)
            {
                if (!windowClosed)
                    this.FindControl<TextBlock>("StatusLeft").Text = "Clipboard unavailable: " + error.Message;
            }
        }

        private static ClipboardImage BuildPublishImage(Document document, int[] pixels)
        {
            if (document.Mask == null) return new ClipboardImage(document.W, document.H, pixels);

            var bounds = document.SelBounds();
            if (bounds.Width <= 0 || bounds.Height <= 0) return new ClipboardImage(document.W, document.H, pixels);

            var cropped = new int[bounds.Width * bounds.Height];
            for (int y = 0; y < bounds.Height; y++)
            {
                for (int x = 0; x < bounds.Width; x++)
                {
                    int source = (bounds.Y + y) * document.W + bounds.X + x;
                    int mask = document.Mask[source];
                    int color = pixels[source];
                    cropped[y * bounds.Width + x] = mask == 255
                        ? color
                        : (color & 0xFFFFFF) | (((((color >> 24) & 255) * mask) / 255) << 24);
                }
            }
            return new ClipboardImage(bounds.Width, bounds.Height, cropped);
        }

        private static byte[] EncodePng(ClipboardImage image)
        {
            using var bitmap = Px.Make(image.Width, image.Height);
            Px.Set(bitmap, image.Pixels);
            using var stream = new MemoryStream();
            bitmap.Save(stream, SDI.ImageFormat.Png);
            return stream.ToArray();
        }
    }

    /// <summary>
    /// Platform clipboard adapter. Images are published as lossless PNG bytes plus a native
    /// bitmap when the platform accepts one; pasting understands image bytes, native bitmap
    /// objects, and local files supplied by a file manager. Network URLs are never opened.
    /// </summary>
    internal sealed class AvaloniaImageClipboard : IImageClipboard
    {
        private const long MaxPixels = 100_000_000;
        private const int MaxEncodedBytes = 128 * 1024 * 1024;
        private static readonly DataFormat<byte[]>[] ImageFormats = Array.ConvertAll(
            new[] { "image/png", "image/jpeg", "image/webp", "image/gif", "image/bmp", "image/tiff" },
            DataFormat.CreateBytesPlatformFormat);
        private static readonly DataFormat<byte[]>[] FileListFormats = Array.ConvertAll(
            new[] { "text/uri-list", "x-special/gnome-copied-files" }, DataFormat.CreateBytesPlatformFormat);
        private readonly Func<IClipboard> getClipboard;
        private Avalonia.Media.Imaging.Bitmap retainedBitmap;

        public AvaloniaImageClipboard(Func<IClipboard> getClipboard) =>
            this.getClipboard = getClipboard ?? throw new ArgumentNullException(nameof(getClipboard));

        public async Task<ClipboardImage> ReadImageAsync()
        {
            var platform = getClipboard();
            if (platform == null) return null;
            using var data = await platform.TryGetDataAsync();
            return await ReadTransferAsync(data);
        }

        internal static async Task<ClipboardImage> ReadTransferAsync(IAsyncDataTransfer data)
        {
            if (data == null) return null;

            if (data.Contains(DataFormat.Bitmap))
            {
                var bitmap = await data.TryGetBitmapAsync();
                if (bitmap != null && (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height <= MaxPixels)
                {
                    using var stream = new MemoryStream();
                    bitmap.Save(stream, PngBitmapEncoderOptions.Default);
                    if (await Task.Run(() => DecodeBytes(stream.ToArray())) is { } decoded)
                        return decoded;
                }
            }

            foreach (var format in ImageFormats)
            {
                if (!data.Contains(format)) continue;
                byte[] bytes = await data.TryGetValueAsync(format);
                if (await Task.Run(() => DecodeBytes(bytes)) is { } decoded) return decoded;
            }

            var paths = new List<string>();
            if (data.Contains(DataFormat.File) && await data.TryGetFilesAsync() is { } files)
                foreach (var file in files)
                    if (file != null && file.Path.IsFile && (file.Path.Host.Length == 0 || file.Path.IsLoopback))
                        paths.Add(file.TryGetLocalPath());

            foreach (var format in FileListFormats)
            {
                if (!data.Contains(format)) continue;
                var bytes = await data.TryGetValueAsync(format);
                if (bytes == null || bytes.Length > 1024 * 1024) continue;
                foreach (string line in Encoding.UTF8.GetString(bytes).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    if (Uri.TryCreate(line.Trim(), UriKind.Absolute, out var uri) && uri.IsFile &&
                        (uri.Host.Length == 0 || uri.IsLoopback))
                        paths.Add(uri.LocalPath);
            }
            return await Task.Run(() =>
            {
                foreach (string path in MainWindow.FilterDroppedLocalFiles(paths))
                {
                    try
                    {
                        using var bitmap = ImageCodecs.Load(path);
                        if (FromBitmap(bitmap) is { } decoded) return decoded;
                    }
                    catch (Exception) { }
                }
                return null;
            });
        }

        public async Task WritePngAsync(byte[] png)
        {
            var platform = getClipboard() ?? throw new InvalidOperationException("No system clipboard is available.");
            using var encoded = new MemoryStream(png, writable: false);
            var bitmap = new Avalonia.Media.Imaging.Bitmap(encoded);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.SetBitmap(bitmap);
            transfer.Add(item);
            try { await platform.SetDataAsync(transfer); }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            var previous = retainedBitmap;
            retainedBitmap = bitmap;
            previous?.Dispose();
        }

        private static ClipboardImage DecodeBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxEncodedBytes) return null;
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                using var codec = SkiaSharp.SKCodec.Create(stream);
                if (codec == null || (long)codec.Info.Width * codec.Info.Height > MaxPixels) return null;
                using var pixels = new MemoryStream(bytes, writable: false);
                using var bitmap = new SD.Bitmap(pixels);
                return FromBitmap(bitmap);
            }
            catch (Exception) { return null; }
        }

        private static ClipboardImage FromBitmap(SD.Bitmap bitmap)
        {
            if (bitmap == null) return null;
            int width = bitmap.Width, height = bitmap.Height;
            if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) return null;
            return new ClipboardImage(width, height, Px.Get(bitmap));
        }
    }
}
