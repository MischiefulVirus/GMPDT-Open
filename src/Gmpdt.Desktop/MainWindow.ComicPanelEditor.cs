// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private async void OnEditComicPanelBorders(object sender, RoutedEventArgs e) => await EditComicPanelBordersAsync();

    internal async Task EditComicPanelBordersAsync()
    {
        var target = doc;
        var tab = activeTab;
        if (windowClosed || comicDialogOpen || target == null) return;

        EndInteractions();
        FinishCanvasDraft();
        if (!StillOnDocument(tab, target)) return;
        var layer = target.Active;
        if (layer.Settings.ComicPanels is not { } original || !original.IsValid(target.W, target.H))
        {
            await Dialogs.Info(this, "Edit comic panel borders",
                "Select the border layer from Create Comic Page or Divide Comic Panel. Older raster-only borders can't be edited as panels.");
            return;
        }

        var panels = new List<ComicPanelBounds>(original.Panels);
        var list = new ComboBox { MinWidth = 100 };
        var x = Coordinate(original.Panels[0].X, 0, target.W);
        var y = Coordinate(original.Panels[0].Y, 0, target.H);
        var width = Coordinate(original.Panels[0].Width, 1, target.W);
        var height = Coordinate(original.Panels[0].Height, 1, target.H);
        var border = Coordinate(original.Border, 1, 60);
        var fields = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 8, RowSpacing = 7,
        };
        AddComicField(fields, 0, "Panel", list);
        AddComicField(fields, 1, "Panel X (px)", x);
        AddComicField(fields, 2, "Panel Y (px)", y);
        AddComicField(fields, 3, "Panel width (px)", width);
        AddComicField(fields, 4, "Panel height (px)", height);
        AddComicField(fields, 5, "All borders (px)", border);
        var preview = new ComicPanelEditorPreview(target.W, target.H) { MinHeight = 245, MinWidth = 130 };
        AutomationProperties.SetName(preview, "Panel border preview");
        var add = new Button { Content = "Add panel" };
        var remove = new Button { Content = "Remove panel" };
        var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 75 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 75 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var controls = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                fields,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { add, remove } },
            },
        };
        var work = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 18, Children = { controls, preview } };
        Grid.SetColumn(preview, 1);
        var dialog = new Window
        {
            Title = "Edit comic panel borders", Width = 590, CanResize = false, ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 10,
                Children =
                {
                    work, status,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8,
                        HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, apply },
                    },
                },
            },
        };
        bool loading = false;
        ComicPanelLayout accepted = null;

        ComicPanelLayout Current() => new((double)(border.Value ?? 0), panels.ToArray());

        void UpdatePreview()
        {
            var value = Current();
            bool valid = value.IsValid(target.W, target.H);
            apply.IsEnabled = valid;
            add.IsEnabled = panels.Count < ComicPanelLayout.MaximumPanels && target.W > value.Border * 2 && target.H > value.Border * 2;
            remove.IsEnabled = panels.Count > 1 && list.SelectedIndex >= 0;
            status.Text = valid
                ? "The blue outline is the selected panel. Changes affect only this border layer."
                : "Keep every panel and its full border inside the page. A panel must be wider and taller than its border.";
            preview.SetLayout(value, list.SelectedIndex);
            comicDivisionPreview = valid ? (target, value.Panels.Select(p => new Rect(p.X, p.Y, p.Width, p.Height)).ToArray(), value.Border) : null;
            view.InvalidateVisual();
        }

        void SetFields()
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= panels.Count) return;
            var panel = panels[index];
            loading = true;
            try
            {
                x.Value = (decimal)panel.X; y.Value = (decimal)panel.Y;
                width.Value = (decimal)panel.Width; height.Value = (decimal)panel.Height;
            }
            finally { loading = false; }
            UpdatePreview();
        }

        void SetList(int index)
        {
            loading = true;
            try
            {
                list.ItemsSource = Enumerable.Range(1, panels.Count).Select(i => $"Panel {i}").ToArray();
                list.SelectedIndex = Math.Clamp(index, 0, panels.Count - 1);
            }
            finally { loading = false; }
            SetFields();
        }

        list.SelectionChanged += (_, _) => { if (!loading) SetFields(); };
        foreach (var field in new[] { x, y, width, height })
            field.ValueChanged += (_, _) =>
            {
                if (loading || list.SelectedIndex < 0) return;
                panels[list.SelectedIndex] = new ComicPanelBounds((double)(x.Value ?? 0), (double)(y.Value ?? 0),
                    (double)(width.Value ?? 0), (double)(height.Value ?? 0));
                UpdatePreview();
            };
        border.ValueChanged += (_, _) => UpdatePreview();
        add.Click += (_, _) =>
        {
            if (!add.IsEnabled) return;
            double thickness = (double)(border.Value ?? 1);
            double w = Math.Max(thickness + 1, Math.Round(target.W / 3d));
            double h = Math.Max(thickness + 1, Math.Round(target.H / 3d));
            panels.Add(new ComicPanelBounds((target.W - w) / 2, (target.H - h) / 2, w, h));
            SetList(panels.Count - 1);
        };
        remove.Click += (_, _) =>
        {
            if (!remove.IsEnabled) return;
            int index = list.SelectedIndex;
            panels.RemoveAt(index);
            SetList(index);
        };
        apply.Click += (_, _) =>
        {
            var candidate = Current();
            if (!candidate.IsValid(target.W, target.H)) return;
            accepted = candidate;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();

        comicDialogOpen = true;
        try
        {
            SetList(0);
            await dialog.ShowDialog(this);
            if (accepted == null || !StillOnDocument(tab, target) || !ReferenceEquals(layer, target.Active) ||
                !ReferenceEquals(layer.Settings.ComicPanels, original)) return;
            ReplaceComicPanelLayout(target, accepted);
            view.Refresh();
        }
        catch (Exception error)
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not edit comic panel borders", error.Message);
        }
        finally
        {
            comicDivisionPreview = null;
            comicDialogOpen = false;
            view.InvalidateVisual();
        }

        static NumericUpDown Coordinate(double value, decimal minimum, decimal maximum)
        {
            var field = ComicNumber((decimal)value, minimum, maximum);
            field.ParsingNumberStyle = System.Globalization.NumberStyles.Number;
            field.FormatString = "0.##";
            return field;
        }
    }

    internal static bool ReplaceComicPanelLayout(Document target, ComicPanelLayout layout)
    {
        var layer = target.Active;
        if (layer.Settings.ComicPanels is not { } original || !layout.IsValid(target.W, target.H)) return false;
        if (original.Border == layout.Border && original.Panels.SequenceEqual(layout.Panels)) return false;
        var bitmap = RenderComicPanels(target.W, target.H, layout);
        var previous = layer.Bmp;
        layer.Bmp = bitmap;
        previous.Dispose();
        layer.Settings = layer.Settings with { ComicPanels = layout };
        target.Commit("Edit Comic Panel Borders", preserveLayerAlpha: false, keepText: true);
        return true;
    }

    internal static SD.Bitmap RenderComicPanels(int width, int height, ComicPanelLayout layout)
    {
        if (!layout.IsValid(width, height)) throw new ArgumentException("Invalid comic panel geometry.", nameof(layout));
        var bitmap = Px.Make(width, height);
        try
        {
            using var graphics = SD.Graphics.FromImage(bitmap);
            using var pen = new SD.Pen(SD.Color.Black, (float)layout.Border);
            graphics.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            foreach (var panel in layout.Panels)
                graphics.DrawRectangle(pen, (float)panel.X, (float)panel.Y, (float)panel.Width, (float)panel.Height);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }
}

