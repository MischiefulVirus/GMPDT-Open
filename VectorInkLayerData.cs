// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PaintClone
{
    // The centerlines are canonical; the regular bitmap is a compatible rendering for other ORA readers.
    internal readonly record struct InkNode(float X, float Y)
    {
        internal PointF ToPoint() => new(X, Y);
        internal bool IsValid => float.IsFinite(X) && float.IsFinite(Y) &&
            Math.Abs(X) <= 1_000_000 && Math.Abs(Y) <= 1_000_000;
    }

    internal sealed record VectorInkStroke(int Color, float Width, bool Antialias, InkNode[] Points)
    {
        internal const float MinimumWidth = .25f, MaximumWidth = 500;
        internal const int MaxStrokePoints = 4096;

        internal bool IsValid => float.IsFinite(Width) && Width is >= MinimumWidth and <= MaximumWidth &&
            Points is { Length: >= 1 and <= MaxStrokePoints } && Array.TrueForAll(Points, p => p.IsValid);
    }

    internal sealed record VectorInkLayerData(int Version, VectorInkStroke[] Strokes)
    {
        internal const int MaxStrokes = 512, MaxLayerPoints = 10_000;
        internal static VectorInkLayerData Empty { get; } = new(1, Array.Empty<VectorInkStroke>());

        internal bool IsValid()
        {
            if (Version != 1 || Strokes == null || Strokes.Length > MaxStrokes) return false;
            int points = 0;
            foreach (var stroke in Strokes)
            {
                if (stroke == null || !stroke.IsValid) return false;
                points += stroke.Points.Length;
                if (points > MaxLayerPoints) return false;
            }
            return true;
        }

        internal VectorInkLayerData Add(VectorInkStroke stroke)
        {
            var result = this with { Strokes = [..Strokes, stroke] };
            return result.IsValid() ? result : null;
        }

        internal VectorInkLayerData SetWidth(int index, float width)
        {
            if ((uint)index >= (uint)Strokes.Length || !float.IsFinite(width) ||
                width < VectorInkStroke.MinimumWidth || width > VectorInkStroke.MaximumWidth ||
                Strokes[index].Width == width) return null;
            var updated = (VectorInkStroke[])Strokes.Clone();
            updated[index] = updated[index] with { Width = width };
            return this with { Strokes = updated };
        }

        internal VectorInkLayerData Offset(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return this;
            var result = this with
            {
                Strokes = Strokes.Select(stroke => stroke with
                {
                    Points = Array.ConvertAll(stroke.Points, point => new InkNode(point.X + dx, point.Y + dy)),
                }).ToArray(),
            };
            return result.IsValid() ? result : null;
        }

        internal Bitmap Render(int width, int height)
        {
            var result = Px.Make(width, height);
            try
            {
                using var graphics = Graphics.FromImage(result);
                foreach (var stroke in Strokes)
                {
                    var color = Color.FromArgb(stroke.Color);
                    graphics.SmoothingMode = stroke.Antialias ? SmoothingMode.AntiAlias : SmoothingMode.None;
                    float radius = stroke.Width / 2;
                    if (stroke.Points.Length == 1)
                    {
                        using var brush = new SolidBrush(color);
                        var point = stroke.Points[0];
                        graphics.FillEllipse(brush, point.X - radius, point.Y - radius, stroke.Width, stroke.Width);
                        continue;
                    }
                    using var pen = new Pen(color, stroke.Width)
                    {
                        LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round,
                    };
                    graphics.DrawLines(pen, Array.ConvertAll(stroke.Points, point => point.ToPoint()));
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        internal (int Index, double At)? Hit(InkNode click, double extraTolerance)
        {
            double closest = double.PositiveInfinity;
            (int Index, double At)? hit = null;
            // Prefer the topmost line on a tie.
            for (int index = Strokes.Length - 1; index >= 0; index--)
            {
                var stroke = Strokes[index];
                var points = stroke.Points;
                double radius = Math.Max(0, extraTolerance) + stroke.Width / 2;
                double limit = radius * radius;
                for (int segment = 0; segment < Math.Max(1, points.Length - 1); segment++)
                {
                    var from = points[segment]; var to = points[Math.Min(segment + 1, points.Length - 1)];
                    double dx = to.X - from.X, dy = to.Y - from.Y;
                    double lengthSquared = dx * dx + dy * dy;
                    double progress = lengthSquared <= 1e-12 ? 0 :
                        Math.Clamp(((click.X - from.X) * dx + (click.Y - from.Y) * dy) / lengthSquared, 0, 1);
                    double x = click.X - (from.X + progress * dx);
                    double y = click.Y - (from.Y + progress * dy);
                    double squared = x * x + y * y;
                    if (squared <= limit && squared < closest)
                    {
                        closest = squared;
                        hit = (index, segment + progress);
                    }
                }
            }
            return hit;
        }

        internal VectorInkLayerData EraseToIntersections(int index, double at)
        {
            if ((uint)index >= (uint)Strokes.Length || !double.IsFinite(at)) return null;
            var stroke = Strokes[index];
            var points = stroke.Points;
            double left = 0, right = points.Length - 1;
            if (at < left || at > right) return null;

            // Parameter is segment index plus its fractional position, not x/y or the stroke's length.
            // Only same-layer, distinct centerlines are intersections. Collinear overlaps are not cuts.
            for (int segment = 0; segment + 1 < points.Length; segment++)
            {
                var a = points[segment]; var b = points[segment + 1];
                foreach (var crossing in Strokes)
                {
                    if (ReferenceEquals(crossing, stroke)) continue;
                    var other = crossing.Points;
                    for (int j = 1; j < other.Length; j++)
                    {
                        if (!TryCross(a, b, other[j - 1], other[j], out double t)) continue;
                        double cut = segment + t;
                        // A click directly on a crossing belongs to the following span.
                        const double epsilon = 1e-6;
                        if (cut <= epsilon || cut >= points.Length - 1 - epsilon) continue;
                        if (cut <= at + epsilon) left = Math.Max(left, cut);
                        else right = Math.Min(right, cut);
                    }
                }
            }

            var result = new List<VectorInkStroke>(Strokes.Length + 1);
            for (int i = 0; i < Strokes.Length; i++)
            {
                if (i != index) { result.Add(Strokes[i]); continue; }
                if (left > 1e-6) result.Add(stroke with { Points = Slice(points, 0, left) });
                if (right < points.Length - 1 - 1e-6)
                    result.Add(stroke with { Points = Slice(points, right, points.Length - 1) });
            }
            var erased = this with { Strokes = result.ToArray() };
            return erased.IsValid() ? erased : null;
        }

        private static InkNode[] Slice(InkNode[] points, double from, double to)
        {
            var result = new List<InkNode> { At(from) };
            for (int i = (int)Math.Floor(from) + 1; i < to; i++) result.Add(points[i]);
            var end = At(to);
            if (result[^1] != end) result.Add(end);
            return result.ToArray();

            InkNode At(double value)
            {
                int segment = (int)Math.Floor(value);
                if (segment >= points.Length - 1) return points[^1];
                var a = points[segment]; var b = points[segment + 1]; double t = value - segment;
                return new((float)(a.X + (b.X - a.X) * t), (float)(a.Y + (b.Y - a.Y) * t));
            }
        }

        private static bool TryCross(InkNode a, InkNode b, InkNode c, InkNode d, out double t)
        {
            t = 0;
            if (Math.Max(a.X, b.X) < Math.Min(c.X, d.X) || Math.Max(c.X, d.X) < Math.Min(a.X, b.X) ||
                Math.Max(a.Y, b.Y) < Math.Min(c.Y, d.Y) || Math.Max(c.Y, d.Y) < Math.Min(a.Y, b.Y)) return false;
            double rx = (double)b.X - a.X, ry = (double)b.Y - a.Y;
            double sx = (double)d.X - c.X, sy = (double)d.Y - c.Y;
            double determinant = rx * sy - ry * sx;
            if (Math.Abs(determinant) < 1e-8) return false;
            double qx = (double)c.X - a.X, qy = (double)c.Y - a.Y;
            double alongFirst = (qx * sy - qy * sx) / determinant;
            double alongSecond = (qx * ry - qy * rx) / determinant;
            if (alongFirst < 0 || alongFirst > 1 || alongSecond < 0 || alongSecond > 1) return false;
            t = alongFirst;
            return true;
        }
    }
}
