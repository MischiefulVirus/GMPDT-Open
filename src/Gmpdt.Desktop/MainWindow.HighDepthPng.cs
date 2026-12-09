// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    private HighDepthPngWindow? highDepthPngWindow;

    private void InitializeHighDepthPngTool()
    {
        var fileMenu = this.GetLogicalDescendants().OfType<MenuItem>().FirstOrDefault(i => Equals(i.Header, "_File"));
        if (fileMenu == null) return;
        var item = new MenuItem { Header = "16-bit _PNG Tool…" };
        AutomationProperties.SetName(item, "16-bit PNG Tool");
        item.Click += (_, _) =>
        {
            if (highDepthPngWindow is { } current) { current.Activate(); return; }
            var window = new HighDepthPngWindow();
            highDepthPngWindow = window;
            window.Closed += (_, _) => { if (highDepthPngWindow == window) highDepthPngWindow = null; };
            window.Show(this);
        };
        // Keep the normal editor input paths unchanged; this separate tool never opens a Document.
        fileMenu.Items.Insert(Math.Min(2, fileMenu.Items.Count), item);
    }
}

internal sealed class HighDepthPngWindow : Window
{
    private static readonly FilePickerFileType PngType = new("PNG image")
        { Patterns = new[] { "*.png", "*.PNG" }, MimeTypes = new[] { "image/png" } };

    private readonly TextBlock details, values, status;
    private readonly Image preview;
    private readonly Button open, save, horizontal, vertical, rotate;
    private HighDepthPng? png;
    private WriteableBitmap? bitmap;
    private string inputName = "Image";
    private bool busy, closed;

    internal HighDepthPngWindow()
    {
        Title = "16-bit PNG Tool";
        Width = 820;
        Height = 685;
        MinWidth = 420;
        MinHeight = 285;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        open = new Button { Content = "Open 16-bit PNG…" };
        save = new Button { Content = "Save PNG Copy…" };
        horizontal = new Button { Content = "Mirror Horizontally" };
        vertical = new Button { Content = "Mirror Vertically" };
        rotate = new Button { Content = "Rotate 90° Clockwise" };
        details = new TextBlock { Text = "Open a 16-bit PNG to begin." };
        values = new TextBlock { Text = "Click the preview to inspect a source pixel." };
        AutomationProperties.SetName(values, "Exact 16-bit pixel values");
        status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        preview = new Image
        {
            Stretch = Stretch.Fill, Cursor = new Cursor(StandardCursorType.Cross),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetName(preview, "PNG inspection preview");
        preview.PointerPressed += InspectAtPoint;
        preview.PointerMoved += (_, e) =>
        {
            if (e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) InspectAtPoint(preview, e);
        };

        var commands = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
        foreach (Button button in new[] { open, save, horizontal, vertical, rotate }) commands.Children.Add(button);
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10), Spacing = 6 };
        top.Children.Add(new TextBlock
        {
            Text = "Geometry and PNG export keep all 16 bits per channel. This 8-bit screen preview is not color-managed; the main painting canvas is unchanged.",
            TextWrapping = TextWrapping.Wrap,
        });
        top.Children.Add(commands);
        top.Children.Add(details);
        top.Children.Add(values);
        var scroller = new ScrollViewer { Content = preview, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var layout = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        layout.Children.Add(top);
        layout.Children.Add(status);
        layout.Children.Add(scroller);
        Content = layout;

        open.Click += async (_, _) => await OpenFile();
        save.Click += async (_, _) => await SaveFile();
        horizontal.Click += async (_, _) => await Transform(image => image.Mirror(horizontal: true));
        vertical.Click += async (_, _) => await Transform(image => image.Mirror(horizontal: false));
        rotate.Click += async (_, _) => await Transform(image => image.RotateClockwise());
        Closed += (_, _) => { closed = true; preview.Source = null; bitmap?.Dispose(); bitmap = null; png = null; };
        SetBusy(false);
    }

    internal string InspectedValues => values.Text ?? "";

    internal void SetImage(HighDepthPng source, string name)
    {
        png = source;
        inputName = name;
        RebuildPreview();
        SetBusy(false);
    }

