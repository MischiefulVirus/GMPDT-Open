// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool softProofOpen;

    internal async void OnShowSoftProof(object sender, RoutedEventArgs e)
    {
        if (softProofOpen || doc == null || windowClosed) return;
        softProofOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a CMYK printer ICC profile",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("ICC color profile")
                    { Patterns = new[] { "*.icc", "*.icm", "*.ICC", "*.ICM" } } },
            });
            if (windowClosed || files.Count == 0 || doc == null) return;
            string path = files[0].TryGetLocalPath();
            if (path == null) { await Dialogs.Info(this, "CMYK soft proof", "Choose a local ICC or ICM file."); return; }

            using var canvas = doc.CopyExportComposite();
            double scale = Math.Min(1, 800d / Math.Max(canvas.Width, canvas.Height));
            int width = Math.Max(1, (int)Math.Round(canvas.Width * scale));
            int height = Math.Max(1, (int)Math.Round(canvas.Height * scale));
            byte[] source = SnapshotProofRgb(canvas, width, height);
            var simulated = await Task.Run(() =>
            {
                byte[] profile = CmykSoftProof.ReadProfile(path);
                return (Ink: CmykSoftProof.Convert(source, profile, false),
                    Paper: CmykSoftProof.Convert(source, profile, true));
            });
            if (windowClosed) return;

            using var original = ProofBitmap(source, width, height);
            using var ink = ProofBitmap(simulated.Ink, width, height);
            using var paper = ProofBitmap(simulated.Paper, width, height);
            var proofImage = new Image { Source = ink, Stretch = Stretch.Uniform, MaxHeight = 610 };
            var paperToggle = new CheckBox { Content = "Simulate paper white" };
            paperToggle.IsCheckedChanged += (_, _) => proofImage.Source = paperToggle.IsChecked == true ? paper : ink;
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12 };
            var before = Comparison("Original (sRGB)", new Image { Source = original, Stretch = Stretch.Uniform, MaxHeight = 610 });
            var after = Comparison("CMYK proof", proofImage);
            Grid.SetColumn(after, 1);
            columns.Children.Add(before);
            columns.Children.Add(after);

            var dialog = new Window
            {
                Title = "CMYK Soft Proof", Width = 910, Height = 680, MinWidth = 540, MinHeight = 390,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true };
            close.Click += (_, _) => dialog.Close();
            var panel = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
            var options = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
            options.Children.Add(new TextBlock { Text = Path.GetFileName(path), TextWrapping = TextWrapping.Wrap });
            options.Children.Add(new TextBlock { Text =
                "Snapshot on white. Uses sRGB display values; does not apply a monitor profile or change the canvas or export.",
                TextWrapping = TextWrapping.Wrap });
            options.Children.Add(paperToggle);
            DockPanel.SetDock(options, Dock.Top);
            DockPanel.SetDock(close, Dock.Bottom);
            panel.Children.Add(options);
            panel.Children.Add(close);
            panel.Children.Add(columns);
            dialog.Content = panel;
            await dialog.ShowDialog(this);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or InvalidDataException)
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not soft proof", error.Message);
        }
        finally { softProofOpen = false; }
    }

    private static StackPanel Comparison(string label, Image image) => new()
    {
        Spacing = 8,
        Children = { new TextBlock { Text = label }, image },
    };

    internal static unsafe byte[] SnapshotProofRgb(SD.Bitmap source, int width, int height)
    {
        using var scaled = width == source.Width && height == source.Height ? null : new SD.Bitmap(width, height);
        if (scaled != null)
        {
            using var graphics = SD.Graphics.FromImage(scaled);
            graphics.CompositingMode = SD.Drawing2D.CompositingMode.SourceCopy;
            graphics.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBilinear;
            graphics.DrawImage(source, new SD.Rectangle(0, 0, width, height));
        }

        var raster = scaled ?? source;
        var rgb = new byte[checked(width * height * 3)];
        var pixels = raster.LockBits(new SD.Rectangle(0, 0, width, height), SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                var row = (byte*)pixels.Scan0 + y * pixels.Stride;
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width + x) * 3;
                    int a = row[x * 4 + 3];
                    rgb[i] = OnWhite(row[x * 4 + 2], a);
                    rgb[i + 1] = OnWhite(row[x * 4 + 1], a);
                    rgb[i + 2] = OnWhite(row[x * 4], a);
                }
            }
        }
        finally { raster.UnlockBits(pixels); }
        static byte OnWhite(int channel, int alpha) => (byte)((channel * alpha + 127) / 255 + 255 - alpha);
        return rgb;
    }

    private static WriteableBitmap ProofBitmap(byte[] rgb, int width, int height)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var frame = bitmap.Lock();
        var row = new byte[width * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 3;
                row[x * 4] = rgb[i + 2];
                row[x * 4 + 1] = rgb[i + 1];
                row[x * 4 + 2] = rgb[i];
                row[x * 4 + 3] = 255;
            }
            Marshal.Copy(row, 0, IntPtr.Add(frame.Address, y * frame.RowBytes), row.Length);
        }
        return bitmap;
    }
}
