// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using SkiaSharp;
using SD = System.Drawing;
using SColor = System.Drawing.Color;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly int[] WorkspaceToolOrder = { 5, 6, 7, 8, 9, 10, 16, 17, 3, 11, 0, 1, 56, 2, 4, 18, 20, 21, 22, 23, 24, 19, 25, 57, 26, 27, 12, 13, 15, 14, 28 };
        private static readonly string[] WorkspaceIconNames =
        {
            "New", "Open", "Save", "Cut", "Copy", "Paste", "Crop to Selection", "Deselect", "Undo", "Redo",
            "Rectangle Select", "Ellipse Select", "Paint Bucket", "Paintbrush", "Eraser", "Pencil", "Color Picker",
            "Add New Layer", "Delete Layer", "Duplicate Layer", "Move Layer Up", "Move Layer Down", "Merge Layer Down",
            "Best Fit", "Zoom Out", "Zoom In", "Swap", "History", "Visible", "Palette", "Gradient", "Finish", "Cancel", "Line", "Rectangle", "Ellipse", "Rounded Rectangle"
        };
        // Avalonia drawing images, cropped bitmaps and pens belong to their UI dispatcher.
        // Share the atlas and artwork across windows within a dispatcher, not across sessions.
        private static readonly ConditionalWeakTable<Dispatcher, Dictionary<string, IImage>> WorkspaceIcons = new();
        private static readonly Lazy<Bitmap> SharedColorWheel = new(BuildColorWheel);
        private readonly Dictionary<string, IImage> workspaceIcons =
            WorkspaceIcons.GetValue(Dispatcher.UIThread, static _ => LoadWorkspaceIcons());
        private readonly ConditionalWeakTable<SD.Bitmap, Bitmap> layerThumbnails = new();
        private readonly ConditionalWeakTable<CompactInkRaster, Bitmap> inkThumbnails = new();
        private bool syncingZoom;

        private static Dictionary<string, IImage> LoadWorkspaceIcons()
        {
            // Default theme icons rasterized from the first-party EditorIcons sources.
            using var stream = AssetLoader.Open(new Uri("avares://GMPDT.Linux/Assets/workspace-icons.png"));
            var atlas = new Bitmap(stream);
            var icons = new Dictionary<string, IImage>();
            for (int index = 0; index < WorkspaceIconNames.Length; index++)
                icons.Add(WorkspaceIconNames[index], new CroppedBitmap
                {
                    Source = atlas,
                    SourceRect = new PixelRect(index % 10 * 20, index / 10 * 20, 20, 20),
                });
            // Lasso and Magic Wand are drawn as vectors from the EditorIcons geometry instead of
            // adding entries to the rasterized atlas.
            var pen = new Pen(new SolidColorBrush(Color.Parse("#F2F2F2")), 1.35)
            {
                LineJoin = PenLineJoin.Round, LineCap = PenLineCap.Round,
            };
            var accent = new Pen(new SolidColorBrush(Color.Parse("#C2B1FF")), 1.6)
            {
                LineJoin = PenLineJoin.Round, LineCap = PenLineCap.Round,
            };
            icons.Add("Lasso Select", BuildLassoIcon(pen, accent));
            icons.Add("Magic Wand", BuildMagicWandIcon(pen, accent));
            icons.Add("Zoom", BuildZoomIcon(pen, accent));
            icons.Add("Pan", BuildPanIcon(pen));
            icons.Add("Move Selected Pixels", LoadEditorIcon("Move Selected Pixels"));
            icons.Add("Move Selection", LoadEditorIcon("Move Selection"));
            icons.Add("Pick Layer", LoadEditorIcon("Pick Layer"));
            icons.Add("Eraser Bucket", LoadEditorIcon("Eraser Bucket"));
            foreach (var name in new[] { "Smudge Brush", "Blur Brush", "Liquify Push",
                "Lasso Fill", "Lasso Eraser", "Selection Brush", "Clone Stamp", "Text", "Recolor", "Ruler Anchor" }.Concat(OriginalShapeGeometry.Names.Skip(4)))
                icons.Add(name, LoadEditorIcon(name));
            return icons;
        }

        private static IImage LoadEditorIcon(string name)
        {
            var icon = EditorIcons.Get(name); // Shared cache; the caller does not own this bitmap.
            using var stream = new MemoryStream();
            icon.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            stream.Position = 0;
            return new Bitmap(stream);
        }

        private static StreamGeometry SmoothClosedGeometry(IReadOnlyList<Point> points)
        {
            var geometry = new StreamGeometry();
            using var context = geometry.Open();
            int count = points.Count;
            Point Mid(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            context.BeginFigure(Mid(points[count - 1], points[0]), false);
            for (int index = 0; index < count; index++)
            {
                Point current = points[index];
                context.QuadraticBezierTo(current, Mid(current, points[(index + 1) % count]));
            }
            context.EndFigure(true);
            return geometry;
        }

        private static StreamGeometry Polyline(IEnumerable<Point> points, bool closed)
        {
            var geometry = new StreamGeometry();
            using var context = geometry.Open();
            Point? first = null;
            foreach (var point in points)
            {
                if (first == null)
                {
                    context.BeginFigure(point, false);
                    first = point;
                }
                else context.LineTo(point);
            }
            if (first != null) context.EndFigure(closed);
            return geometry;
        }

        private static IImage BuildLassoIcon(IPen pen, IPen accent)
        {
            var body = SmoothClosedGeometry(new[]
            {
                new Point(4, 13), new Point(4, 7), new Point(11, 4),
                new Point(16, 7), new Point(13, 13), new Point(7, 14),
            });
            var tail = Polyline(new[] { new Point(7, 14), new Point(8, 17), new Point(12, 17) }, closed: false);
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing { Geometry = body, Pen = pen });
            group.Children.Add(new GeometryDrawing { Geometry = tail, Pen = accent });
            return new DrawingImage { Drawing = group };
        }

        private static IImage BuildMagicWandIcon(IPen pen, IPen accent)
        {
            var shaft = Polyline(new[] { new Point(4, 16), new Point(11, 9) }, closed: false);
            var star = Polyline(new[]
            {
                new Point(10, 6), new Point(14, 5), new Point(15, 1), new Point(16, 5),
                new Point(19, 6), new Point(16, 7), new Point(15, 11), new Point(14, 7),
            }, closed: true);
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing { Geometry = shaft, Pen = pen });
            group.Children.Add(new GeometryDrawing { Geometry = star, Pen = accent });
            return new DrawingImage { Drawing = group };
        }

        private static IImage BuildZoomIcon(IPen pen, IPen accent)
        {
            var lens = new EllipseGeometry(new Rect(3, 3, 10, 10));
            var handle = Polyline(new[] { new Point(12, 12), new Point(17, 17) }, closed: false);
            var horizontal = Polyline(new[] { new Point(5, 8), new Point(11, 8) }, closed: false);
            var vertical = Polyline(new[] { new Point(8, 5), new Point(8, 11) }, closed: false);
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing { Geometry = lens, Pen = pen });
            group.Children.Add(new GeometryDrawing { Geometry = handle, Pen = pen });
            group.Children.Add(new GeometryDrawing { Geometry = horizontal, Pen = accent });
            group.Children.Add(new GeometryDrawing { Geometry = vertical, Pen = accent });
            return new DrawingImage { Drawing = group };
        }

        private static IImage BuildPanIcon(IPen pen)
        {
            var hand = Polyline(new[]
            {
                new Point(5, 10), new Point(5, 5), new Point(7, 5), new Point(7, 9),
                new Point(8, 3), new Point(10, 3), new Point(10, 9), new Point(12, 5),
                new Point(14, 5), new Point(14, 10), new Point(16, 8), new Point(17, 10),
                new Point(15, 15), new Point(12, 17), new Point(7, 16), new Point(3, 12),
                new Point(4, 10), new Point(6, 12),
            }, closed: false);
            return new DrawingImage
            {
                Drawing = new GeometryDrawing { Geometry = hand, Pen = pen },
            };
        }

        private void InitializeWorkspace()
        {
            foreach (var button in this.GetLogicalDescendants().OfType<Button>().Where(b => b.Tag is string))
            {
                var name = (string)button.Tag;
                button.Content = new Image { Source = workspaceIcons[name], Width = 20, Height = 20 };
                AutomationProperties.SetName(button, name);
                ToolTip.SetTip(button, name == "Swap" ? "Swap primary and secondary colors" : name);
            }

            var tools = this.FindControl<ListBox>("ToolBox");
            foreach (int index in WorkspaceToolOrder)
            {
                var name = ToolNames[index];
                var item = new ListBoxItem
                {
                    Tag = index,
                    Content = new Image { Source = workspaceIcons[name], Width = 20, Height = 20 },
                };
                AutomationProperties.SetName(item, name);
                const string shortcuts = "BEPFISSSSMMGOOOOZH";
                char? shortcut = (PaintTool)index switch
                {
                    PaintTool.CloneStamp => 'K',
                    PaintTool.Recolor => 'C',
                    PaintTool.Text => 'T',
                    _ when ShapeKind((PaintTool)index) >= 0 => 'O',
                    _ => index < shortcuts.Length ? shortcuts[index] : null,
                };
                ToolTip.SetTip(item, shortcut is char key ? $"{name} ({key})" : name);
                item.PointerPressed += (_, _) =>
                {
                    // Extra shapes share the Rectangle rail highlight. Clicking the already
                    // highlighted Rectangle must still choose that tool like WinForms.
                    if (tools.SelectedItem == item && (int)tool != index) SelectTool(index);
                };
                tools.Items.Add(item);
            }
            SelectTool((int)PaintTool.Brush);

            this.FindControl<Image>("ColorWheel").Source = SharedColorWheel.Value;
            view.FitCompleted += SyncZoom;
            InitializePalettePanel();
            InitializeLayerColorLabels();
            InitializeLayerGroupMenu();
        }

        private void SyncHistory()
        {
            var history = this.FindControl<ListBox>("HistoryList");
            var names = doc?.Hist.Select(snapshot => snapshot.Name).ToArray() ?? Array.Empty<string>();
            syncing = true;
            if (history.ItemsSource is not string[] previous || !previous.SequenceEqual(names))
                history.ItemsSource = names;
            history.SelectedIndex = doc?.HI ?? -1;
            this.FindControl<Button>("UndoAction").IsEnabled = doc?.HI > 0;
            this.FindControl<Button>("RedoAction").IsEnabled = doc != null && doc.HI + 1 < names.Length;
            syncing = false;
        }

        private void OnHistorySelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!syncing && sender is ListBox list && list.SelectedIndex >= 0)
            {
                doc?.Goto(list.SelectedIndex);
                view.Focus();
            }
        }

        private sealed record LayerRow(string Name, string Properties, IImage Eye, bool Visible, string EyeName, Bitmap Preview,
            IBrush ColorLabel, bool HasColorLabel, string ColorLabelText, long Identity)
        {
            public double EyeOpacity => Visible ? 1 : 0.35;
        }

        private static string LayerCaption(Layer layer)
        {
            var state = layer.Settings;
            string marks = (state.Clipped ? "↳ " : "") + (state.AlphaLock ? "α " : "") +
                (state.Text != null ? "T " : state.Adjustment != null ? "ƒ " : "");
            return (state.FolderName == null ? "" : state.FolderName + " › ") + marks + layer.Name;
        }

        private LayerRow CreateLayerRow(Layer layer)
        {
            var label = LayerColorLabelBrush(layer.Settings.ColorLabel);
            var thumbnail = layer.Ink is { } ink
                ? inkThumbnails.GetValue(ink, _ => CreateLayerThumbnail(layer.Bmp))
                : layerThumbnails.GetValue(layer.Frozen ?? layer.Bmp, CreateLayerThumbnail);
            string mode = layer.HasClippedCoverage ? $"Clipped {layer.Settings.ClippedCoverage}" : layer.Blend.ToString();
            return new LayerRow(LayerCaption(layer), $"{mode} · {layer.Opacity:P0}" +
                (layer.RasterMask == null ? "" : layer.RasterMaskEnabled ? " · Mask" : " · Mask off") +
                (layer.Settings.Draft ? " · Draft" : "") +
                (layer.Ink != null ? $" · {layer.Ink.Depth}-bit ink" : ""),
                workspaceIcons["Visible"], layer.Visible, $"Visibility of {layer.Name}", thumbnail,
                label, label != null, label != null ? layer.Settings.ColorLabel + " layer label" : null, layer.EditIdentity);
        }

        internal static Bitmap CreateLayerThumbnail(SD.Bitmap source) => CreateThumbnail(source, 47, 47, fitBoundsToImage: true);

        private static Bitmap CreateThumbnail(SD.Bitmap source, int previewWidth, int previewHeight, bool checkerboard = false, bool fitBoundsToImage = false)
        {
            double scale = Math.Min((double)previewWidth / source.Width, (double)previewHeight / source.Height);
            int width = Math.Clamp((int)Math.Round(source.Width * scale), 1, previewWidth);
            int height = Math.Clamp((int)Math.Round(source.Height * scale), 1, previewHeight);
            if (fitBoundsToImage)
            {
                previewWidth = width;
                previewHeight = height;
            }
            using var thumbnail = Px.Make(previewWidth, previewHeight);
            using (var graphics = SD.Graphics.FromImage(thumbnail))
            {
                if (checkerboard)
                {
                    graphics.Clear(SColor.FromArgb(60, 60, 60));
                    using var light = new SD.SolidBrush(SColor.FromArgb(87, 87, 87));
                    for (int y = 0; y < previewHeight; y += 8)
                        for (int x = y % 16; x < previewWidth; x += 16)
                            graphics.FillRectangle(light, x, y, 8, 8);
                }
                var destination = new SD.Rectangle((previewWidth - width) / 2, (previewHeight - height) / 2, width, height);
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                if ((long)source.Width * source.Height > 16_777_216 &&
                    source.Width >= width * 4 && source.Height >= height * 4)
                {
                    using var sampled = SampleLargeThumbnail(source, width, height);
                    graphics.DrawImageUnscaled(sampled, destination.Location);
                }
                else graphics.DrawImage(source, destination);
            }
            using var stream = new MemoryStream();
            thumbnail.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            stream.Position = 0;
            return new Bitmap(stream);
        }

        // These small tab/layer indicators do not need a full-resolution draw or
        // color conversion. Average a fixed grid in each output cell in premultiplied
        // space so transparent RGB does not darken the edges.
        internal static SD.Bitmap SampleLargeThumbnail(SD.Bitmap source, int width, int height)
        {
            const int grid = 4;
            const int count = grid * grid;
            var pixels = new int[checked(width * height)];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int a = 0, r = 0, g = 0, b = 0;
                    for (int j = 0; j < grid; j++)
                        for (int i = 0; i < grid; i++)
                        {
                            int sx = (int)(((2L * (x * grid + i) + 1) * source.Width) / (2L * width * grid));
                            int sy = (int)(((2L * (y * grid + j) + 1) * source.Height) / (2L * height * grid));
                            var c = source.GetPixel(sx, sy);
                            a += c.A;
                            r += c.R * c.A;
                            g += c.G * c.A;
                            b += c.B * c.A;
                        }
                    if (a != 0)
                        pixels[y * width + x] = ((a + count / 2) / count << 24) |
                            ((r + a / 2) / a << 16) | ((g + a / 2) / a << 8) | ((b + a / 2) / a);
                }
            var result = Px.Make(width, height);
            try { Px.Set(result, pixels); return result; }
            catch { result.Dispose(); throw; }
        }

        private void OnCropSelection(object sender, RoutedEventArgs e)
        {
            if (doc?.CropToSelection() == true) view.Fit();
        }

        private void SyncZoom()
        {
            var slider = this.FindControl<Slider>("ZoomSlider");
            slider.IsEnabled = doc != null;
            if (doc == null)
            {
                this.FindControl<TextBlock>("StatusRight").Text = "";
                return;
            }
            this.FindControl<TextBlock>("StatusRight").Text = $"{view.Zoom * 100:0}%";
            syncingZoom = true;
            slider.Value = Math.Log(view.Zoom / 0.02) / Math.Log(3200);
            syncingZoom = false;
        }

        private void OnZoomSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (syncingZoom || doc == null) return;
            double target = 0.02 * Math.Pow(3200, e.NewValue);
            Zoom(target / view.Zoom);
        }

        private static Bitmap BuildColorWheel()
        {
            const int size = 106;
            using var image = new SKBitmap(size, size);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    var color = WheelColor(new Point(x + 0.5, y + 0.5), size);
                    image.SetPixel(x, y, new SKColor(color.R, color.G, color.B, color.A));
                }
            }
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = data.AsStream();
            return new Bitmap(stream);
        }

        private static SColor WheelColor(Point point, double size)
        {
            double radius = size / 2;
            double x = (point.X - radius) / radius, y = (point.Y - radius) / radius;
            double distance = Math.Sqrt(x * x + y * y);
            return distance > 1 ? SColor.Transparent
                : SColor.FromArgb(Fx.FromHsl(Math.Atan2(y, x) * 180 / Math.PI, 1, 1 - distance / 2));
        }

        private void OnColorWheelPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint((Image)sender).Properties.IsLeftButtonPressed)
                PickWheelColor((Image)sender, e);
        }

        private void OnColorWheelMoved(object sender, PointerEventArgs e)
        {
            if (e.GetCurrentPoint((Image)sender).Properties.IsLeftButtonPressed)
                PickWheelColor((Image)sender, e);
        }

        private void PickWheelColor(Image wheel, PointerEventArgs e)
        {
            var color = WheelColor(e.GetPosition(wheel), wheel.Bounds.Width);
            if (color.A == 0) return;
            view.Focus();
            primary = color;
            UpdateSwatches();
            e.Handled = true;
        }

        private void OnPrimaryHexKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            if (e.Key == Key.Escape) UpdateSwatches();
            view.Focus();
            e.Handled = true;
        }

        private void OnPrimaryHexLostFocus(object sender, RoutedEventArgs e)
        {
            string input = ((TextBox)sender).Text?.Trim().TrimStart('#') ?? "";
            if (input.Length == 6 && int.TryParse(input, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
                primary = SColor.FromArgb(unchecked((int)0xFF000000) | rgb);
            UpdateSwatches();
        }
    }
}
