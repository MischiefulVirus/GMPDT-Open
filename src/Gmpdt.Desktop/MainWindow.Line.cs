// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed class PendingLine(Document document, SD.PointF start, bool reverse)
        {
            public Document Document { get; } = document;
            public Layer Layer { get; } = document.Active;
            public SD.PointF[] Points { get; } = { start, start, start, start };
            public SD.RectangleF Bounds => SD.RectangleF.FromLTRB(
                Math.Min(Points[0].X, Points[1].X), Math.Min(Points[0].Y, Points[1].Y),
                Math.Max(Points[0].X, Points[1].X), Math.Max(Points[0].Y, Points[1].Y));
            public bool Reverse { get; } = reverse;
            public bool Initial { get; set; } = true;
            public int Handle { get; set; } = -1;
            public SD.PointF Last { get; set; } = start;
            public IPointer Pointer { get; set; }
            public PointerUpdateKind ReleaseButton { get; set; }
            public LinePreview Preview { get; set; }
        }

        private sealed class LinePreview : IDisposable
        {
            public SD.Rectangle Bounds { get; }
            public SD.Size Size { get; }
            public byte[] Mask { get; }
            public List<Layer> Layers { get; } = new();
            public int ActiveIndex { get; }

            public LinePreview(Document document, SD.Rectangle bounds, SD.Size size)
            {
                Bounds = bounds;
                Size = size;
                Mask = GradientPreview.SampleMask(document, bounds, size);
                ActiveIndex = document.Cur;
                try
                {
                    foreach (var layer in document.Layers)
                        Layers.Add(layer.View(CanvasViewport.Sample(layer.Bmp, bounds, size)));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                foreach (var layer in Layers) layer.Bmp.Dispose();
            }
        }

        private PendingLine lineDraft;
        private bool IsCurve => this.FindControl<ComboBox>("LineMode").SelectedIndex == 1;
        private bool HasCanvasDraft => gradient != null || lineDraft != null;

        private void FinishCanvasDraft()
        {
            FinishGradient();
            FinishLine();
        }

        private void CancelCanvasDraft()
        {
            CancelGradient();
            CancelLine();
        }

        private void BeginLine(PointerPressedEventArgs e, SD.PointF at, bool rightButton)
        {
            if (lineDraft?.Pointer != null) return;
            if (lineDraft != null)
            {
                float radius = (float)(9 / view.Zoom);
                var points = lineDraft.Points;
                lineDraft.Handle = Array.FindIndex(points, 0, IsCurve ? 4 : 2,
                    point => Math.Abs(point.X - at.X) <= radius && Math.Abs(point.Y - at.Y) <= radius);
                var bounds = lineDraft.Bounds;
                bounds.Inflate(radius, radius);
                if (lineDraft.Handle < 0 && !bounds.Contains(at)) FinishLine();
            }

            lineDraft ??= new PendingLine(doc, at, rightButton);
            lineDraft.Last = at;
            lineDraft.Pointer = e.Pointer;
            lineDraft.ReleaseButton = rightButton ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased;
            e.Pointer.Capture(view);
            SyncCanvasEditActions();
            RefreshLinePreview();
        }

        private void MoveLine(Point point, KeyModifiers modifiers)
        {
            var current = lineDraft;
            var at = view.ToImageUnclamped(point);
            var points = current.Points;
            if (current.Initial)
            {
                float dx = at.X - points[0].X, dy = at.Y - points[0].Y;
                if (modifiers.HasFlag(KeyModifiers.Shift))
                {
                    double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                    double length = Math.Sqrt(dx * dx + dy * dy);
                    dx = (float)(Math.Cos(angle) * length);
                    dy = (float)(Math.Sin(angle) * length);
                }
                points[1] = new SD.PointF(points[0].X + dx, points[0].Y + dy);
                points[2] = new SD.PointF(points[0].X + dx / 3, points[0].Y + dy / 3);
                points[3] = new SD.PointF(points[1].X - dx / 3, points[1].Y - dy / 3);
            }
            else if (current.Handle >= 0)
            {
                points[current.Handle] = at;
            }
            else
            {
                for (int index = 0; index < points.Length; index++)
                    points[index] = new SD.PointF(points[index].X + at.X - current.Last.X, points[index].Y + at.Y - current.Last.Y);
            }
            current.Last = at;
            RefreshLinePreview();
        }

        private void ReleaseLine()
        {
            if (lineDraft == null) return;
            lineDraft.Pointer = null;
            lineDraft.Initial = false;
        }

        private void DrawLine(SD.Graphics graphics, PendingLine current)
        {
            graphics.SmoothingMode = this.FindControl<ToggleButton>("BrushAntialias").IsChecked == true
                ? SD2D.SmoothingMode.AntiAlias : SD2D.SmoothingMode.None;
            graphics.PixelOffsetMode = SD2D.PixelOffsetMode.Half;
            var dash = (SD2D.DashStyle)this.FindControl<ComboBox>("LineStyle").SelectedIndex;
            // Skia applies the stroke cap to all dashes, so use the WinForms flat dash cap here.
            var cap = dash == SD2D.DashStyle.Solid ? SD2D.LineCap.Round : SD2D.LineCap.Flat;
            using var pen = new SD.Pen(current.Reverse ? secondary : primary, (float)brushSize)
            {
                DashStyle = dash, LineJoin = SD2D.LineJoin.Round, StartCap = cap, EndCap = cap,
            };
            var points = current.Points;
            if (IsCurve) graphics.DrawBezier(pen, points[0], points[2], points[3], points[1]);
            else graphics.DrawLine(pen, points[0], points[1]);
        }

        private void RefreshLinePreview()
        {
            var current = lineDraft;
            if (current == null) return;
            view.SetLineGuide(current.Points, IsCurve);
            if (!current.Layer.Visible || current.Layer.Opacity <= 0) return;
            if (current.Points[0] == current.Points[1])
            {
                view.ClearEditFrame();
                view.SetLineGuide(current.Points, IsCurve);
                return;
            }
            if (current.Preview == null)
            {
                if (!view.TryEditPreviewViewport(out var bounds, out var size)) return;
                current.Preview = new LinePreview(doc, bounds, size);
            }

            var preview = current.Preview;
            var active = preview.Layers[preview.ActiveIndex];
            using var painted = Px.Clone(active.Bmp);
            using (var graphics = SD.Graphics.FromImage(painted))
            {
                float sx = (float)preview.Size.Width / preview.Bounds.Width;
                float sy = (float)preview.Size.Height / preview.Bounds.Height;
                using var mapping = new SD2D.Matrix(sx, 0, 0, sy, -preview.Bounds.X * sx, -preview.Bounds.Y * sy);
                graphics.Transform = mapping;
                DrawLine(graphics, current);
            }
            if (preview.Mask != null)
            {
                var before = Px.Get(active.Bmp);
                var after = Px.Get(painted);
                for (int index = 0; index < after.Length; index++)
                    if (preview.Mask[index] != 255) after[index] = Px.Lerp(before[index], after[index], preview.Mask[index]);
                Px.Set(painted, after);
            }

            preview.Layers[preview.ActiveIndex] = active.View(painted);
            try
            {
                using var frame = Document.Compose(preview.Layers, preview.Size.Width, preview.Size.Height);
                view.SetEditFrame(frame, preview.Bounds);
            }
            finally
            {
                preview.Layers[preview.ActiveIndex] = active;
            }
        }

        private void FinishLine()
        {
            var current = lineDraft;
            if (current == null) return;
            CancelLine();
            if (doc != current.Document || doc.Active != current.Layer || current.Points[0] == current.Points[1]) return;
            var before = doc.HasSel ? Px.Get(current.Layer.Bmp) : null;
            using (var graphics = SD.Graphics.FromImage(current.Layer.Bmp)) DrawLine(graphics, current);
            if (before != null) doc.ClipRestore(before, new SD.Rectangle(0, 0, doc.W, doc.H));
            doc.Commit("Line");
        }

        private void CancelLine()
        {
            var current = lineDraft;
            if (current == null) return;
            lineDraft = null;
            current.Preview?.Dispose();
            view.ClearEditFrame();
            SyncCanvasEditActions();
            if (current.Pointer?.Captured == view) current.Pointer.Capture(null);
        }

        private void OnLineOptionChanged(object sender, SelectionChangedEventArgs e) => RefreshLinePreview();
    }
}