    internal void InspectPixel(int x, int y)
    {
        if (png is not { } image) return;
        var p = image.Pixel(x, y);
        values.Text = $"({x}, {y})    R {p.R}    G {p.G}    B {p.B}    A {p.A}";
    }

    private void InspectAtPoint(object? sender, PointerEventArgs e)
    {
        if (png is not { } image || busy) return;
        Point p = e.GetPosition(preview);
        if (preview.Bounds.Width <= 0 || preview.Bounds.Height <= 0) return;
        int x = Math.Clamp((int)(p.X * image.Width / preview.Bounds.Width), 0, image.Width - 1);
        int y = Math.Clamp((int)(p.Y * image.Height / preview.Bounds.Height), 0, image.Height - 1);
        InspectPixel(x, y);
    }

    private async Task OpenFile()
    {
        if (busy) return;
        SetBusy(true);
        try
        {
            var options = new FilePickerOpenOptions { Title = "Open 16-bit PNG", AllowMultiple = false,
                FileTypeFilter = new[] { PngType } };
            var files = await StorageProvider.OpenFilePickerAsync(options);
            if (files.Count == 0 || closed) return;
            using var file = files[0];
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a PNG saved on this computer.");
            var image = await Task.Run(() => HighDepthPng.Load(path));
            if (closed) return;
            SetImage(image, Path.GetFileName(path));
            status.Text = "Opened without converting the stored samples.";
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private async Task SaveFile()
    {
        if (busy || png is not { } image) return;
        SetBusy(true);
        try
        {
            var options = new FilePickerSaveOptions
            {
                Title = "Save 16-bit PNG copy", SuggestedFileName = Path.GetFileNameWithoutExtension(inputName) + "-16bit",
                DefaultExtension = "png", FileTypeChoices = new[] { PngType }, ShowOverwritePrompt = false,
            };
            using var file = await StorageProvider.SaveFilePickerAsync(options);
            if (file == null || closed) return;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".png";
            if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a file ending in .png.");
            if (File.Exists(path)) throw new IOException("That file already exists. Choose a new name; this tool never overwrites files.");
            await Task.Run(() => image.SaveNewFile(path));
            if (!closed) status.Text = "Saved 16-bit PNG copy: " + Path.GetFileName(path);
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private async Task Transform(Action<HighDepthPng> operation)
    {
        if (busy || png is not { } image) return;
        SetBusy(true);
        try
        {
            await Task.Run(() => operation(image));
            if (closed) return;
            RebuildPreview();
            status.Text = "Transformed without resampling. Save a copy to keep the result.";
        }
        finally { if (!closed) SetBusy(false); }
    }

    private void RebuildPreview()
    {
        if (png is not { } image) return;
        double scale = Math.Min(1, Math.Min(760.0 / image.Width, 510.0 / image.Height));
        int width = Math.Max(1, (int)Math.Round(image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(image.Height * scale));
        var next = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var buffer = next.Lock())
        {
            var scanline = new int[width];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var p = image.Pixel(x * image.Width / width, y * image.Height / height);
                    // Only the preview is converted. Its pixels cannot feed back into the image.
                    scanline[x] = ((p.A >> 8) << 24) | ((p.R >> 8) << 16) | ((p.G >> 8) << 8) | (p.B >> 8);
                }
                Marshal.Copy(scanline, 0, IntPtr.Add(buffer.Address, y * buffer.RowBytes), width);
            }
        }
        preview.Width = width;
        preview.Height = height;
        preview.Source = next;
        bitmap?.Dispose();
        bitmap = next;
        details.Text = $"{inputName}   ·   {image.Width} × {image.Height}   ·   {image.Channels}, 16 bits/channel"
            + (image.HasProfile ? "   ·   Embedded ICC profile retained" : "");
        InspectPixel(0, 0);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        open.IsEnabled = !busy;
        save.IsEnabled = horizontal.IsEnabled = vertical.IsEnabled = rotate.IsEnabled = !busy && png != null;
    }

    private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or ArgumentException or NotSupportedException;
}
