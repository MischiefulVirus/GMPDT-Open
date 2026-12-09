// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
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

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly string[] ComicPageTemplates =
            { "A5 at 300 ppi", "US Comic at 300 ppi", "Web page, 1080 × 1920" };
        private static readonly Pen ComicTrimPen = new(new SolidColorBrush(Color.FromArgb(160, 255, 116, 115)), 1, DashStyle.Dash);
        private static readonly Pen ComicSafePen = new(new SolidColorBrush(Color.FromArgb(170, 70, 202, 255)), 1, DashStyle.Dash);
        private bool comicDialogOpen;
        internal bool ManuscriptGuidesEnabled { get; private set; }

        private async void OnCreateComicPage(object sender, RoutedEventArgs e) => await CreateComicPageAsync();

        internal async Task CreateComicPageAsync()
        {
            if (windowClosed || comicDialogOpen) return;
            var templates = new ComboBox { ItemsSource = ComicPageTemplates, SelectedIndex = 0, MinWidth = 200 };
            var rows = ComicNumber(3, 1, 12);
            var columns = ComicNumber(2, 1, 12);
            var margin = ComicNumber(55, 10, 400);
            var fields = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
                ColumnSpacing = 10, RowSpacing = 8,
            };
            AddComicField(fields, 0, "Template", templates);
            AddComicField(fields, 1, "Panel rows", rows);
            AddComicField(fields, 2, "Panel columns", columns);
            AddComicField(fields, 3, "Border margin", margin);

            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel },
            };
            var dialog = new Window
            {
                Title = "Create comic page", Width = 415, CanResize = false, ShowInTaskbar = false,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
                Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { fields, buttons } },
            };
            (int Template, int Rows, int Columns, int Margin)? accepted = null;
            ok.Click += (_, _) =>
            {
                if (templates.SelectedIndex < 0 || rows.Value is not decimal r ||
                    columns.Value is not decimal c || margin.Value is not decimal m)
                    return;
                accepted = (templates.SelectedIndex, (int)r, (int)c, (int)m);
                dialog.Close();
            };
            cancel.Click += (_, _) => dialog.Close();

            comicDialogOpen = true;
            try
            {
                await dialog.ShowDialog(this);
                if (accepted is not { } options || windowClosed) return;

                EndInteractions();
                FinishCanvasDraft();
                var page = CreateComicDocument(options.Template, options.Rows, options.Columns, options.Margin);
                ManuscriptGuidesEnabled = true;
                AddDocument(page);
                view.InvalidateVisual();
            }
            catch (Exception ex)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not create comic page", ex.Message);
            }
            finally { comicDialogOpen = false; }
        }

        private static NumericUpDown ComicNumber(decimal initial, decimal min, decimal max) => new()
        {
            Value = initial, Minimum = min, Maximum = max, Increment = 1,
            ClipValueToMinMax = true, ParsingNumberStyle = NumberStyles.Integer, FormatString = "0",
            Width = 110, HorizontalAlignment = HorizontalAlignment.Left,
        };

        private static void AddComicField(Grid fields, int row, string label, Control input)
        {
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(input, label);
            Grid.SetRow(text, row);
            Grid.SetRow(input, row);
            Grid.SetColumn(input, 1);
            fields.Children.Add(text);
            fields.Children.Add(input);
        }

        internal static SD.Size ComicPageSize(int template) => template switch
        {
            0 => new SD.Size(1748, 2480),
            1 => new SD.Size(1988, 3075),
            2 => new SD.Size(1080, 1920),
            _ => throw new ArgumentOutOfRangeException(nameof(template)),
        };

        internal static Document CreateComicDocument(int template, int rows, int columns, int margin)
        {
            if (rows is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(rows));
            if (columns is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(columns));
            if (margin is < 10 or > 400) throw new ArgumentOutOfRangeException(nameof(margin));

            var size = ComicPageSize(template);
            var page = new Document(size.Width, size.Height, white: true) { Name = "Comic page" };
            SD.Bitmap borders = null;
            try
            {
                var panels = new System.Collections.Generic.List<ComicPanelBounds>(rows * columns);
                float width = (size.Width - 2 * margin) / (float)columns;
                float height = (size.Height - 2 * margin) / (float)rows;
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < columns; x++)
                    {
                        if (width <= 21 || height <= 21) continue;
                        panels.Add(new ComicPanelBounds(margin + x * width + 8, margin + y * height + 8, width - 16, height - 16));
                    }

                var model = new ComicPanelLayout(5, panels.ToArray());
                bool editable = model.IsValid(size.Width, size.Height);
                borders = editable ? RenderComicPanels(size.Width, size.Height, model) : Px.Make(size.Width, size.Height);
                page.Layers.Add(new Layer(borders, "Panel Borders")
                {
                    Settings = new LayerSettings { ComicPanels = editable ? model : null },
                });
                borders = null; // Ownership moved to the document.
                page.Cur = 1;
                page.Commit("Create Comic Page", preserveLayerAlpha: false, keepText: true);
                return page;
            }
            catch
            {
                borders?.Dispose();
                page.Dispose();
                throw;
            }
        }

        private async void OnExportComicPages(object sender, RoutedEventArgs e) => await ExportComicPagesAsync(projectOrder: false);

        private async void OnExportComicProjectPages(object sender, RoutedEventArgs e) => await ExportComicPagesAsync(projectOrder: true);

        private async Task ExportComicPagesAsync(bool projectOrder)
        {
            if (windowClosed || comicDialogOpen || documents.Count == 0) return;
            comicDialogOpen = true;
            try
            {
                var pages = projectOrder
                    ? comicProjectPages.Where(page => documents.Any(tab => ReferenceEquals(tab.Document, page))).ToArray()
                    : documents.Select(tab => tab.Document).ToArray();
                if (pages.Length == 0)
                {
                    await Dialogs.Info(this, "No comic project pages", "Open or save a comic project first.");
                    return;
                }
                var picker = StorageProvider;
                using var pictures = await picker.TryGetWellKnownFolderAsync(WellKnownFolder.Pictures);
                if (windowClosed) return;
                var choices = await picker.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = projectOrder ? "Export Comic Project Pages" : "Export Comic Pages in Tab Order",
                    SuggestedStartLocation = pictures, AllowMultiple = false,
                });
                if (choices.Count == 0) return;
                using var folder = choices[0];
                if (windowClosed) return;
                var directory = folder.TryGetLocalPath();
                if (directory == null)
                {
                    await Dialogs.Info(this, "Could not export pages", "Choose a local folder to export comic pages.");
                    return;
                }

                // Nothing, including unfinished canvas edits, changes if the picker is cancelled.
                EndInteractions();
                FinishCanvasDraft();
                if (pages.Any(page => !documents.Any(tab => ReferenceEquals(tab.Document, page))))
                    throw new InvalidOperationException("One or more selected pages were closed. Try exporting again.");
                ExportComicDocuments(pages, directory);
            }
            catch (Exception ex)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not export pages", ex.Message);
            }
            finally { comicDialogOpen = false; }
        }

        internal static void ExportComicDocuments(IEnumerable<Document> orderedDocuments, string directory)
        {
            int page = 0;
            foreach (var document in orderedDocuments)
            {
                string stem = "Page " + (++page).ToString("000", CultureInfo.InvariantCulture);
                string finalPath = Path.Combine(directory, stem + ".png");
                string staging = Path.Combine(directory, $".gmpdt-{Guid.NewGuid():N}.tmp");
                bool created = false;
                try
                {
                    using (var file = File.Open(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        using (var export = document.CopyExportComposite())
                            export.Save(file, SD.Imaging.ImageFormat.Png);
                    }

                    while (true)
                    {
                        try
                        {
                            File.Move(staging, finalPath, overwrite: false);
                            created = false;
                            break;
                        }
                        catch (IOException) when (File.Exists(finalPath) || Directory.Exists(finalPath))
                        {
                            finalPath = Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}.png");
                        }
                    }
                }
                finally
                {
                    if (created)
                    {
                        try { File.Delete(staging); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
        }

        private void OnToggleManuscriptGuides(object sender, RoutedEventArgs e)
        {
            ManuscriptGuidesEnabled = !ManuscriptGuidesEnabled;
            view.InvalidateVisual();
        }

        // Screen-only guides in image coordinates; the exported composite has no guide pixels.
        private void DrawComicGuides(DrawingContext context, Rect image)
        {
            DrawComicDivisionPreview(context, image);
            if (!ManuscriptGuidesEnabled || doc == null || image.Width <= 0 || image.Height <= 0) return;
            if (ComicPressLayout.Find(doc) is { IsCover: true } cover)
            {
                DrawCoverPressGuides(context, image, cover);
                return;
            }
            double cut = Math.Min(image.Width, image.Height) * .025;
            double safe = cut * 2.5;
            context.DrawRectangle(null, ComicTrimPen,
                new Rect(image.X + cut, image.Y + cut, image.Width - 2 * cut, image.Height - 2 * cut));
            context.DrawRectangle(null, ComicSafePen,
                new Rect(image.X + safe, image.Y + safe, image.Width - 2 * safe, image.Height - 2 * safe));
        }
    }
}
