// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;

namespace PaintClone;

internal enum CanvasGuideKind { Horizontal, Vertical, VanishingPoint }
internal enum CanvasRulerUnit { Pixels, Centimeters, Inches }

internal readonly record struct CanvasGuide(CanvasGuideKind Kind, PointF Position);

internal sealed class CanvasDrawingGuides
{
    internal const int MaxGuides = 64;
    internal const int MaxVanishingPoints = 3;
    internal List<CanvasGuide> Items { get; } = new();
    internal BezierSnapGuide? Curve { get; set; }
    internal PerspectiveBoxGuide? Box { get; set; }
    internal PerspectiveScene? Scene { get; set; }
    internal bool Visible { get; set; } = true;
    internal bool Snap { get; set; } = true;
    internal bool ShowScale { get; set; }
    internal CanvasRulerUnit Unit { get; set; }
    internal double Dpi { get; set; } = 96;

    internal bool Add(CanvasGuideKind kind, PointF point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || Items.Count >= MaxGuides)
            return false;

        if (kind == CanvasGuideKind.Horizontal) point.X = 0;
        if (kind == CanvasGuideKind.Vertical) point.Y = 0;
        if (kind == CanvasGuideKind.VanishingPoint &&
            Items.FindAll(item => item.Kind == CanvasGuideKind.VanishingPoint).Count >= MaxVanishingPoints)
            return false;

        var guide = new CanvasGuide(kind, point);
        if (Items.Contains(guide)) return false;
        Items.Add(guide);
        return true;
    }

    internal CanvasGuideProjection? Begin(PointF down, double zoom, int width = 0, int height = 0)
    {
        if (!Snap || !Visible || (Items.Count == 0 && Curve == null && Box == null && Scene == null) || !double.IsFinite(zoom) || zoom <= 0) return null;

        CanvasGuide? closest = null;
        var distance = 8 / zoom;
        var vanishingPoints = new List<PointF>(MaxVanishingPoints);
        foreach (var guide in Items)
        {
            if (guide.Kind == CanvasGuideKind.VanishingPoint)
            {
                vanishingPoints.Add(guide.Position);
                continue;
            }

            float gap = guide.Kind == CanvasGuideKind.Horizontal
                ? MathF.Abs(down.Y - guide.Position.Y)
                : MathF.Abs(down.X - guide.Position.X);
            if (gap > distance || (closest.HasValue && gap == distance)) continue;
            distance = gap;
            closest = guide;
        }

        if (Curve is { IsUsable: true } curve)
        {
            var projection = curve.CreateProjection(zoom);
            double gapSquared = projection.DistanceSquared(down);
            if (gapSquared <= distance * distance && (!closest.HasValue || gapSquared < distance * distance))
                return new CanvasGuideProjection(down, null, Array.Empty<PointF>(), 0, projection);
        }

        if (!closest.HasValue && Scene is { } scene)
        {
            ProjectedSceneObject? selected = null;
            double nearest = distance * distance;
            foreach (var candidate in scene.Project(width, height))
            {
                double gap = candidate.DistanceSquared(down);
                if (gap > nearest || (selected != null && gap == nearest)) continue;
                selected = candidate;
                nearest = gap;
            }
            if (selected != null)
                return new CanvasGuideProjection(down, null, Array.Empty<PointF>(), (float)(3 / zoom), axes: selected.Axes);
        }

        var box = !closest.HasValue ? Box?.Project() : null;
        if (box?.IsNear(down, distance) != true) box = null;
        if (closest.HasValue || vanishingPoints.Count > 0 || box != null)
            return new CanvasGuideProjection(down, closest, vanishingPoints, (float)(3 / zoom), axes: box?.Axes);
        return null;
    }
}

// A stroke stays on the guide chosen at its start so passing near another guide
// cannot kink the line. Perspective commits to the closest direction only once.
internal sealed class CanvasGuideProjection(
    PointF origin, CanvasGuide? line, IReadOnlyList<PointF> vanishingPoints, float directionThreshold,
    BezierStrokeProjection? curve = null, IReadOnlyList<PerspectiveBoxAxis>? axes = null)
{
    private PointF? direction;

    internal bool TraceCurve(PointF point, Action<PointF> emit)
    {
        if (curve == null) return false;
        curve.Trace(point, emit);
        return true;
    }

    internal PointF Map(PointF point)
    {
        if (curve != null) return curve.Map(point);
        if (line is { } guide)
            return guide.Kind == CanvasGuideKind.Horizontal
                ? new PointF(point.X, guide.Position.Y)
                : new PointF(guide.Position.X, point.Y);

        float dx = point.X - origin.X, dy = point.Y - origin.Y;
        if (!direction.HasValue)
        {
            if (dx * dx + dy * dy < directionThreshold * directionThreshold) return origin;

            float best = -1;
            if (axes != null)
            {
                foreach (var axis in axes)
                {
                    var candidate = axis.DirectionAt(origin);
                    if (candidate == System.Numerics.Vector2.Zero) continue;
                    float score = MathF.Abs(dx * candidate.X + dy * candidate.Y);
                    if (score <= best) continue;
                    best = score;
                    direction = new PointF(candidate.X, candidate.Y);
                }
            }
            foreach (var vanishingPoint in vanishingPoints)
            {
                float vx = vanishingPoint.X - origin.X, vy = vanishingPoint.Y - origin.Y;
                float length = MathF.Sqrt(vx * vx + vy * vy);
                if (length < .01f) continue;
                vx /= length;
                vy /= length;
                float score = MathF.Abs(dx * vx + dy * vy);
                if (score <= best) continue;
                direction = new PointF(vx, vy);
                best = score;
            }
        }

        if (direction is not { } unit) return point;
        float advance = dx * unit.X + dy * unit.Y;
        return new PointF(origin.X + advance * unit.X, origin.Y + advance * unit.Y);
    }
}
