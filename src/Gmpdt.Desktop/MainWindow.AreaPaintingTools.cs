// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed class AreaPaintingGesture
        {
            public Document Document;
            public IPointer Pointer;
            public PaintTool Tool;
            public bool Right, Subtract;
            public SD.Color Color;
            public SD.PointF Last;
            public byte[] OriginalMask, PaintMask;
            public List<SD.PointF> Points;
        }

        private AreaPaintingGesture areaPainting;
        private bool IsAreaPaintingTool => tool is PaintTool.SelectionBrush or PaintTool.LassoFill or PaintTool.LassoEraser;
        private bool AreaPaintingAntialias => this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true;

        private void BeginAreaPainting(PointerPressedEventArgs e, SD.PointF at)
        {
            if (doc == null || areaPainting != null || !IsAreaPaintingTool) return;
            if (tool != PaintTool.SelectionBrush && doc.Active.Settings.Adjustment != null)
            {
                _ = Dialogs.Info(this, "Adjustment layer", "Choose a raster layer before painting, or edit the adjustment in the Layers menu.");
                return;
            }
            bool right = e.GetCurrentPoint(view).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
            var gesture = new AreaPaintingGesture
            {
                Document = doc,
                Pointer = e.Pointer,
                Tool = tool,
                Right = right,
                Subtract = right || e.KeyModifiers.HasFlag(KeyModifiers.Alt),
                Color = right ? secondary : primary,
                Last = at,
            };
            if (gesture.Tool == PaintTool.SelectionBrush)
            {
                gesture.OriginalMask = doc.Mask;
                gesture.PaintMask = doc.Mask == null ? new byte[doc.W * doc.H] : (byte[])doc.Mask.Clone();
            }
            else
                gesture.Points = new List<SD.PointF> { at };

            areaPainting = gesture;
            e.Pointer.Capture(view);
            if (gesture.Tool == PaintTool.SelectionBrush)
                DrawSelectionBrushSegment(gesture, at);
        }

        private bool MoveAreaPainting(PointerEventArgs e)
        {
            var gesture = areaPainting;
            if (gesture == null || gesture.Pointer != e.Pointer) return false;
            if (gesture.Document != doc || gesture.Tool != tool)
            {
                CancelAreaPainting();
                return true;
            }
            var point = e.GetCurrentPoint(view);
            if (gesture.Right ? !point.Properties.IsRightButtonPressed : !point.Properties.IsLeftButtonPressed)
                return true;

            var at = view.ToImageUnclamped(point.Position);
            if (gesture.Tool == PaintTool.SelectionBrush)
                DrawSelectionBrushSegment(gesture, at);
            else
            {
                gesture.Points.Add(at);
                view.AreaPaintingPath = gesture.Points.ToArray();
                view.InvalidateVisual();
            }
            return true;
        }

        private bool ReleaseAreaPainting(PointerReleasedEventArgs e)
        {
            var gesture = areaPainting;
            if (gesture == null || gesture.Pointer != e.Pointer) return false;
            var point = e.GetCurrentPoint(view);
            var release = gesture.Right ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased;
            if (point.Properties.PointerUpdateKind != release) return true;
            if (gesture.Document != doc || gesture.Tool != tool)
            {
                CancelAreaPainting();
                return true;
            }

            var at = view.ToImageUnclamped(point.Position);
            areaPainting = null;
            view.AreaPaintingPath = null;
            try
            {
                if (gesture.Tool == PaintTool.SelectionBrush)
                {
                    DrawSelectionBrushSegment(gesture, at);
                    if (Array.TrueForAll(gesture.PaintMask, amount => amount == 0))
                        gesture.Document.Mask = null;
                    gesture.Document.Commit("Selection Brush", pixels: false, selectionOnly: true);
                }
                else
                {
                    gesture.Points.Add(at);
                    if (gesture.Points.Count >= 3)
                    {
                        using var path = new SD2D.GraphicsPath();
                        path.AddPolygon(gesture.Points.ToArray());
                        var coverage = gesture.Document.MaskFromPath(path, AreaPaintingAntialias);
                        ApplyLassoPaintingCoverage(gesture.Document, coverage, gesture.Color, gesture.Tool == PaintTool.LassoEraser);
                    }
                }
            }
            finally
            {
                if (gesture.Pointer.Captured == view) gesture.Pointer.Capture(null);
                view.InvalidateVisual();
            }

            return true;
        }

        private void CancelAreaPainting(IPointer pointer = null)
        {
            var gesture = areaPainting;
            if (gesture == null || (pointer != null && pointer != gesture.Pointer)) return;
            areaPainting = null;
            if (gesture.Tool == PaintTool.SelectionBrush)
                gesture.Document.Mask = gesture.OriginalMask;
            view.AreaPaintingPath = null;
            if (gesture.Pointer.Captured == view) gesture.Pointer.Capture(null);
            view.InvalidateVisual();
        }

        private void DrawSelectionBrushSegment(AreaPaintingGesture gesture, SD.PointF to)
        {
            var from = gesture.Last;
            gesture.Last = to;
            bool antialias = AreaPaintingAntialias;
            float radius = (float)(brushSize / 2) + (antialias ? .5f : 0);
            var document = gesture.Document;
            float dx = to.X - from.X, dy = to.Y - from.Y, lengthSquared = dx * dx + dy * dy;
            var bounds = SD.Rectangle.Intersect(new SD.Rectangle(0, 0, document.W, document.H),
                SD.Rectangle.FromLTRB(
                    (int)MathF.Floor(Math.Min(from.X, to.X) - radius),
                    (int)MathF.Floor(Math.Min(from.Y, to.Y) - radius),
                    (int)MathF.Ceiling(Math.Max(from.X, to.X) + radius),
                    (int)MathF.Ceiling(Math.Max(from.Y, to.Y) + radius)));
            for (int y = bounds.Top; y < bounds.Bottom; y++)
            {
                for (int x = bounds.Left; x < bounds.Right; x++)
                {
                    float px = x + .5f - from.X, py = y + .5f - from.Y;
                    float t = lengthSquared == 0 ? 0 : Math.Clamp((px * dx + py * dy) / lengthSquared, 0, 1);
                    px -= dx * t;
                    py -= dy * t;
                    float coverage = radius - MathF.Sqrt(px * px + py * py);
                    if (coverage <= 0) continue;
                    int amount = antialias ? (int)(Math.Min(1, coverage) * 255) : 255;
                    int index = y * document.W + x;
                    byte previous = gesture.PaintMask[index];
                    gesture.PaintMask[index] = (byte)(gesture.Subtract ? Math.Min(previous, 255 - amount) : Math.Max(previous, amount));
                }
            }

            // The outline cache needs a new array identity, just as in the WinForms tool.
            document.Mask = (byte[])gesture.PaintMask.Clone();
            view.InvalidateVisual();
        }

        private static void ApplyLassoPaintingCoverage(Document document, byte[] coverage, SD.Color color, bool erase)
        {
            var layer = document.Active;
            if (layer.Settings.Adjustment != null) return;
            var pixels = Px.Get(layer.Bmp);
            var selection = document.Mask;
            int ink = color.ToArgb();
            for (int i = 0; i < pixels.Length; i++)
            {
                int amount = selection == null ? coverage[i] : (coverage[i] * selection[i] + 127) / 255;
                if (amount == 0) continue;
                int before = pixels[i];
                int after = erase
                    ? (before & 0xFFFFFF) | (((before >>> 24) * (255 - amount) / 255) << 24)
                    : Px.Over(before, (ink & 0xFFFFFF) | (((ink >>> 24) * amount / 255) << 24));
                pixels[i] = layer.Settings.AlphaLock ? Px.WithOriginalAlpha(before, after) : after;
            }

            Px.Set(layer.Bmp, pixels);
            document.Commit(erase ? "Lasso Eraser" : "Lasso Fill", preserveLayerAlpha: false);
        }

        private static readonly Pen AreaPaintingPathPen = new(Brushes.White, 1, DashStyle.Dash);

        internal static void RenderAreaPaintingPath(DocumentView canvas, DrawingContext context)
        {
            if (canvas.AreaPaintingPath is not { Length: > 1 } path) return;
            Point Screen(SD.PointF at) => new(canvas.PanX + at.X * canvas.Zoom, canvas.PanY + at.Y * canvas.Zoom);
            var geometry = new StreamGeometry();
            using (var writer = geometry.Open())
            {
                writer.BeginFigure(Screen(path[0]), isFilled: false);
                for (int i = 1; i < path.Length; i++)
                    writer.LineTo(Screen(path[i]));
                writer.EndFigure(isClosed: false);
            }
            context.DrawGeometry(null, AreaPaintingPathPen, geometry);
        }
    }
}
