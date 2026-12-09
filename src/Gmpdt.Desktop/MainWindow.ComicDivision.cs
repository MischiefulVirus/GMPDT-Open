// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private (Document Document, Rect[] Panels, double Width)? comicDivisionPreview;
        private static readonly IBrush ComicDivisionBrush = new SolidColorBrush(Color.FromArgb(214, 79, 194, 249));

        private void OnDivideComicPanel(object sender, RoutedEventArgs e) => _ = DivideComicPanelAsync();

        internal async Task DivideComicPanelAsync()
        {
            if (windowClosed || comicDialogOpen || doc == null) return;
            var target = doc;
            var tab = activeTab;
            var bounds = target.HasSel ? target.SelBounds() : new SD.Rectangle(0, 0, target.W, target.H);
            if (!target.HasSel)
            {
                int inset = Math.Min(55, Math.Min(bounds.Width, bounds.Height) / 12);
                bounds.Inflate(-inset, -inset);
            }
            var axis = new ComboBox
            {
                ItemsSource = new[] { "Side by side", "Top to bottom" }, SelectedIndex = 0, MinWidth = 140,
            };
            var count = ComicNumber(2, 2, 12);
            var gutter = ComicNumber(12, 0, 250);
            var thickness = ComicNumber(4, 1, 60);
            var fields = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
                ColumnSpacing = 10, RowSpacing = 8,
            };
            AddComicField(fields, 0, "Direction", axis);
            AddComicField(fields, 1, "Panels", count);
            AddComicField(fields, 2, "Gutter (px)", gutter);
            AddComicField(fields, 3, "Border (px)", thickness);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 80 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            var dialog = new Window
            {
                Title = "Divide comic panel", Width = 416, CanResize = false,
                ShowInTaskbar = false, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(16), Spacing = 12,
                    Children =
                    {
                        fields, status,
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 8,
                            HorizontalAlignment = HorizontalAlignment.Right, Children = { apply, cancel },
                        },
                    },
                },
            };

            void UpdatePreview()
            {
                int border = (int)(thickness.Value ?? 0);
                Rect[] panels = GetComicDivision(bounds, axis.SelectedIndex == 1, (int)(count.Value ?? 0),
                    (int)(gutter.Value ?? 0), border);
                bool fits = panels.Length != 0;
                apply.IsEnabled = fits;
                status.Text = fits
                    ? (target.HasSel ? "Divides the selection bounds. " : "Divides the page inside its margin. ") +
                        "Borders will be added on a new layer."
                    : "The panels do not fit. Reduce the gutter, border, or number of panels.";
                comicDivisionPreview = fits ? (target, panels, border) : null;
                view.InvalidateVisual();
            }

            axis.SelectionChanged += (_, _) => UpdatePreview();
            count.ValueChanged += (_, _) => UpdatePreview();
            gutter.ValueChanged += (_, _) => UpdatePreview();
            thickness.ValueChanged += (_, _) => UpdatePreview();
            bool accepted = false;
            apply.Click += (_, _) =>
            {
                if (!apply.IsEnabled || comicDivisionPreview == null) return;
                accepted = true;
                dialog.Close();
            };
            cancel.Click += (_, _) => dialog.Close();

            comicDialogOpen = true;
            try
            {
                UpdatePreview();
                await dialog.ShowDialog(this);
                if (!accepted || windowClosed || comicDivisionPreview is not { } preview ||
                    !StillOnDocument(tab, target)) return;
                EndInteractions();
                FinishCanvasDraft();
                if (StillOnDocument(tab, target))
                    CommitComicDivision(target, preview.Panels, (float)preview.Width);
            }
            catch (Exception ex)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not divide comic panel", ex.Message);
            }
            finally
            {
                comicDivisionPreview = null;
                comicDialogOpen = false;
                view.InvalidateVisual();
            }
        }

        internal static Rect[] GetComicDivision(SD.Rectangle bounds, bool horizontal, int count, int gutter, int border)
        {
            if (count < 2 || count > 12 || gutter < 0 || border < 1) return Array.Empty<Rect>();
            double length = horizontal ? bounds.Height : bounds.Width;
            double panelLength = (length - (count - 1) * gutter) / count;
            double cross = horizontal ? bounds.Width : bounds.Height;
            if (panelLength <= border * 2 || cross <= border * 2) return Array.Empty<Rect>();

            var panels = new Rect[count];
            double halfBorder = border * .5;
            for (int i = 0; i < count; i++)
            {
                double offset = i * (panelLength + gutter);
                var panel = horizontal
                    ? new Rect(bounds.Left, bounds.Top + offset, cross, panelLength)
                    : new Rect(bounds.Left + offset, bounds.Top, panelLength, cross);
                // The entire stroke, including both sides of the border, stays within the region.
                panels[i] = panel.Deflate(halfBorder);
            }
            return panels;
        }

        internal static void CommitComicDivision(Document target, IReadOnlyList<Rect> panels, float border)
        {
            if (panels.Count == 0) return;
            SD.Bitmap bitmap = Px.Make(target.W, target.H);
            try
            {
                using (var graphics = SD.Graphics.FromImage(bitmap))
                using (var pen = new SD.Pen(SD.Color.Black, border))
                {
                    graphics.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                    foreach (var panel in panels)
                        graphics.DrawRectangle(pen, (float)panel.X, (float)panel.Y, (float)panel.Width, (float)panel.Height);
                }

                int insert = target.Cur + 1;
                target.Layers.Insert(insert, new Layer(bitmap, "Comic Panel Borders"));
                bitmap = null;
                target.Cur = insert;
                target.Commit("Divide Comic Panel");
            }
            finally { bitmap?.Dispose(); }
        }

        private void DrawComicDivisionPreview(DrawingContext context, Rect image)
        {
            if (comicDivisionPreview is not { } preview || !ReferenceEquals(preview.Document, doc)) return;
            double sx = image.Width / preview.Document.W, sy = image.Height / preview.Document.H;
            if (sx <= 0 || sy <= 0) return;
            var border = new Pen(ComicDivisionBrush, Math.Max(1, preview.Width * Math.Min(sx, sy)));
            foreach (var panel in preview.Panels)
                context.DrawRectangle(null, border, new Rect(image.X + panel.X * sx, image.Y + panel.Y * sy,
                    panel.Width * sx, panel.Height * sy));
        }
    }
}