internal sealed class ComicPanelEditorPreview(int width, int height) : Control
{
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.FromRgb(0, 113, 180));
    private ComicPanelLayout layout;
    private int selected;
    internal ComicPanelLayout PreviewLayout => layout;

    internal void SetLayout(ComicPanelLayout value, int index)
    {
        layout = value;
        selected = index;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min((Bounds.Width - 12) / width, (Bounds.Height - 12) / height);
        if (scale <= 0 || layout == null) return;
        var page = new Rect((Bounds.Width - width * scale) * .5, (Bounds.Height - height * scale) * .5,
            width * scale, height * scale);
        context.FillRectangle(Brushes.White, page);
        using (context.PushClip(page))
        {
            double thickness = Math.Max(1, layout.Border * scale);
            var pen = new Pen(Brushes.Black, thickness);
            var selectedPen = new Pen(SelectionBrush, Math.Max(1.5, thickness));
            for (int i = 0; i < layout.Panels.Length; i++)
                if (i != selected) Draw(layout.Panels[i], pen);
            if (selected >= 0 && selected < layout.Panels.Length) Draw(layout.Panels[selected], selectedPen);

            void Draw(ComicPanelBounds panel, Pen outline)
            {
                if (panel.Width <= 0 || panel.Height <= 0) return;
                context.DrawRectangle(null, outline, new Rect(page.X + panel.X * scale, page.Y + panel.Y * scale,
                    panel.Width * scale, panel.Height * scale));
            }
        }
    }
}
