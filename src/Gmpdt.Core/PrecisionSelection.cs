// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;

namespace PaintClone;

/// <summary>Immutable 16-bit selection coverage; a null selection represents cleared (unrestricted) painting.</summary>
internal sealed partial class PrecisionSelection
{
    internal const double MaxFeather = 256d;
    private const int Full = ushort.MaxValue;
    private readonly PrecisionTileRaster samples;
    private readonly int nonzero, full;
    private readonly bool inverted;
    internal int Width => samples.Width;
    internal int Height => samples.Height;

    private PrecisionSelection(PrecisionTileRaster samples, int nonzero, int full, bool inverted = false)
    {
        this.samples = samples;
        this.nonzero = nonzero;
        this.full = full;
        this.inverted = inverted;
    }

    internal bool IsEmpty => inverted ? full == Width * Height : nonzero == 0;
    internal bool IsFull => inverted ? nonzero == 0 : full == Width * Height;

    internal static PrecisionSelection Empty(int width, int height)
    {
        ValidateSize(width, height);
        return new PrecisionSelection(PrecisionTileRaster.Blank(width, height, 1), 0, 0);
    }

    internal static PrecisionSelection Rectangle(int width, int height, double x1, double y1,
        double x2, double y2, double feather = 0)
    {
        var empty = Empty(width, height);
        if (!double.IsFinite(x1) || !double.IsFinite(y1) || !double.IsFinite(x2) || !double.IsFinite(y2))
            throw new ArgumentException("Selection edges must be finite.");
        if (!double.IsFinite(feather) || feather < 0 || feather > MaxFeather)
            throw new ArgumentOutOfRangeException(nameof(feather), "Selection feather must be from 0 to 256 pixels.");
        double radius = feather / 2;
        // Endpoints farther than the transition width outside the canvas are
        // indistinguishable here. This also protects the edge integration from cancellation.
        double left = Math.Clamp(Math.Min(x1, x2), -feather, width + feather);
        double top = Math.Clamp(Math.Min(y1, y2), -feather, height + feather);
        double right = Math.Clamp(Math.Max(x1, x2), -feather, width + feather);
        double bottom = Math.Clamp(Math.Max(y1, y2), -feather, height + feather);
        if (right <= left || bottom <= top) return empty;
        int ix0 = Math.Clamp((int)Math.Floor(left - radius), 0, width);
        int iy0 = Math.Clamp((int)Math.Floor(top - radius), 0, height);
        int ix1 = Math.Clamp((int)Math.Ceiling(right + radius), 0, width);
        int iy1 = Math.Clamp((int)Math.Ceiling(bottom + radius), 0, height);
        if (ix0 >= ix1 || iy0 >= iy1) return empty;

        var weightsX = new double[ix1 - ix0];
        for (int x = ix0; x < ix1; x++) weightsX[x - ix0] = CellCoverage(x, left, right, feather);
        var editor = empty.samples.Edit();
        int selected = 0, solid = 0;
        for (int y = iy0; y < iy1; y++)
        {
            double weightY = CellCoverage(y, top, bottom, feather);
            for (int x = ix0; x < ix1; x++)
            {
                ushort amount = (ushort)Math.Floor(Math.Clamp(weightsX[x - ix0] * weightY, 0, 1) * Full + 0.5);
                if (amount == 0) continue;
                editor.Set(x, y, 0, amount);
                selected++;
                if (amount == Full) solid++;
            }
        }
        return selected > 0 ? new PrecisionSelection(editor.Freeze(), selected, solid) : empty;
    }

    internal ushort GetCoverage(int x, int y)
    {
        ushort amount = samples.Get(x, y, 0);
        return inverted ? (ushort)(Full - amount) : amount;
    }

    internal ushort ApplyToStrength(int x, int y, ushort strength)
    {
        if (strength == 0) return 0;
        int coverage = GetCoverage(x, y);
        return (ushort)(((long)strength * coverage + Full / 2) / Full);
    }

    // An inverse of an empty selection is full coverage without a dense array.
    internal PrecisionSelection Invert() => new(samples, nonzero, full, !inverted);

    internal long CountNewTileBytes(HashSet<object> seen) => samples.CountNewTileBytes(seen);

    internal static PrecisionSelection Combine(PrecisionSelection? existing, PrecisionSelection other, SelMode mode)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (existing == null)
            return mode is SelMode.Subtract or SelMode.Intersect ? Empty(other.Width, other.Height) : other;
        if (existing.Width != other.Width || existing.Height != other.Height)
            throw new ArgumentException("Selection shapes must match the canvas dimensions.", nameof(other));
        if (mode == SelMode.Replace) return other;

        // Selection algebra is geometric coverage (max/min/difference), not additive ink.
        bool invert = existing.inverted;
        var editor = existing.samples.Edit();
        int selected = 0, solid = 0;
        for (int y = 0; y < existing.Height; y++)
            for (int x = 0; x < existing.Width; x++)
            {
                int a = existing.GetCoverage(x, y), b = other.GetCoverage(x, y);
                int amount = mode switch
                {
                    SelMode.Add => Math.Max(a, b),
                    SelMode.Subtract => Math.Max(0, a - b),
                    SelMode.Intersect => Math.Min(a, b),
                    SelMode.Xor => Math.Abs(a - b),
                    _ => b
                };
                int stored = invert ? Full - amount : amount;
                if (amount != a) editor.Set(x, y, 0, (ushort)stored);
                if (stored != 0) selected++;
                if (stored == Full) solid++;
            }
        var result = editor.Freeze();
        return ReferenceEquals(result, existing.samples)
            ? existing : new PrecisionSelection(result, selected, solid, invert);
    }

    private static void ValidateSize(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > HighDepthPng.MaxSide ||
            height > HighDepthPng.MaxSide || (long)width * height > HighDepthPng.MaxPixels)
            throw new ArgumentOutOfRangeException(nameof(width), "Selection dimensions exceed precision canvas bounds.");
    }

    private static double CellCoverage(int cell, double start, double end, double feather)
    {
        if (feather == 0)
            return Math.Clamp(Math.Min(cell + 1d, end) - Math.Max(cell, start), 0, 1);
        return Math.Clamp((RampIntegral(cell + 1d, start, feather) - RampIntegral(cell, start, feather)) -
            (RampIntegral(cell + 1d, end, feather) - RampIntegral(cell, end, feather)), 0, 1);
    }

    // Integral of the unit ramp centered on an edge. A box convolved with a
    // feather-width box is the difference of two ramps. Average across the pixel cell.
    private static double RampIntegral(double x, double edge, double feather)
    {
        double u = x - edge + feather / 2;
        if (u <= 0) return 0;
        return u >= feather ? u - feather / 2 : u * u / (2 * feather);
    }
}
