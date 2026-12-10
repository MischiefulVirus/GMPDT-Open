// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using SD = System.Drawing;

namespace PaintClone
{
    internal static class QuickShapeFit
    {
        internal readonly record struct Fit(PaintTool Tool, SD.PointF First, SD.PointF Last);

        internal static Fit? Recognize(IReadOnlyList<SD.PointF> points, SD.RectangleF bounds, double zoom)
        {
            if (points.Count < 2 || points.Count > 8192 || !double.IsFinite(zoom) || zoom <= 0)
                return null;

            var first = points[0];
            var last = points[^1];
            double dx = (double)last.X - first.X, dy = (double)last.Y - first.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length * zoom >= 18)
            {
                double tolerance = Math.Max(1.5 / zoom, length * .055);
                double pathLength = 0;
                bool straight = true;
                var previous = first;
                foreach (var p in points)
                {
                    double x = (double)p.X - first.X, y = (double)p.Y - first.Y;
                    double sx = (double)p.X - previous.X, sy = (double)p.Y - previous.Y;
                    pathLength += Math.Sqrt(sx * sx + sy * sy);
                    if (Math.Abs(x * dy - y * dx) > tolerance * length ||
                        x * dx + y * dy < -tolerance * length ||
                        x * dx + y * dy > (length + tolerance) * length ||
                        pathLength > length * 1.14 + 2 / zoom)
                    {
                        straight = false;
                        break;
                    }
                    previous = p;
                }
                if (straight) return new Fit(PaintTool.Line, first, last);
            }

            double rx = bounds.Width / 2d, ry = bounds.Height / 2d;
            double diagonal = 2 * Math.Sqrt(rx * rx + ry * ry);
            if (points.Count < 8 || Math.Min(rx, ry) * zoom < 6 || length > diagonal * .19)
                return null;

            double cx = bounds.Left + rx, cy = bounds.Top + ry;
            double previousAngle = 0, firstAngle = 0, sweep = 0, travel = 0;
            double squaredError = 0;
            for (int i = 0; i < points.Count; i++)
            {
                double x = (points[i].X - cx) / rx, y = (points[i].Y - cy) / ry;
                double error = Math.Abs(Math.Sqrt(x * x + y * y) - 1);
                if (error > .28) return null;
                squaredError += error * error;
                double angle = Math.Atan2(y, x);
                if (i == 0) firstAngle = angle;
                else
                {
                    double delta = Math.IEEERemainder(angle - previousAngle, Math.Tau);
                    if (Math.Abs(delta) > 1.2) return null;
                    sweep += delta;
                    travel += Math.Abs(delta);
                }
                previousAngle = angle;
            }
            double close = Math.IEEERemainder(firstAngle - previousAngle, Math.Tau);
            sweep += close;
            travel += Math.Abs(close);
            if (Math.Abs(Math.Abs(sweep) - Math.Tau) > .25 || travel > Math.Tau * 1.28 ||
                squaredError / points.Count > .017)
                return null;
            return new Fit(PaintTool.Ellipse, bounds.Location, new SD.PointF(bounds.Right, bounds.Bottom));
        }
    }

    public sealed partial class MainWindow
    {
        private static readonly TimeSpan QuickShapePause = TimeSpan.FromMilliseconds(450);
        private DispatcherTimer quickShapeTimer;
        private Point quickShapeAnchor;

        private void BeginQuickShapeHold(PendingShape current, PointerPressedEventArgs e)
        {
            if (!current.Initial || !current.IsFreeform || current.Pointer.Type == PointerType.Touch ||
                this.FindControl<ToggleButton>("QuickShapeToggle")?.IsChecked != true) return;
            if (quickShapeTimer == null)
            {
                quickShapeTimer = new DispatcherTimer { Interval = QuickShapePause };
                quickShapeTimer.Tick += (_, _) => TrySnapQuickShapeOnHold();
            }
            // The timer starts on movement, so holding a stationary click never snaps.
            quickShapeAnchor = e.GetPosition(view);
            current.TraceQuickShape = true;
            if (current.Pointer.Type == PointerType.Pen) e.PreventGestureRecognition();
        }

        private void ObserveQuickShapeMove(PendingShape current, Point point)
        {
            if (!current.TraceQuickShape) return;
            var delta = point - quickShapeAnchor;
            if (delta.X * delta.X + delta.Y * delta.Y < 9) return;
            quickShapeAnchor = point;
            quickShapeTimer.Stop();
            quickShapeTimer.Start();
        }

        private void StopQuickShapeHold() => quickShapeTimer?.Stop();

        internal bool TrySnapQuickShapeOnHold()
        {
            StopQuickShapeHold();
            var rough = shapeDraft;
            if (rough is not { Initial: true, TraceQuickShape: true } || rough.Pointer?.Captured != view ||
                doc != rough.Document || doc.Active != rough.Layer ||
                this.FindControl<ToggleButton>("QuickShapeToggle")?.IsChecked != true ||
                QuickShapeFit.Recognize(rough.FreeformPoints, rough.OriginalFreeformBounds, view.Zoom) is not { } fit)
                return false;

            shapeDraft = new PendingShape(doc, fit.Tool, fit.First, rough.Reverse, rough.Vector, existing: false)
            {
                Initial = false,
                QuickShape = true,
                AwaitQuickShapeRelease = true,
                Pointer = rough.Pointer,
                ReleaseButton = rough.ReleaseButton,
                Preview = rough.Preview,
            };
            shapeDraft.Points[1] = fit.Last;
            // The rough freeform guide and the straight-line guide are separate overlays.
            if (fit.Tool == PaintTool.Line) view.ClearEditFrame();
            RefreshShapePreview();
            return true;
        }
    }
}