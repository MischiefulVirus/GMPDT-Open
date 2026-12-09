// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;

namespace PaintClone;

internal readonly record struct BezierSnapGuide(PointF Start, PointF Control1, PointF Control2, PointF End)
{
    internal PointF this[int index] => index switch
    {
        0 => Start, 1 => Control1, 2 => Control2, 3 => End,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    internal BezierSnapGuide WithPoint(int index, PointF value) => index switch
    {
        0 => this with { Start = value }, 1 => this with { Control1 = value },
        2 => this with { Control2 = value }, 3 => this with { End = value },
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    internal bool IsUsable => IsFinite(Start) && IsFinite(Control1) && IsFinite(Control2) && IsFinite(End) &&
        (Start != Control1 || Start != Control2 || Start != End);

    internal BezierStrokeProjection CreateProjection(double zoom)
    {
        double tolerance = Math.Clamp(.28 / zoom, .002, 1);
        var path = new List<PointF>(32) { Start };
        Flatten(this, 0);
        return new BezierStrokeProjection(path.ToArray());

        void Flatten(BezierSnapGuide curve, int depth)
        {
            // Use distance to the finite chord so collinear curves that double back
            // retain their turns. The depth limit bounds work at extreme zoom.
            double toleranceSquared = tolerance * tolerance;
            if (depth >= 10 ||
                (BezierStrokeProjection.ProjectOntoSegment(curve.Start, curve.End, curve.Control1).Distance <= toleranceSquared &&
                 BezierStrokeProjection.ProjectOntoSegment(curve.Start, curve.End, curve.Control2).Distance <= toleranceSquared))
            {
                if (path[^1] != curve.End) path.Add(curve.End);
                return;
            }
            PointF a = Midpoint(curve.Start, curve.Control1), b = Midpoint(curve.Control1, curve.Control2),
                c = Midpoint(curve.Control2, curve.End);
            PointF d = Midpoint(a, b), e = Midpoint(b, c), middle = Midpoint(d, e);
            Flatten(new BezierSnapGuide(curve.Start, a, d, middle), depth + 1);
            Flatten(new BezierSnapGuide(middle, e, c, curve.End), depth + 1);
        }
    }

    private static PointF Midpoint(PointF a, PointF b) => new(a.X * .5f + b.X * .5f, a.Y * .5f + b.Y * .5f);
    private static bool IsFinite(PointF p) => float.IsFinite(p.X) && float.IsFinite(p.Y);
}

internal sealed class BezierStrokeProjection(PointF[] path)
{
    private double? previous;

    internal double DistanceSquared(PointF pointer) => Project(pointer, null).Distance;

    internal PointF Map(PointF pointer)
    {
        if (path.Length < 2) return path[0];
        return Project(pointer, previous).Point;
    }

    // Follow the flattened curve between pointer samples instead of connecting the
    // two nearest points with a straight chord across the bend.
    internal void Trace(PointF pointer, Action<PointF> emit)
    {
        if (path.Length < 2) { emit(path[0]); return; }
        var location = Project(pointer, previous);
        if (previous is double from)
        {
            if (from < location.Parameter)
                for (int i = (int)Math.Floor(from) + 1; i < location.Parameter; i++) emit(path[i]);
            else if (from > location.Parameter)
                for (int i = (int)Math.Ceiling(from) - 1; i > location.Parameter; i--) emit(path[i]);
        }
        previous = location.Parameter;
        emit(location.Point);
    }

    private (double Parameter, double Distance, PointF Point) Project(PointF pointer, double? near)
    {
        double best = double.PositiveInfinity, parameter = 0;
        PointF point = path[0];
        for (int i = 0; i < path.Length - 1; i++)
        {
            var current = ProjectOntoSegment(path[i], path[i + 1], pointer);
            double candidate = i + current.Fraction;
            // Prefer the current branch where two parts cross at identical coordinates.
            if (current.Distance < best - 1e-7 ||
                (Math.Abs(current.Distance - best) <= 1e-7 && near.HasValue &&
                 Math.Abs(candidate - near.Value) < Math.Abs(parameter - near.Value)))
            {
                parameter = candidate;
                best = current.Distance;
                point = current.Point;
            }
        }
        return (parameter, best, point);
    }

    internal static (double Fraction, double Distance, PointF Point) ProjectOntoSegment(PointF a, PointF b, PointF pointer)
    {
        double dx = (double)b.X - a.X, dy = (double)b.Y - a.Y, length = dx * dx + dy * dy;
        double fraction = length <= 1e-16 ? 0
            : Math.Clamp((((double)pointer.X - a.X) * dx + ((double)pointer.Y - a.Y) * dy) / length, 0, 1);
        double x = a.X + fraction * dx, y = a.Y + fraction * dy;
        return (fraction, (pointer.X - x) * (pointer.X - x) + (pointer.Y - y) * (pointer.Y - y), new PointF((float)x, (float)y));
    }
}
