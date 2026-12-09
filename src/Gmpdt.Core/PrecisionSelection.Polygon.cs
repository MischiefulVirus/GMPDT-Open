// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace PaintClone;

internal sealed partial class PrecisionSelection
{
    internal const int MaxPolygonVertices = 2048;
    private const int MaxPolygonContours = 128, MaxPolygonWork = 36_000_000;

    /// <summary>Uses even-odd fill; the last vertex automatically connects to the first.
    /// Coordinates identify image cell boundaries, so (0,0) is the canvas's upper-left corner.</summary>
    internal static PrecisionSelection Polygon(int width, int height, IReadOnlyList<(double X, double Y)> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        return Polygon(width, height, new[] { vertices });
    }

    /// <summary>Multiple rings share the even-odd fill rule. Nested contours create holes
    /// regardless of winding direction. Coverage integrates span area inside each pixel
    /// in floating point before one 16-bit quantization. Polygon feathering is not implicit.</summary>
    internal static PrecisionSelection Polygon(int width, int height,
        IReadOnlyList<IReadOnlyList<(double X, double Y)>> contours)
    {
        ArgumentNullException.ThrowIfNull(contours);
        var empty = Empty(width, height);
        if (contours.Count > MaxPolygonContours)
            throw new ArgumentException($"Use at most {MaxPolygonContours} selection contours.", nameof(contours));

        var edges = new List<PolygonEdge>();
        double left = double.PositiveInfinity, right = double.NegativeInfinity;
        int points = 0;
        foreach (var ring in contours)
        {
            ArgumentNullException.ThrowIfNull(ring);
            if (ring.Count > MaxPolygonVertices - points)
                throw new ArgumentException($"Use at most {MaxPolygonVertices} polygon vertices in total.", nameof(contours));
            points += ring.Count;
            for (int index = 0; index < ring.Count; index++)
            {
                var a = ring[index];
                CheckPolygonCoordinate(a.X);
                CheckPolygonCoordinate(a.Y);
                if (ring.Count < 3) continue;
                left = Math.Min(left, a.X);
                right = Math.Max(right, a.X);
                var b = ring[(index + 1) % ring.Count];
                if (a.Y == b.Y) continue;
                if (a.Y > b.Y) (a, b) = (b, a);
                if (a.Y < height && b.Y > 0) edges.Add(new PolygonEdge(a.X, a.Y, b.X, b.Y));
            }
        }
        if (edges.Count == 0 || left >= width || right <= 0 || left == right) return empty;
        edges.Sort(static (a, b) => a.StartY.CompareTo(b.StartY));

        double top = edges[0].StartY, bottom = top;
        foreach (var e in edges) bottom = Math.Max(bottom, e.EndY);
        int start = Math.Clamp((int)Math.Floor(top), 0, height);
        int end = Math.Clamp((int)Math.Ceiling(bottom), 0, height);
        var editor = empty.samples.Edit();
        var active = new List<PolygonEdge>();
        var insideBand = new PolygonEdge[edges.Count];
        var intersections = new PolygonCrossing[edges.Count];
        var breaks = new List<double>(edges.Count * 2 + 2);
        var boundaryArea = new double[width];
        var fullSpanChanges = new double[width + 1];
        int selected = 0, solid = 0, edgeCursor = 0, work = 0;
        for (int y = start; y < end; y++)
        {
            Charge(active.Count);
            active.RemoveAll(e => e.EndY <= y);
            while (edgeCursor < edges.Count && edges[edgeCursor].StartY < y + 1d)
                active.Add(edges[edgeCursor++]);
            if (active.Count < 2) continue;
            Charge(active.Count * 2);
            breaks.Clear();
            breaks.Add(y);
            breaks.Add(y + 1d);
            foreach (var edge in active)
            {
                if (edge.StartY > y && edge.StartY < y + 1d) breaks.Add(edge.StartY);
                if (edge.EndY > y && edge.EndY < y + 1d) breaks.Add(edge.EndY);
            }
            breaks.Sort();
            int dirtyStart = width, dirtyEnd = 0;
            for (int i = 1; i < breaks.Count; i++)
            {
                double at = breaks[i - 1], limit = breaks[i];
                if (at >= limit) continue;
                Charge(active.Count);
                int count = 0;
                // All starts and ends in this row are already band boundaries.
                foreach (var edge in active)
                    if (edge.StartY <= at && edge.EndY >= limit) insideBand[count++] = edge;
                if (count < 2) continue;

                while (at < limit)
                {
                    Charge(count * (2 + BitOperations.Log2((uint)count)));
                    // Probe just above an event so coincident intersections are
                    // ordered by the outgoing edges rather than the incoming edges.
                    double epsilon = Math.Max(1e-12, 8 * (Math.BitIncrement(at) - at));
                    double probe = at + Math.Min((limit - at) / 2, epsilon);
                    for (int k = 0; k < count; k++)
                    {
                        PolygonEdge e = insideBand[k];
                        intersections[k] = new(e, e.XAt(probe), e.XAt(limit));
                    }
                    Array.Sort(intersections, 0, count, PolygonCrossing.Order);
                    double next = limit;
                    // The first order-changing intersection must involve two
                    // neighboring lines. Split the band there, then sort again.
                    for (int k = 1; k < count; k++)
                    {
                        double gapAtProbe = intersections[k].ProbeX - intersections[k - 1].ProbeX;
                        double gapAtLimit = intersections[k].LimitX - intersections[k - 1].LimitX;
                        if (gapAtProbe <= 0 || gapAtLimit >= 0) continue;
                        double crossing = probe + (limit - probe) * (gapAtProbe / (gapAtProbe - gapAtLimit));
                        if (crossing > probe && crossing < next) next = crossing;
                    }

                    for (int k = 1; k < count; k += 2)
                    {
                        var a = intersections[k - 1].Edge;
                        var b = intersections[k].Edge;
                        AddSpan(a.XAt(at), a.XAt(next), b.XAt(at), b.XAt(next), next - at);
                    }
                    at = next;
                }
            }

            Charge(dirtyEnd > dirtyStart ? dirtyEnd - dirtyStart : 0);
            double interior = 0;
            for (int x = dirtyStart; x < dirtyEnd; x++)
            {
                interior += fullSpanChanges[x];
                ushort value = (ushort)Math.Floor(Math.Clamp(boundaryArea[x] + interior, 0, 1) * Full + .5);
                boundaryArea[x] = 0;
                fullSpanChanges[x] = 0;
                if (value == 0) continue;
                editor.Set(x, y, 0, value);
                selected++;
                if (value == Full) solid++;
            }
            fullSpanChanges[dirtyEnd] = 0;

            void AddSpan(double left0, double left1, double right0, double right1, double dy)
            {
                int from = Math.Clamp((int)Math.Floor(Math.Min(left0, left1)), 0, width);
                int to = Math.Clamp((int)Math.Ceiling(Math.Max(right0, right1)), 0, width);
                if (to <= from) return;
                dirtyStart = Math.Min(dirtyStart, from);
                dirtyEnd = Math.Max(dirtyEnd, to);
                int solidFrom = Math.Clamp((int)Math.Ceiling(Math.Max(left0, left1)), from, to);
                int solidTo = Math.Clamp((int)Math.Floor(Math.Min(right0, right1)), solidFrom, to);
                if (solidFrom < solidTo)
                {
                    fullSpanChanges[solidFrom] += dy;
                    fullSpanChanges[solidTo] -= dy;
                }
                Charge(solidFrom - from + to - solidTo + 1);
                for (int x = from; x < solidFrom; x++) AddBoundary(x);
                for (int x = solidTo; x < to; x++) AddBoundary(x);
                void AddBoundary(int x)
                {
                    double a = MeanPolygonRamp(right0 - x, right1 - x) - MeanPolygonRamp(left0 - x, left1 - x);
                    boundaryArea[x] += Math.Clamp(a, 0, 1) * dy;
                }
            }
        }
        return selected == 0 ? empty : new PrecisionSelection(editor.Freeze(), selected, solid);

        void Charge(int units)
        {
            work += units;
            if (work > MaxPolygonWork)
                throw new ArgumentException("This polygon is too complex to rasterize. Use fewer points or a simpler outline.", nameof(contours));
        }
    }

