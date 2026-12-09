// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using QRCoder;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone
{
    /// <summary>
    /// Studio paper preview, QR placement and CMYK TIFF export. These are the Avalonia
    /// equivalents of the WinForms <c>MainForm</c> members split across
    /// <c>StudioProjects.cs</c> (paper + QR) and <c>CmykTiff.cs</c> (export).
    ///
    /// Root hooks (menu wiring / DocumentView rendering):
    /// <list type="bullet">
    /// <item><see cref="OnTogglePaperPreview"/> — checkable-free menu toggle.</item>
    /// <item><see cref="DrawPaperPreview"/> — screen-only grain drawn over the image rect.</item>
    /// <item><see cref="OnPlaceQrCode"/> — modal text/scale dialog, then placement.</item>
    /// <item><see cref="OnExportCmyk"/> — OS save picker writing the flattened composite.</item>
    /// </list>
    /// </summary>
    public sealed partial class MainWindow
    {
        // ---------------------------------------------------------------- paper preview
        internal const int PaperTextureSize = 88;
        // The original texture seed. Changing it changes the visible paper grain.
        private const int PaperTextureSeed = 375;

        private WriteableBitmap paperTexture;
        private bool paperPreviewEnabled;

        /// <summary>Whether the screen-only paper grain is drawn over the canvas.</summary>
        internal bool PaperPreviewEnabled => paperPreviewEnabled;

        internal void OnTogglePaperPreview(object sender, RoutedEventArgs e) => TogglePaperPreview();

        /// <summary>
        /// Flips the paper preview independently of the manuscript guides, exactly like the
        /// WinForms menu item: the flag toggles and the canvas repaints, nothing is committed.
        /// </summary>
        internal void TogglePaperPreview()
        {
            paperPreviewEnabled = !paperPreviewEnabled;
            view?.InvalidateVisual();
        }

        /// <summary>
        /// Draws the tiled paper grain over the document image rectangle only. The grain is a
        /// screen effect: it is never part of a layer or an export, matching <c>DrawPaper</c>.
        /// </summary>
        internal void DrawPaperPreview(DrawingContext context, Rect image)
        {
            if (!paperPreviewEnabled || context == null || image.Width <= 0 || image.Height <= 0) return;
            var brush = CreatePaperBrush(image);
            if (brush == null) return;
            context.FillRectangle(brush, image);
        }

        private IBrush CreatePaperBrush(Rect image)
        {
            var texture = paperTexture ??= CreatePaperTexture();
            if (texture == null) return null;
            // Tile at 1:1 in screen pixels, anchored to the image top-left, like TextureBrush.
            return new ImageBrush
            {
                Source = texture,
                TileMode = TileMode.Tile,
                Stretch = Stretch.Fill,
                SourceRect = new RelativeRect(0, 0, PaperTextureSize, PaperTextureSize, RelativeUnit.Absolute),
                DestinationRect = new RelativeRect(image.X, image.Y, PaperTextureSize, PaperTextureSize, RelativeUnit.Absolute),
            };
        }

        /// <summary>
        /// The 88 × 88 grain used by the WinForms editor. Kept as raw ARGB pixels so the parity
        /// test can compare it to the original deterministic sequence.
        /// </summary>
        internal static int[] BuildPaperPixels()
        {
            var random = new Random(PaperTextureSeed);
            var pixels = new int[PaperTextureSize * PaperTextureSize];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = random.Next(2) == 0
                    ? (random.Next(0, 26) << 24)
                    : (random.Next(0, 23) << 24) | 0xfff7df;
            return pixels;
        }

        internal static WriteableBitmap CreatePaperTexture()
        {
            var bitmap = new WriteableBitmap(
                new PixelSize(PaperTextureSize, PaperTextureSize),
                new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            var pixels = BuildPaperPixels();
            using (var frame = bitmap.Lock())
            {
                int rowBytes = PaperTextureSize * 4;
                if (frame.RowBytes == rowBytes)
                {
                    Marshal.Copy(pixels, 0, frame.Address, pixels.Length);
                }
                else
                {
                    for (int y = 0; y < PaperTextureSize; y++)
                        Marshal.Copy(pixels, y * PaperTextureSize,
                            IntPtr.Add(frame.Address, y * frame.RowBytes), PaperTextureSize);
                }
            }
            return bitmap;
        }

        // ---------------------------------------------------------------- QR placement
        internal const int QrMaximumTextLength = 1000;
        internal const int QrDefaultModuleSize = 6;
        internal const int QrMinimumModuleSize = 1;
        internal const int QrMaximumModuleSize = 20;

        private bool qrDialogOpen;

        internal async void OnPlaceQrCode(object sender, RoutedEventArgs e) => await ShowPlaceQrCodeDialogAsync();

        /// <summary>
        /// Shows the original "QR code" dialog: a 1000-character text/URL box and a 1-20
        /// module-size control defaulting to 6. An empty text simply returns, like WinForms.
        /// </summary>
        internal async Task ShowPlaceQrCodeDialogAsync()
        {
            if (windowClosed || qrDialogOpen) return;

            var text = new TextBox { MaxLength = QrMaximumTextLength, Width = 242 };
            AutomationProperties.SetName(text, "Text or URL");
            var scale = QrNumber(QrDefaultModuleSize, QrMinimumModuleSize, QrMaximumModuleSize);
            AutomationProperties.SetName(scale, "Module size");

            var fields = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 8,
            };
            AddQrField(fields, 0, "Text or URL", text);
            AddQrField(fields, 1, "Module size", scale);

            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { ok, cancel },
            };
            var dialog = new Window
            {
                Title = "QR code",
                Width = 400,
                CanResize = false,
                ShowInTaskbar = false,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Spacing = 12,
                    Children = { fields, buttons },
                },
            };

            (string Text, int Scale)? accepted = null;
            ok.Click += (_, _) =>
            {
                accepted = (text.Text ?? string.Empty, (int)(scale.Value ?? QrDefaultModuleSize));
                dialog.Close();
            };
            cancel.Click += (_, _) => dialog.Close();

            qrDialogOpen = true;
            try
            {
                await dialog.ShowDialog(this);
                if (accepted is not { } values || windowClosed) return;
                if (values.Text.Length == 0) return;
                await PlaceQrCodeAsync(values.Text, values.Scale);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not generate QR code", error.Message);
            }
            finally { qrDialogOpen = false; }
        }

        /// <summary>
        /// Generates the QR raster and stages it as a floating "QR Code" placement on a new layer.
        /// The pixels are not committed until the user finishes the placement, and finishing is a
        /// single undoable "Place QR Code" step (the Avalonia <c>StagePlacedBitmapAsync</c> path).
        /// </summary>
        internal async Task<bool> PlaceQrCodeAsync(string text, int moduleSize)
        {
            if (windowClosed) return false;
            if (text == null || text.Length == 0 || text.Length > QrMaximumTextLength) return false;
            if (moduleSize < QrMinimumModuleSize || moduleSize > QrMaximumModuleSize) return false;

            var document = doc;
            if (document == null) return false;

            // WinForms finishes any pending canvas edit before it builds the QR image.
            FinishPendingOperation();
            if (windowClosed || doc != document) return false;

            var bitmap = CreateQrBitmap(text, moduleSize);
            return await StagePlacedBitmapAsync(bitmap, "QR Code", newLayer: true, SD.PointF.Empty);
        }

        /// <summary>
        /// Reuses the same QRCoder call as WinForms: ECC level M, PNG byte output at the requested
        /// module size, decoded back to a 32bpp raster and cloned so placement owns the pixels.
        /// </summary>
        internal static SD.Bitmap CreateQrBitmap(string text, int moduleSize)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (moduleSize < QrMinimumModuleSize || moduleSize > QrMaximumModuleSize)
                throw new ArgumentOutOfRangeException(nameof(moduleSize));

            using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M);
            using var code = new PngByteQRCode(data);
            using var compressed = new MemoryStream(code.GetGraphic(moduleSize));
            using var picture = new SD.Bitmap(compressed);
            return Px.Clone(picture);
        }

        private static NumericUpDown QrNumber(decimal initial, decimal minimum, decimal maximum) => new()
        {
            Value = initial,
            Minimum = minimum,
            Maximum = maximum,
            Increment = 1,
            ClipValueToMinMax = true,
            ParsingNumberStyle = NumberStyles.Integer,
            FormatString = "0",
            Width = 110,
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        private static void AddQrField(Grid fields, int row, string label, Control input)
        {
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(input, label);
            Grid.SetRow(text, row);
            Grid.SetRow(input, row);
            Grid.SetColumn(input, 1);
            fields.Children.Add(text);
            fields.Children.Add(input);
        }

        // ---------------------------------------------------------------- CMYK TIFF export
        internal async void OnExportCmyk(object sender, RoutedEventArgs e) => await ShowExportCmykDialogAsync();

        /// <summary>
        /// Presents the OS save picker (Pictures by default, "CMYK TIFF|*.tif", a safe suggested
        /// name) and writes the flattened composite through <see cref="ExportCmykToFile"/>.
        /// </summary>
        internal async Task ShowExportCmykDialogAsync()
        {
            if (windowClosed) return;
            var document = doc;
            if (document == null) return;

            // WinForms finishes any pending edit before opening the picker.
            FinishPendingOperation();
            if (windowClosed || doc != document) return;

            IStorageFolder pictures = null;
            try { pictures = await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Pictures); }
            catch (Exception) { pictures = null; }

            using (pictures)
            {
                IStorageFile file = null;
                try
                {
                    file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = "Export CMYK TIFF",
                        SuggestedFileName = SafeCmykFileName(Path.GetFileNameWithoutExtension(document.Name)),
                        DefaultExtension = "tif",
                        SuggestedStartLocation = pictures,
                        FileTypeChoices = new[]
                        {
                            new FilePickerFileType("CMYK TIFF") { Patterns = new[] { "*.tif" } },
                        },
                    });
                }
                catch (Exception error)
                {
                    if (!windowClosed) await Dialogs.Info(this, "Could not export CMYK TIFF", error.Message);
                    return;
                }

                if (file == null || windowClosed || doc != document) return;
                string path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path))
                {
                    await Dialogs.Info(this, "Could not export CMYK TIFF",
                        "Choose a local file to export the CMYK TIFF.");
                    return;
                }
                if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".tif";

                try
                {
                    ExportCmykToFile(document, path);
                    if (doc == document && !windowClosed)
                        this.FindControl<TextBlock>("StatusLeft").Text = "Exported " + Path.GetFileName(path);
                }
                catch (Exception error)
                {
                    if (!windowClosed) await Dialogs.Info(this, "Could not export CMYK TIFF", error.Message);
                }
            }
        }

        /// <summary>
        /// Writes the document composite to <paramref name="path"/> through a same-directory
        /// staging file, then renames it into place so a partial TIFF never lands on the target.
        /// </summary>
        internal static void ExportCmykToFile(Document document, string path)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Choose a destination for the CMYK TIFF.", nameof(path));

            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory)) directory = ".";
            string staging = Path.Combine(directory, ".gmpdt-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool pending = true;
            try
            {
                using (var flat = Px.Clone(document.Composite()))
                    CmykTiffWriter.Save(staging, flat);
                File.Move(staging, path, overwrite: true);
                pending = false;
            }
            finally
            {
                if (pending)
                {
                    try { File.Delete(staging); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        /// <summary>
        /// Faithful port of the shared <c>CmykTiff.Save</c> writer: little-endian TIFF with
        /// photometric 5 (CMYK), four 8-bit samples, one strip, resolution unit 2 and ink set 1.
        /// </summary>
        internal static class CmykTiffWriter
        {
            internal static unsafe void Save(string path, SD.Bitmap source)
            {
                using var output = new BinaryWriter(File.Create(path));
                const ushort tags = 15;
                const int bits = 8 + 2 + tags * 12 + 4, xres = bits + 8, yres = xres + 8, firstPixel = yres + 8;
                int length = checked(source.Width * source.Height * 4);
                output.Write(new byte[] { 0x49, 0x49, 42, 0 });
                output.Write(8u);
                output.Write(tags);
                Tag(256, 4, 1, source.Width);
                Tag(257, 4, 1, source.Height);
                Tag(258, 3, 4, bits);
                Tag(259, 3, 1, 1);
                Tag(262, 3, 1, 5);
                Tag(273, 4, 1, firstPixel);
                Tag(277, 3, 1, 4);
                Tag(278, 4, 1, source.Height);
                Tag(279, 4, 1, length);
                Tag(282, 5, 1, xres);
                Tag(283, 5, 1, yres);
                Tag(284, 3, 1, 1);
                Tag(296, 3, 1, 2);
                Tag(332, 3, 1, 1);
                Tag(334, 3, 1, 4);
                output.Write(0u);
                for (int i = 0; i < 4; i++) output.Write((ushort)8);
                output.Write((int)Math.Round(source.HorizontalResolution));
                output.Write(1);
                output.Write((int)Math.Round(source.VerticalResolution));
                output.Write(1);

                var pixels = source.LockBits(new SD.Rectangle(0, 0, source.Width, source.Height),
                    SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
                try
                {
                    var row = new byte[source.Width * 4];
                    for (int y = 0; y < source.Height; y++)
                    {
                        var data = (int*)(pixels.Scan0 + y * pixels.Stride);
                        for (int x = 0; x < source.Width; x++)
                        {
                            int p = data[x], a = p >>> 24, i = 4 * x;
                            int r = ((p >> 16) & 255) * a / 255 + 255 - a;
                            int g = ((p >> 8) & 255) * a / 255 + 255 - a;
                            int b = (p & 255) * a / 255 + 255 - a;
                            int high = Math.Max(r, Math.Max(g, b));
                            row[i] = (byte)(high == 0 ? 0 : ((high - r) * 255 + high / 2) / high);
                            row[i + 1] = (byte)(high == 0 ? 0 : ((high - g) * 255 + high / 2) / high);
                            row[i + 2] = (byte)(high == 0 ? 0 : ((high - b) * 255 + high / 2) / high);
                            row[i + 3] = (byte)(255 - high);
                        }
                        output.Write(row);
                    }
                }
                finally { source.UnlockBits(pixels); }

                void Tag(ushort tag, ushort type, int count, int value)
                {
                    output.Write(tag);
                    output.Write(type);
                    output.Write(count);
                    output.Write(value);
                }
            }
        }

        /// <summary>WinForms <c>SafeFileName</c> semantics for the suggested CMYK file name.</summary>
        internal static string SafeCmykFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder();
            foreach (char character in name ?? string.Empty)
                builder.Append(Array.IndexOf(invalid, character) >= 0 ? '_' : character);
            string safe = builder.ToString().Trim().TrimEnd('.');
            if (safe.Length == 0) return "Layer";
            return safe.Length <= 96 ? safe : safe.Substring(0, 96);
        }

        // ---------------------------------------------------------------- shared finish hook
        /// <summary>
        /// Avalonia equivalent of the WinForms <c>FinishPendingOperation</c>: ends live pointer
        /// interactions and commits any open canvas draft (gradient, shape, placement, …) so a
        /// generated raster or an export sees a settled document.
        /// </summary>
        internal void FinishPendingOperation()
        {
            EndInteractions();
            FinishCanvasDraft();
        }
    }
}