// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private long? maskEditLayer;
        private MaskStroke maskStroke;
        private bool EditingLayerMask => doc != null && doc.Active.EditIdentity == maskEditLayer && doc.Active.HasEnabledRasterMask;

        private sealed class MaskStroke
        {
            public Document Document;
            public Layer Layer;
            public IPointer Pointer;
            public PointerUpdateKind ReleaseButton;
            public byte[] Original, Pixels;
            public SD.PointF Last;
            public byte Target;
            public double Radius, Opacity;
            public float LastPressure = 1;
            public bool Antialias, Changed;
        }

        private void InitializeLayerMasks()
        {
            view.AddHandler(PointerPressedEvent, OnMaskPointerPressed, RoutingStrategies.Tunnel);
            view.AddHandler(PointerMovedEvent, OnMaskPointerMoved, RoutingStrategies.Tunnel);
            view.AddHandler(PointerReleasedEvent, OnMaskPointerReleased, RoutingStrategies.Tunnel);
            view.PointerCaptureLost += (_, e) =>
            {
                if (maskStroke?.Pointer == e.Pointer) EndMaskStroke(false);
            };
            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Escape || maskStroke == null) return;
                EndMaskStroke(false);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
        }

        private void SyncLayerMaskMenu()
        {
            if (!EditingLayerMask)
                maskEditLayer = null;
            bool present = doc?.Active.RasterMask != null;
            this.FindControl<MenuItem>("AddLayerMaskMenu").IsEnabled = doc != null && !present;
            this.FindControl<MenuItem>("EditLayerMaskMenu").IsEnabled = doc?.Active.HasEnabledRasterMask == true;
            this.FindControl<MenuItem>("EditLayerMaskMenu").IsChecked = EditingLayerMask;
            this.FindControl<MenuItem>("EnableLayerMaskMenu").IsEnabled = present;
            this.FindControl<MenuItem>("EnableLayerMaskMenu").IsChecked = present && doc.Active.RasterMaskEnabled;
            this.FindControl<MenuItem>("RemoveLayerMaskMenu").IsEnabled = present;
        }

        private void OnAddLayerMask(object sender, RoutedEventArgs e)
        {
            if (doc == null || doc.Active.RasterMask != null) return;
            FinishCanvasDraft();
            if (doc == null || doc.Active.RasterMask != null) return;
            var layer = doc.Active;
            var mask = new byte[checked(doc.W * doc.H)];
            if (doc.Mask is { } selection) selection.CopyTo(mask, 0);
            else Array.Fill(mask, (byte)255);
            layer.RasterMask = mask;
            layer.RasterMaskEnabled = true;
            maskEditLayer = layer.EditIdentity;
            SelectTool((int)PaintTool.Brush);
            doc.Commit("Add Layer Mask", pixels: false);
        }

        private void OnToggleEditLayerMask(object sender, RoutedEventArgs e)
        {
            if (doc?.Active.HasEnabledRasterMask != true) return;
            if (EditingLayerMask)
            {
                EndMaskStroke(true);
                maskEditLayer = null;
            }
            else
            {
                FinishCanvasDraft();
                if (doc?.Active.HasEnabledRasterMask != true) return;
                maskEditLayer = doc.Active.EditIdentity;
                if (tool is not (PaintTool.Brush or PaintTool.Pencil or PaintTool.Eraser))
                    SelectTool((int)PaintTool.Brush);
            }
            UpdateStatus();
        }

        private void OnToggleLayerMaskEnabled(object sender, RoutedEventArgs e)
        {
            if (doc?.Active.RasterMask == null) return;
            EndMaskStroke(false);
            doc.Active.RasterMaskEnabled = !doc.Active.RasterMaskEnabled;
            doc.Commit(doc.Active.RasterMaskEnabled ? "Enable Layer Mask" : "Disable Layer Mask", pixels: false);
        }

        private void OnRemoveLayerMask(object sender, RoutedEventArgs e)
        {
            if (doc?.Active.RasterMask == null) return;
            EndMaskStroke(false);
            doc.Active.RasterMask = null;
            doc.Active.RasterMaskEnabled = true;
            doc.Commit("Remove Layer Mask", pixels: false);
        }

        private void OnMaskPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!EditingLayerMask || tool is not (PaintTool.Brush or PaintTool.Pencil or PaintTool.Eraser) || HasCanvasDraft) return;
            var properties = e.GetCurrentPoint(view).Properties;
            if (properties.IsMiddleButtonPressed || spaceDown) return;
            bool right = properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
            if (!right && properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
            if (view.ToImage(e.GetPosition(view)) is not { } point) return;
            e.Handled = true;
            if (maskStroke != null) return;
            var layer = doc.Active;
            byte[] original = layer.RasterMask;
            var swatch = right ? secondary : primary;
            byte target = tool == PaintTool.Eraser ? (byte)0
                : (byte)((54 * swatch.R + 183 * swatch.G + 19 * swatch.B + 128) >> 8);
            var stroke = new MaskStroke
            {
                Document = doc, Layer = layer, Pointer = e.Pointer, Last = point,
                ReleaseButton = right ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased,
                Original = original, Pixels = (byte[])original.Clone(), Target = target,
                Radius = tool == PaintTool.Pencil ? .5 : Math.Max(.5, brushSize / 2),
                Opacity = tool == PaintTool.Eraser ? 1 : opacity * swatch.A / 255,
                Antialias = tool != PaintTool.Pencil &&
                    this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true
            };
            layer.RasterMask = stroke.Pixels;
            maskStroke = stroke;
            view.Focus();
            e.Pointer.Capture(view);
            RefreshMaskRegion(PaintMaskSegment(stroke, point, properties));
        }

        private void OnMaskPointerMoved(object sender, PointerEventArgs e)
        {
            if (maskStroke is not { } stroke || stroke.Pointer != e.Pointer) return;
            e.Handled = true;
            if (!ReferenceEquals(doc, stroke.Document) || !ReferenceEquals(doc.Active, stroke.Layer))
            {
                EndMaskStroke(false);
                return;
            }
            var position = e.GetPosition(view);
            UpdateCursorStatus(position);
            if (stroke.Pointer.Type != PointerType.Pen)
            {
                RefreshMaskRegion(PaintMaskSegment(stroke, view.ToImageUnclamped(position), e.GetCurrentPoint(view).Properties));
                return;
            }

            // The last intermediate point is the current point: replay once, in order.
            // Painting only the endpoint cuts corners and discards short pressure changes.
            var dirty = SD.Rectangle.Empty;
            foreach (var sample in e.GetIntermediatePoints(view))
            {
                var region = PaintMaskSegment(stroke, view.ToImageUnclamped(sample.Position), sample.Properties);
                if (!region.IsEmpty) dirty = dirty.IsEmpty ? region : SD.Rectangle.Union(dirty, region);
            }
            RefreshMaskRegion(dirty);
        }

        private void OnMaskPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (maskStroke is not { } stroke || stroke.Pointer != e.Pointer) return;
            var properties = e.GetCurrentPoint(view).Properties;
            if (properties.PointerUpdateKind != stroke.ReleaseButton) return;
            e.Handled = true;
            var point = view.ToImageUnclamped(e.GetPosition(view));
            if (point != stroke.Last) RefreshMaskRegion(PaintMaskSegment(stroke, point, properties, releasing: true));
            EndMaskStroke(true);
        }

        private SD.Rectangle PaintMaskSegment(MaskStroke stroke, SD.PointF point, PointerPointProperties properties, bool releasing = false)
        {
            if (doc != stroke.Document || doc.Active != stroke.Layer || !float.IsFinite(point.X) || !float.IsFinite(point.Y)) return SD.Rectangle.Empty;
            double radius = stroke.Radius, strength = stroke.Opacity;
            if (penPressureSettings.Enabled && stroke.Pointer.Type == PointerType.Pen)
            {
                if (!releasing) stroke.LastPressure = properties.Pressure;
                double pressure = penPressureSettings.Map(stroke.LastPressure);
                if (penPressureSettings.Size) radius *= pressure;
                if (penPressureSettings.Opacity) strength *= pressure;
            }
            var from = stroke.Last;
            stroke.Last = point;
            if (radius <= 0 || strength <= 0) return SD.Rectangle.Empty;
            if (tool == PaintTool.Pencil)
            {
                from = new SD.PointF((float)Math.Floor(from.X) + .5f, (float)Math.Floor(from.Y) + .5f);
                point = new SD.PointF((float)Math.Floor(point.X) + .5f, (float)Math.Floor(point.Y) + .5f);
            }
            int w = doc.W, h = doc.H;
            int minY = (int)Math.Clamp(Math.Floor(Math.Min(from.Y, point.Y) - radius - 1), 0, h);
            int maxY = (int)Math.Clamp(Math.Ceiling(Math.Max(from.Y, point.Y) + radius + 1), 0, h);
            double dx = point.X - from.X, dy = point.Y - from.Y, lengthSquared = dx * dx + dy * dy;
            int changedLeft = w, changedRight = -1, changedTop = h, changedBottom = -1;
            for (int y = minY; y < maxY; y++)
            {
                // Bound each scanline to the capsule instead of walking its entire bounding box:
                // long diagonal strokes should scale with line length × width, not canvas area.
                double t0 = 0, t1 = 1;
                if (dy != 0)
                {
                    double a = (y + .5 - from.Y - radius - .5) / dy;
                    double b = (y + .5 - from.Y + radius + .5) / dy;
                    t0 = Math.Clamp(Math.Min(a, b), 0, 1);
                    t1 = Math.Clamp(Math.Max(a, b), 0, 1);
                }
                double x0 = from.X + t0 * dx, x1 = from.X + t1 * dx;
                int minX = (int)Math.Clamp(Math.Floor(Math.Min(x0, x1) - radius - 1), 0, w);
                int maxX = (int)Math.Clamp(Math.Ceiling(Math.Max(x0, x1) + radius + 1), 0, w);
                for (int x = minX; x < maxX; x++)
                {
                    double vx = x + .5 - from.X, vy = y + .5 - from.Y;
                    double progress = lengthSquared > 0 ? Math.Clamp((vx * dx + vy * dy) / lengthSquared, 0, 1) : 0;
                    double vx2 = vx - dx * progress, vy2 = vy - dy * progress;
                    double distanceSquared = vx2 * vx2 + vy2 * vy2;
                    double coverage = stroke.Antialias
                        ? Math.Clamp(radius + .5 - Math.Sqrt(distanceSquared), 0, 1)
                        : distanceSquared <= radius * radius ? 1 : 0;
                    if (coverage <= 0) continue;
                    int i = y * w + x;
                    if (doc.Mask is { } selection) coverage *= selection[i] / 255d;
                    byte before = stroke.Pixels[i];
                    byte after = (byte)Math.Round(before + (stroke.Target - before) * coverage * strength);
                    if (after == before) continue;
                    stroke.Pixels[i] = after;
                    changedLeft = Math.Min(changedLeft, x);
                    changedRight = Math.Max(changedRight, x);
                    changedTop = Math.Min(changedTop, y);
                    changedBottom = Math.Max(changedBottom, y);
                }
            }
            if (changedRight < changedLeft) return SD.Rectangle.Empty;
            stroke.Changed = true;
            return SD.Rectangle.FromLTRB(changedLeft, changedTop, changedRight + 1, changedBottom + 1);
        }

        private void RefreshMaskRegion(SD.Rectangle region)
        {
            if (region.IsEmpty) return;
            doc.InvalidateComposite(region);
            view.RefreshFromDocument();
        }

        private void EndMaskStroke(bool commit)
        {
            var stroke = maskStroke;
            if (stroke == null) return;
            maskStroke = null;
            if (stroke.Pointer.Captured == view) stroke.Pointer.Capture(null);
            if (stroke.Layer.RasterMask != stroke.Pixels) return;
            if (stroke.Changed && commit && stroke.Document == doc && stroke.Layer == doc.Active)
                doc.Commit("Paint Layer Mask", pixels: false);
            else
            {
                stroke.Layer.RasterMask = stroke.Original;
                stroke.Document.InvalidateComposite();
                if (stroke.Document == doc) view.Refresh();
            }
        }
    }
}