    private static void CheckPolygonCoordinate(double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > HighDepthPng.MaxSide * 4d)
            throw new ArgumentException("Polygon vertices must be finite image coordinates within the supported range.");
    }

    private readonly record struct PolygonEdge(double X0, double StartY, double X1, double EndY)
    {
        internal double XAt(double y) => X0 + (X1 - X0) * Math.Clamp((y - StartY) / (EndY - StartY), 0, 1);
    }

    private readonly record struct PolygonCrossing(PolygonEdge Edge, double ProbeX, double LimitX)
    {
        internal static readonly IComparer<PolygonCrossing> Order = Comparer<PolygonCrossing>.Create(static (a, b) =>
        {
            int compare = a.ProbeX.CompareTo(b.ProbeX);
            return compare != 0 ? compare : a.LimitX.CompareTo(b.LimitX);
        });
    }

    // Mean of clamp(x(y), 0, 1) along a line with endpoints a,b.
    // Integrating the right ramp minus the left ramp gives the area of a
    // trapezoid clipped by the pixel column without point supersampling.
    private static double MeanPolygonRamp(double a, double b)
    {
        double low = Math.Min(a, b), high = Math.Max(a, b);
        if (high <= 0) return 0;
        if (low >= 1) return 1;
        if (low == high) return high;
        double slopedFrom = Math.Max(0, low), slopedTo = Math.Min(1, high);
        double section = (slopedFrom + slopedTo) * (slopedTo - slopedFrom) / 2;
        return (section + Math.Max(0, high - 1)) / (high - low);
    }
}
