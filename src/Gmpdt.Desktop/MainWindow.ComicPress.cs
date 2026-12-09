// SPDX-License-Identifier: GPL-3.0-or-later
using System;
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

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly Pen ComicSpinePen = new(new SolidColorBrush(Color.FromArgb(190, 182, 153, 247)), 1, DashStyle.Dot);

    private async void OnCreateComicCover(object sender, RoutedEventArgs e) => await CreateComicCoverAsync();
    private async void OnExportComicPrint(object sender, RoutedEventArgs e) => await ExportComicPrintAsync();

    internal async Task CreateComicCoverAsync()
    {
        if (windowClosed || comicDialogOpen) return;
        comicDialogOpen = true;
        try
        {
            var width = ComicNumber(1748, 64, 8192);
            var height = ComicNumber(2480, 64, 12000);
            var spine = ComicNumber(118, 1, 4096);
            var bleed = ComicNumber(36, 0, 4096);
            var safe = ComicNumber(60, 0, 4096);
            var dpi = ComicNumber(300, 36, 2400);
            var grid = PressGrid(6);
            AddComicField(grid, 0, "Cover face width (px)", width);
            AddComicField(grid, 1, "Cover height (px)", height);
            AddComicField(grid, 2, "Spine width (px)", spine);
            AddComicField(grid, 3, "Outer bleed (px)", bleed);
            AddComicField(grid, 4, "Safe inset (px)", safe);
            AddComicField(grid, 5, "Print DPI", dpi);
            var warning = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var dialog = PressDialog("Create Cover Spread", "Creates one canvas in back → spine → front order. Guides stay on screen and out of exports.",
                grid, warning, "Create", out var create);
            create.Click += (_, _) =>
            {
                try { dialog.Close(ComicPressLayout.Cover(Read(width), Read(height), Read(spine), Read(bleed), Read(safe), Read(dpi))); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException)
                { warning.Text = error.Message; }
            };
            var result = await dialog.ShowDialog<ComicPressLayout>(this);
            if (result == null || windowClosed) return;
            EndInteractions();
            FinishCanvasDraft();
            var document = new Document(result.Width, result.Height, white: true) { Name = "Comic cover spread" };
            ComicPressLayout.Set(document, result);
            ManuscriptGuidesEnabled = true;
            AddDocument(document);
            view.InvalidateVisual();
        }
        catch (Exception error)
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not create cover spread", error.Message);
        }
        finally { comicDialogOpen = false; }
    }

    internal async Task ExportComicPrintAsync()
    {
        if (windowClosed || comicDialogOpen || doc == null) return;
        comicDialogOpen = true;
        try
        {
            var document = doc;
            var layout = ComicPressLayout.FromCanvas(document);
            var area = new ComboBox { Items = { "Full canvas / bleed", "Trimmed page", "Safe area" }, SelectedIndex = 1, MinWidth = 160 };
            var dpi = ComicNumber(layout.Dpi, 36, 2400);
            var grid = PressGrid(2);
            AddComicField(grid, 0, "Export region", area);
            AddComicField(grid, 1, "Print DPI", dpi);
            var warning = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var dialog = PressDialog("Export Comic Print PNG", "Exports the active page at its original pixel size. The DPI tag changes print scale, not the pixels.",
                grid, warning, "Choose File…", out var next);
            next.Click += (_, _) =>
            {
                if (area.SelectedIndex >= 0 && dpi.Value.HasValue && layout.IsValid())
                    dialog.Close(((ComicPressRegion)area.SelectedIndex, (int)dpi.Value.Value));
                else warning.Text = "The selected export area or DPI is invalid.";
            };
            var options = await dialog.ShowDialog<(ComicPressRegion Region, int Dpi)?>(this);
            if (options == null || windowClosed) return;
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Comic Print PNG", DefaultExtension = "png",
                SuggestedFileName = SafeFileName(Path.GetFileNameWithoutExtension(document.Name)) + "-print",
                FileTypeChoices = new[] { new FilePickerFileType("PNG image") { Patterns = new[] { "*.png" } } },
                ShowOverwritePrompt = true,
            });
            if (file == null || windowClosed) return;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a local PNG destination.");
            if (Path.GetExtension(path).Length == 0) path += ".png";
            if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a .png file for the print export.");
            if (!documents.Any(tab => ReferenceEquals(tab.Document, document))) return;
            FinishPendingOperation();
            using var flat = layout.Render(document, options.Value.Region);
            await Task.Run(() => ComicPressLayout.WritePrintPng(flat, options.Value.Dpi, path));
            if (!windowClosed) this.FindControl<TextBlock>("StatusLeft").Text = "Exported " + Path.GetFileName(path);
        }
        catch (Exception error)
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not export comic print PNG", error.Message);
        }
        finally { comicDialogOpen = false; }
    }

    private static int Read(NumericUpDown field) => (int)(field.Value ?? throw new ArgumentException("All dimensions are required."));

    private static Grid PressGrid(int rows) => new()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*"),
        RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", rows))),
        RowSpacing = 8, ColumnSpacing = 10,
    };

    private static Window PressDialog(string title, string description, Control fields, TextBlock warning,
        string action, out Button accept)
    {
        accept = new Button { Content = action, IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var dialog = new Window
        {
            Title = title, Width = 430, CanResize = false, ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 10,
                Children =
                {
                    new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap }, fields, warning,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                        HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, accept } },
                },
            },
        };
        cancel.Click += (_, _) => dialog.Close();
        return dialog;
    }

    private static void DrawCoverPressGuides(DrawingContext context, Rect image, ComicPressLayout layout)
    {
        double sx = image.Width / layout.Width, sy = image.Height / layout.Height;
        Rect Map(SD.Rectangle area) => new(image.X + area.X * sx, image.Y + area.Y * sy, area.Width * sx, area.Height * sy);
        context.DrawRectangle(null, ComicTrimPen, Map(layout.Bounds(ComicPressRegion.Trim)));
        int spineLeft = layout.Bleed + layout.FaceWidth;
        int faceRight = spineLeft + layout.Spine;
        var spineArea = Map(new SD.Rectangle(spineLeft, layout.Bleed, layout.Spine, layout.Height - 2 * layout.Bleed));
        context.DrawRectangle(null, ComicSpinePen, spineArea);
        int inset = layout.SafeInset;
        int safeHeight = layout.Height - 2 * (layout.Bleed + inset);
        int safeWidth = layout.FaceWidth - 2 * inset;
        foreach (int left in new[] { layout.Bleed, faceRight })
            context.DrawRectangle(null, ComicSafePen, Map(new SD.Rectangle(left + inset, layout.Bleed + inset, safeWidth, safeHeight)));
    }
}
