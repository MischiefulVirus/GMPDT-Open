// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly string[] DrawingRulerModes =
        {
            "Off", "Straight", "Circular", "Elliptical", "Radial", "Mirror",
            "Kaleidoscope", "Array", "Perspective array", "Tile", "Half-drop",
        };
        private static readonly IPen DrawingRulerPen = new Pen(
            new SolidColorBrush(Color.FromArgb(165, 125, 219, 251)), 1, DashStyle.Dash);

        private DrawingRulerSettings rulerSettings = DrawingRulerSettings.Default;
        internal DrawingRulerSettings CurrentDrawingRuler => rulerSettings;
        private bool rulerDialogOpen;

        private async void OnConfigureRuler(object sender, RoutedEventArgs e) => await ConfigureDrawingRuler();

        private void OnSelectRulerAnchor(object sender, RoutedEventArgs e) =>
            SelectTool((int)PaintTool.RulerAnchor);

        private void OnClearRuler(object sender, RoutedEventArgs e)
        {
            // Clearing disables snapping and hides guides but deliberately retains the anchor.
            rulerSettings = rulerSettings with { Kind = RulerKind.Off };
            view.InvalidateVisual();
        }

        private void SetDrawingRulerAnchor(SD.PointF at)
        {
            rulerSettings = rulerSettings with { Anchor = at };
            SelectTool((int)PaintTool.Brush);
            view.InvalidateVisual();
        }

        private DrawingRulerStroke CreateDrawingRulerStroke(SD.PointF down) =>
            new(rulerSettings, doc.W, doc.H, down);

        internal async Task ConfigureDrawingRuler()
        {
            if (rulerDialogOpen || windowClosed) return;
            var current = rulerSettings;
            var mode = new ComboBox { ItemsSource = DrawingRulerModes, SelectedIndex = (int)current.Kind };
            var angle = RulerNumber((decimal)current.Angle, 0, 360);
            var copies = RulerNumber(current.Copies, 2, 12);
            var spacing = RulerNumber((decimal)current.Spacing, 1, 2000);
            var aspect = RulerNumber((decimal)current.Aspect, .10m, 5, "0.00");
            var tileCount = new ComboBox { Width = 112 };
            var tileCounts = new[] { 2, 3, 4 };
            var dropCounts = new[] { 2, 4 };
            var fields = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 8,
            };
            (string Label, Control Input)[] rows =
            {
                ("Mode", mode), ("Angle", angle), ("Copies", copies), ("Spacing", spacing),
                ("Ellipse ratio", aspect), ("Pattern grid", tileCount),
            };
            for (int row = 0; row < rows.Length; row++)
            {
                var (label, input) = rows[row];
                var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(input, label);
                Grid.SetRow(caption, row);
                Grid.SetRow(input, row);
                Grid.SetColumn(input, 1);
                fields.Children.Add(caption);
                fields.Children.Add(input);
            }

            void UpdatePatternControls(int selection)
            {
                bool halfDrop = (RulerKind)mode.SelectedIndex == RulerKind.HalfDrop;
                bool isPattern = halfDrop || (RulerKind)mode.SelectedIndex == RulerKind.Tile;
                tileCount.IsEnabled = isPattern;
                angle.IsEnabled = copies.IsEnabled = spacing.IsEnabled = aspect.IsEnabled = !isPattern;
                var counts = halfDrop ? dropCounts : tileCounts;
                tileCount.ItemsSource = Array.ConvertAll(counts, count => $"{count} × {count}");
                tileCount.SelectedIndex = Math.Max(0, Array.IndexOf(counts, selection));
            }

            int CurrentTileCount() => tileCount.SelectedItem is string selected && selected.Length > 0
                ? selected[0] - '0' : current.TileCount;

            UpdatePatternControls(current.TileCount);
            mode.SelectionChanged += (_, _) => UpdatePatternControls(CurrentTileCount());

            var window = new Window
            {
                Title = "Drawing ruler",
                Width = 390,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
            var ok = new Button
            {
                Content = "OK", IsDefault = true, MinWidth = 80,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var cancel = new Button
            {
                Content = "Cancel", IsCancel = true, MinWidth = 80,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { ok, cancel },
            };
            window.Content = new StackPanel
            {
                Spacing = 12, Margin = new Thickness(16), Children = { fields, buttons },
            };
            ok.Click += (_, _) =>
            {
                if (mode.SelectedIndex < 0 || angle.Value == null || copies.Value == null ||
                    spacing.Value == null || aspect.Value == null)
                    return;
                window.Close(new DrawingRulerSettings((RulerKind)mode.SelectedIndex,
                    (float)angle.Value.Value, (int)copies.Value.Value, (float)spacing.Value.Value,
                    (float)aspect.Value.Value, rulerSettings.Anchor, CurrentTileCount()));
            };
            cancel.Click += (_, _) => window.Close();

            rulerDialogOpen = true;
            try
            {
                var updated = await window.ShowDialog<DrawingRulerSettings?>(this);
                if (!windowClosed && updated is { } value)
                {
                    rulerSettings = value;
                    view.InvalidateVisual();
                }
            }
            finally
            {
                rulerDialogOpen = false;
            }
        }

        private static NumericUpDown RulerNumber(decimal current, decimal minimum, decimal maximum, string format = "0") =>
            new()
            {
                Value = current, Minimum = minimum, Maximum = maximum, FormatString = format,
                Width = 112, HorizontalAlignment = HorizontalAlignment.Left, ClipValueToMinMax = true,
            };

        private void DrawRulerGuide(DrawingContext context)
        {
            RenderCanvasDrawingGuides(context);
            var document = view.Document;
            var settings = rulerSettings;
            if (document == null || settings.Kind == RulerKind.Off) return;

            var center = settings.Center(document.W, document.H);
            var origin = RulerToView(center.X, center.Y);
            using var clipping = context.PushClip(view.ImageRect);
            if (settings.IsPattern)
            {
                RenderPatternGuides(context, settings.PatternCount, settings.Kind == RulerKind.HalfDrop, document.W, document.H);
                return;
            }

            int rays = settings.Kind switch
            {
                RulerKind.Radial or RulerKind.PerspectiveArray => 8,
                RulerKind.Kaleidoscope => settings.Copies,
                _ => 1,
            };
            if (settings.Kind is RulerKind.Circular or RulerKind.Elliptical)
            {
                float aspect = settings.Kind == RulerKind.Elliptical ? settings.Aspect : 1f;
                for (int i = 1; i <= 3; i++)
                {
                    double radius = (i * Math.Min(document.W, document.H) / 8f) * view.Zoom;
                    context.DrawEllipse(null, DrawingRulerPen, origin, radius, radius * aspect);
                }
            }
            else
            {
                float length = Math.Max(document.W, document.H) * 2f;
                float baseAngle = settings.Angle * MathF.PI / 180;
                for (int i = 0; i < rays; i++)
                {
                    float angle = baseAngle + i * MathF.PI * 2 / rays;
                    float dx = MathF.Cos(angle) * length, dy = MathF.Sin(angle) * length;
                    context.DrawLine(DrawingRulerPen, rays == 1 ? RulerToView(center.X - dx, center.Y - dy) : origin,
                        RulerToView(center.X + dx, center.Y + dy));
                }
            }
            context.DrawEllipse(null, DrawingRulerPen, origin, 5, 5);
        }

        private void RenderPatternGuides(DrawingContext context, int count, bool halfDrop, int width, int height)
        {
            float cellWidth = (float)width / count, cellHeight = (float)height / count;
            for (int column = 0; column < count; column++)
            {
                float x = column * cellWidth;
                if (column > 0)
                    context.DrawLine(DrawingRulerPen, RulerToView(x, 0), RulerToView(x, height));
                double offset = RepeatPatternGeometry.ColumnOffset(column, halfDrop);
                for (int row = 0; row < count; row++)
                {
                    float y = (float)((row + offset) * cellHeight);
                    if (y > 0 && y < height)
                        context.DrawLine(DrawingRulerPen, RulerToView(x, y), RulerToView(x + cellWidth, y));
                }
            }
        }

        private Point RulerToView(float x, float y) => new(view.PanX + x * view.Zoom, view.PanY + y * view.Zoom);
    }
}
