// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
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
        private async void CopySelection(bool cut, bool merged = false)
        {
            var document = doc;
            if (document == null) return;

            // Ctrl+C grabs the active layer, Ctrl+Shift+C the flattened composite. The selection
            // bounds and partial selection alpha are applied by BuildPublishImage.
            var source = Px.Get(merged ? document.Composite() : document.Active.Bmp);
            var image = BuildPublishImage(document, source);
            if (image == null || image.Width <= 0 || image.Height <= 0)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Select an area before copying.";
                return;
            }

            var layer = document.Active;
            var history = document.Hist[document.HI];
            int[] cutSource = cut ? source : null;

            var publish = PublishClipboardAsync(image, clipboardPublication);
            clipboardPublication = publish;
            bool published = await publish;

            // Cut only erases once the copy has been published, so a clipboard failure leaves
            // the layer untouched.
            if (!published || windowClosed || doc != document) return;
            if (!cut)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = document.HasSel ? "Copied selection." : "Copied layer.";
                return;
            }
            if (document.Active != layer || document.Hist[document.HI] != history || painting)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Copied, but the layer changed before Cut could finish.";
                return;
            }
            var erased = document.Mask == null
                ? new int[cutSource.Length]
                : document.ApplyMask(cutSource, new int[cutSource.Length]);
            Px.Set(document.Active.Bmp, erased);
            document.Touch();
            document.Commit("Cut");
            if (doc == document)
            {
                view.Refresh();
                UpdateStatus();
            }
        }

        /// <summary>Pastes the clipboard image. Mode 0 = active layer, 1 = new layer, 2 = new image tab.</summary>
        private async void PasteClipboard(int mode)
        {
            var document = doc;
            var tab = document == null ? null : documents.Find(item => item.Document == document);
            var targetLayer = document?.Active;
            var history = document?.Hist[document.HI];

            // The current system clipboard wins, even if GMPDT copied something earlier.
            await clipboardPublication;
            ClipboardImage image;
            try { image = await ActiveClipboard.ReadImageAsync(); }
            catch (Exception) { image = null; }

            if (windowClosed) return;
            if (image == null || image.Width <= 0 || image.Height <= 0)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Clipboard does not contain an image.";
                return;
            }

            // A new image tab is independent of the active document and is created immediately.
            if (mode == 2 || document == null)
            {
                AddDocument(new Document(ToBitmap(image), "Pasted Image", initialEdit: "Paste Image"));
                return;
            }

            // The document may have changed (or the window closed) while the platform
            // clipboard was being read; never paste into a stale editor surface.
            if (doc != document || tab == null || !documents.Contains(tab) ||
                document.Hist[document.HI] != history || painting) return;
            // Selecting a different layer does not create a history entry. Paste as
            // New Layer also uses this anchor to choose the new layer's folder and position.
            if (document.Active != targetLayer)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Paste canceled: the active layer changed. Paste again on the intended layer.";
                return;
            }


            var topLeft = view.ToImageUnclamped(new Point(0, 0));
            var position = new SD.PointF(
                Math.Clamp(topLeft.X, 0f, document.W - 1f),
                Math.Clamp(topLeft.Y, 0f, document.H - 1f));
            FinishCanvasDraft();
            try { await StagePlacedBitmapAsync(ToBitmap(image), "Pasted image", mode == 1, position); }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not place image", error.Message);
            }
        }

        private static SD.Bitmap ToBitmap(ClipboardImage image)
        {
            var bitmap = Px.Make(image.Width, image.Height);
            Px.Set(bitmap, image.Pixels);
            return bitmap;
        }

        private async Task<bool> PublishClipboardAsync(ClipboardImage image, Task previous)
        {
            try
            {
                await previous;
                var png = await Task.Run(() => EncodePng(image));
                if (windowClosed) return false;
                await ActiveClipboard.WritePngAsync(png);
                return !windowClosed;
            }
            catch (Exception error)
            {
                if (!windowClosed)
                    this.FindControl<TextBlock>("StatusLeft").Text = "Clipboard unavailable: " + error.Message;
                return false;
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
                        paths.Add(MainWindow.LocalFileUriPath(uri));
            }
            return await Task.Run(() =>
            {
                foreach (string path in MainWindow.FilterDroppedLocalFiles(paths))
                {
                    try
                    {
                        using var bitmap = DocumentIo.OpenLocalRaster(path);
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
