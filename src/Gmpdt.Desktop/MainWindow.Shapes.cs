// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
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
        private sealed class PendingShape(Document document, PaintTool tool, SD.PointF start, bool reverse,
            bool vector, bool existing)
        {
            public Document Document { get; } = document;
            public Layer Layer { get; } = document.Active;
            public SD.PointF[] Points { get; } = { start, start, start, start };
            public PaintTool Tool { get; } = tool;
            public bool Vector { get; } = vector;
            public bool Existing { get; } = existing;
            public bool IsLine => Tool == PaintTool.Line;
            public bool IsFreeform => Tool == PaintTool.FreeformShape;
            public bool HasTailHandle => Tool == PaintTool.EllipseCallout;
            // Relative to the draft rectangle so moving or resizing the balloon carries its tail.
            // Null preserves the original WinForms path exactly until the user moves the handle.
            private SD.PointF? relativeTail;
            public SD.PointF TailHandle
            {
                get
                {
                    var b = Bounds;
                    var t = relativeTail ?? new SD.PointF(.30f, 1f);
                    return new SD.PointF(b.X + b.Width * t.X, b.Y + b.Height * t.Y);
                }
            }
            public SD.PointF? CustomTail => relativeTail.HasValue ? TailHandle : null;
            public void SetTail(SD.PointF tip)
            {
                var b = Bounds;
                if (b.Width <= 0 || b.Height <= 0) return;
                var relative = new SD.PointF((tip.X - b.X) / b.Width, (tip.Y - b.Y) / b.Height);
                if (float.IsFinite(relative.X) && float.IsFinite(relative.Y)) relativeTail = relative;
            }
            public List<SD.PointF> FreeformPoints { get; } = tool == PaintTool.FreeformShape ? new() { start } : null;
            public SD.RectangleF OriginalFreeformBounds { get; set; } = new(start, SD.SizeF.Empty);
            public bool HasContent => IsLine ? Points[0] != Points[1] :
                IsFreeform ? FreeformPoints.Count > 1 : Bounds.Width > 0 && Bounds.Height > 0;
            public SD.RectangleF Bounds => SD.RectangleF.FromLTRB(
                Math.Min(Points[0].X, Points[1].X), Math.Min(Points[0].Y, Points[1].Y),
                Math.Max(Points[0].X, Points[1].X), Math.Max(Points[0].Y, Points[1].Y));
            public bool Reverse { get; } = reverse;
            public bool Initial { get; set; } = true;
            public bool TraceQuickShape { get; set; }
            public bool QuickShape { get; set; }
            public bool AwaitQuickShapeRelease { get; set; }
            public int Handle { get; set; } = -1;
            public SD.PointF ResizeAnchor { get; set; }
            public SD.SizeF ResizeSize { get; set; }
            public SD.PointF Last { get; set; } = start;
            public IPointer Pointer { get; set; }
            public PointerUpdateKind ReleaseButton { get; set; }
            public ShapePreview Preview { get; set; }
        }

        private sealed class ShapePreview : IDisposable
        {
            public SD.Rectangle Bounds { get; }
            public SD.Size Size { get; }
            public byte[] Mask { get; }
            public List<Layer> Layers { get; } = new();
            public int ActiveIndex { get; }

            public ShapePreview(Document document, SD.Rectangle bounds, SD.Size size)
            {
                Bounds = bounds;
                Size = size;
                Mask = GradientPreview.SampleMask(document, bounds, size);
                ActiveIndex = document.Cur;
                try
                {
                    foreach (var layer in document.Layers)
                        Layers.Add(layer.View(CanvasViewport.Sample(layer.Bmp, bounds, size), bounds));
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

        private PendingShape shapeDraft;
        private bool IsCurve => shapeDraft?.QuickShape != true &&
            this.FindControl<ComboBox>("LineMode").SelectedIndex == 1;
        private bool IsShapeTool => ShapeKind(tool) >= 0;
        private static int ShapeKind(PaintTool candidate) => candidate switch
        {
            PaintTool.Line => 0, PaintTool.Rectangle => 1, PaintTool.RoundedRectangle => 2, PaintTool.Ellipse => 3,
            >= PaintTool.FreeformShape and <= PaintTool.Heart => (int)candidate - (int)PaintTool.FreeformShape + 4,
            _ => -1,
        };
        private bool HasCanvasDraft => gradient != null || shapeDraft != null || placement != null ||
            selectionTransform != null || HasTextDraft || HasWarp;
        private static readonly PaintTool[] ShapeTools = new[] { PaintTool.Line, PaintTool.Rectangle,
            PaintTool.RoundedRectangle, PaintTool.Ellipse }.Concat(Enumerable.Range((int)PaintTool.FreeformShape,
                (int)PaintTool.Heart - (int)PaintTool.FreeformShape + 1).Select(value => (PaintTool)value)).ToArray();

        private void OnShapePresetChanged(object sender, SelectionChangedEventArgs e)
        {
            int index = ((ComboBox)sender).SelectedIndex;
            if (index >= 0 && IsShapeTool && tool != ShapeTools[index]) SelectTool((int)ShapeTools[index]);
        }

        private static SD.PointF[] ShapeCorners(SD.RectangleF bounds) => new[]
        {
            bounds.Location, new SD.PointF(bounds.Right, bounds.Top),
            new SD.PointF(bounds.Right, bounds.Bottom), new SD.PointF(bounds.Left, bounds.Bottom),
        };

        private void FinishCanvasDraft()
        {
            FinishGradient();
            FinishShape();
            FinishPlacement();
            FinishSelectionTransform();
            FinishTextDraft();
            FinishWarp();
        }

        private void CancelCanvasDraft()
        {
            CancelGradient();
            CancelShape();
            CancelPlacement();
            CancelSelectionTransform();
            CancelTextDraft();
            CancelWarp();
        }

        private void BeginShape(PointerPressedEventArgs e, SD.PointF at, bool rightButton)
        {
            if (shapeDraft?.Pointer != null) return;
            if (shapeDraft != null)
            {
                float radius = (float)(9 / view.Zoom);
                var bounds = shapeDraft.Bounds;
                var points = shapeDraft.IsLine ? shapeDraft.Points : ShapeCorners(bounds);
                int count = shapeDraft.IsLine && !IsCurve ? 2 : points.Length;
                shapeDraft.Handle = Array.FindIndex(points, 0, count,
                    point => Math.Abs(point.X - at.X) <= radius && Math.Abs(point.Y - at.Y) <= radius);
                if (shapeDraft.HasTailHandle && shapeDraft.HasContent)
                {
                    var tip = shapeDraft.TailHandle;
                    float dx = tip.X - at.X, dy = tip.Y - at.Y;
                    // Pick the nearer handle in the small overlap zone, including a tip on a corner.
                    if (dx * dx + dy * dy <= radius * radius && (shapeDraft.Handle < 0 ||
                        dx * dx + dy * dy <= MathF.Pow(points[shapeDraft.Handle].X - at.X, 2) +
                            MathF.Pow(points[shapeDraft.Handle].Y - at.Y, 2)))
                        shapeDraft.Handle = 4;
                }
                if (!shapeDraft.IsLine && shapeDraft.Handle is >= 0 and < 4)
                {
                    shapeDraft.ResizeAnchor = points[(shapeDraft.Handle + 2) % 4];
                    shapeDraft.ResizeSize = bounds.Size;
                }
                bounds.Inflate(radius, radius);
                if (shapeDraft.Handle < 0 && !bounds.Contains(at)) FinishShape();
            }

            shapeDraft ??= new PendingShape(doc, tool, at, rightButton, VectorLayersEnabled, existing: false);
            shapeDraft.Last = at;
            shapeDraft.Pointer = e.Pointer;
            shapeDraft.ReleaseButton = rightButton ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased;
            e.Pointer.Capture(view);
            BeginQuickShapeHold(shapeDraft, e);
            SyncCanvasEditActions();
            RefreshShapePreview();
        }

        private void MoveShape(Point point, KeyModifiers modifiers)
        {
            var current = shapeDraft;
            if (current.AwaitQuickShapeRelease) return;
            var at = view.ToImageUnclamped(point);
            var points = current.Points;
            if (current.Initial && current.IsFreeform)
            {
                var bounds = current.OriginalFreeformBounds = OriginalShapeGeometry.AppendFreeformPoint(
                    current.FreeformPoints, at, current.OriginalFreeformBounds);
                points[0] = bounds.Location;
                points[1] = new SD.PointF(bounds.Right, bounds.Bottom);
                ObserveQuickShapeMove(current, point);
            }
            else if (current.Initial)
            {
                float dx = at.X - points[0].X, dy = at.Y - points[0].Y;
                if (modifiers.HasFlag(KeyModifiers.Shift) && current.IsLine)
                {
                    double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                    double length = Math.Sqrt(dx * dx + dy * dy);
                    dx = (float)(Math.Cos(angle) * length);
                    dy = (float)(Math.Sin(angle) * length);
                }
                else if (modifiers.HasFlag(KeyModifiers.Shift))
                {
                    float side = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    dx = MathF.CopySign(side, dx);
                    dy = MathF.CopySign(side, dy);
                }
                points[1] = new SD.PointF(points[0].X + dx, points[0].Y + dy);
                points[2] = new SD.PointF(points[0].X + dx / 3, points[0].Y + dy / 3);
                points[3] = new SD.PointF(points[1].X - dx / 3, points[1].Y - dy / 3);
            }
            else if (current.Handle >= 0 && current.IsLine)
            {
                points[current.Handle] = at;
            }
            else if (current.Handle == 4 && current.HasTailHandle)
            {
                // A click or a release without movement must not change a legacy balloon.
                if (at != current.Last)
                {
                    var tip = current.TailHandle;
                    current.SetTail(new SD.PointF(
                        Math.Clamp(tip.X + at.X - current.Last.X, 0, Math.Max(0, doc.W - 1)),
                        Math.Clamp(tip.Y + at.Y - current.Last.Y, 0, Math.Max(0, doc.H - 1))));
                }
            }
            else if (current.Handle >= 0)
            {
                var anchor = current.ResizeAnchor;
                float dx = at.X - anchor.X, dy = at.Y - anchor.Y;
                var size = current.ResizeSize;
                if (modifiers.HasFlag(KeyModifiers.Shift) && size.Width > 0 && size.Height > 0)
                {
                    float scale = Math.Max(Math.Abs(dx) / size.Width, Math.Abs(dy) / size.Height);
                    dx = MathF.CopySign(scale * size.Width, dx);
                    dy = MathF.CopySign(scale * size.Height, dy);
                }
                points[0] = anchor;
                points[1] = new SD.PointF(anchor.X + MathF.CopySign(Math.Max(1, Math.Abs(dx)), dx),
                    anchor.Y + MathF.CopySign(Math.Max(1, Math.Abs(dy)), dy));
            }
            else
            {
                for (int index = 0; index < points.Length; index++)
                    points[index] = new SD.PointF(points[index].X + at.X - current.Last.X, points[index].Y + at.Y - current.Last.Y);
            }
            current.Last = at;
            RefreshShapePreview();
        }

        private void ReleaseShape()
        {
            if (shapeDraft == null) return;
            StopQuickShapeHold();
            shapeDraft.Pointer = null;
            shapeDraft.Initial = false;
            shapeDraft.TraceQuickShape = false;
            shapeDraft.AwaitQuickShapeRelease = false;
        }

        private void DrawShape(SD.Graphics graphics, PendingShape current)
        {
            graphics.SmoothingMode = this.FindControl<ToggleButton>("BrushAntialias").IsChecked == true
                ? SD2D.SmoothingMode.AntiAlias : SD2D.SmoothingMode.None;
            graphics.PixelOffsetMode = SD2D.PixelOffsetMode.Half;
            var dash = (SD2D.DashStyle)this.FindControl<ComboBox>("LineStyle").SelectedIndex;
            // Skia applies the stroke cap to all dashes, so use the WinForms flat dash cap here.
            var cap = dash == SD2D.DashStyle.Solid ? SD2D.LineCap.Round : SD2D.LineCap.Flat;
            var first = current.Reverse ? secondary : primary;
            var second = current.Reverse ? primary : secondary;
            using var pen = new SD.Pen(first, (float)brushSize)
            {
                DashStyle = dash, LineJoin = SD2D.LineJoin.Round, StartCap = cap, EndCap = cap,
            };
            var points = current.Points;
            if (current.IsLine)
            {
                if (!current.QuickShape && IsCurve) graphics.DrawBezier(pen, points[0], points[2], points[3], points[1]);
                else graphics.DrawLine(pen, points[0], points[1]);
                return;
            }

            int fill = this.FindControl<ComboBox>("ShapeFill").SelectedIndex;
            OriginalShapeGeometry.DrawNonLine(graphics, pen, first, second, fill, ShapeKind(current.Tool),
                current.Bounds, current.FreeformPoints, current.OriginalFreeformBounds, current.CustomTail);
        }

        private void RefreshShapePreview()
        {
            var current = shapeDraft;
            if (current == null) return;
            if (!current.HasContent) view.ClearEditFrame();
            if (current.IsLine) view.SetLineGuide(current.Points, IsCurve);
            else view.SetShapeGuide(current.Bounds, current.HasTailHandle && current.HasContent ? current.TailHandle : null);
            if (!current.HasContent || !current.Layer.Visible || current.Layer.Opacity <= 0) return;
            if (current.Preview == null)
            {
                if (!view.TryEditPreviewViewport(out var bounds, out var size)) return;
                current.Preview = new ShapePreview(doc, bounds, size);
            }

            var preview = current.Preview;

            // An editable shape that will land on a dedicated layer must preview above the
            // active layer, exactly like ShapeCanvasEdit.CompositeOnNewLayer in WinForms.
            if (current.Vector && !current.Existing)
            {
                using var overlay = Px.Make(preview.Size.Width, preview.Size.Height);
                using (var graphics = SD.Graphics.FromImage(overlay))
                {
                    using var mapping = ApplyPreviewTransform(graphics, preview);
                    DrawShape(graphics, current);
                }
                int index = preview.ActiveIndex + 1;
                preview.Layers.Insert(index, new Layer(overlay, ToolNames[(int)current.Tool]));
                try
                {
                    using var frame = Document.Compose(preview.Layers, preview.Size.Width, preview.Size.Height);
                    view.SetEditFrame(frame, preview.Bounds);
                }
                finally { preview.Layers.RemoveAt(index); }
                return;
            }

            var active = preview.Layers[preview.ActiveIndex];
            // Reopened vector layers replace their pixels; raster shapes paint over the source.
            using var painted = current.Vector ? Px.Make(preview.Size.Width, preview.Size.Height) : Px.Clone(active.Bmp);
            using (var graphics = SD.Graphics.FromImage(painted))
            {
                using var mapping = ApplyPreviewTransform(graphics, preview);
                DrawShape(graphics, current);
            }
            if (preview.Mask != null && !current.Vector)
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

        private static SD2D.Matrix ApplyPreviewTransform(SD.Graphics graphics, ShapePreview preview)
        {
            float sx = (float)preview.Size.Width / preview.Bounds.Width;
            float sy = (float)preview.Size.Height / preview.Bounds.Height;
            var mapping = new SD2D.Matrix(sx, 0, 0, sy, -preview.Bounds.X * sx, -preview.Bounds.Y * sy);
            graphics.Transform = mapping;
            return mapping;
        }

        private void FinishShape()
        {
            var current = shapeDraft;
            if (current == null) return;
            CancelShape();
            if (doc != current.Document || doc.Active != current.Layer || !current.HasContent) return;
            if (current.Vector)
            {
                CommitVectorShape(current);
                return;
            }
            var before = doc.HasSel ? Px.Get(current.Layer.Bmp) : null;
            using (var graphics = SD.Graphics.FromImage(current.Layer.Bmp)) DrawShape(graphics, current);
            if (before != null) doc.ClipRestore(before, new SD.Rectangle(0, 0, doc.W, doc.H));
            doc.Commit(ToolNames[(int)current.Tool]);
        }

        private void CancelShape()
        {
            var current = shapeDraft;
            if (current == null) return;
            StopQuickShapeHold();
            shapeDraft = null;
            current.Preview?.Dispose();
            view.ClearEditFrame();
            SyncCanvasEditActions();
            if (current.Pointer?.Captured == view) current.Pointer.Capture(null);
        }

        private void OnShapeOptionChanged(object sender, SelectionChangedEventArgs e) => RefreshShapePreview();
    }
}
