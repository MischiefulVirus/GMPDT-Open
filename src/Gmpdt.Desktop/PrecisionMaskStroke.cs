// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone;

/// <summary>A precision mask stroke against the immutable starting one-channel tile raster.
/// The stored channel is inverted so the sparse default zero means wholly visible.</summary>
internal sealed class PrecisionMaskStroke
{
    private const int Full = ushort.MaxValue;
    private readonly PrecisionTileRaster original;
    private readonly PrecisionTileRaster.Editor pixels;
    private readonly ushort targetInverted, opacity;
    private readonly double radius;
    private readonly PrecisionSelection? selection;

    internal PrecisionMaskStroke(PrecisionTileRaster source, ushort targetCoverage, ushort opacity, double diameter, PrecisionSelection? selection = null)
    {
        if (source.Channels != 1) throw new ArgumentException("A precision layer mask has one channel.", nameof(source));
        if (!double.IsFinite(diameter) || diameter < 1 || diameter > 256)
            throw new ArgumentOutOfRangeException(nameof(diameter));
        if (selection != null && (selection.Width != source.Width || selection.Height != source.Height))
            throw new ArgumentException("The precision selection must match the mask dimensions.", nameof(selection));
        this.selection = selection;
        original = source;
        pixels = source.Edit();
        targetInverted = (ushort)(Full - targetCoverage);
        this.opacity = opacity;
        radius = diameter * 0.5;
    }

    internal bool Changed { get; private set; }
    internal ushort CoverageAt(int x, int y) => (ushort)(Full - pixels.Get(x, y, 0));
    internal PrecisionTileRaster Freeze() => pixels.Freeze();

    internal void DrawSegment(double ax, double ay, double bx, double by)
    {
        if (opacity == 0 || !double.IsFinite(ax) || !double.IsFinite(ay) ||
            !double.IsFinite(bx) || !double.IsFinite(by)) return;
        // Pane coordinates are already bounded to the canvas plus brush padding.
        // This extra range check keeps erroneous internal caller inputs bounded.
        double MaxX = original.Width + 256.0, MaxY = original.Height + 256.0;
        if (ax < -256 || bx < -256 || ay < -256 || by < -256 || ax > MaxX || bx > MaxX || ay > MaxY || by > MaxY) return;
        double dx = bx - ax, dy = by - ay;
        int sections = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / Math.Max(radius, 8)));
        for (int part = 0; part < sections; part++)
            DrawCapsule(ax + dx * part / sections, ay + dy * part / sections,
                ax + dx * (part + 1) / sections, ay + dy * (part + 1) / sections);
    }

    private void DrawCapsule(double ax, double ay, double bx, double by)
    {
        double edge = radius + .5;
        double dx = bx - ax, dy = by - ay, lengthSquared = dx * dx + dy * dy;
        int left = Math.Max(0, (int)Math.Floor(Math.Min(ax, bx) - edge));
        int top = Math.Max(0, (int)Math.Floor(Math.Min(ay, by) - edge));
        int right = Math.Min(original.Width - 1, (int)Math.Ceiling(Math.Max(ax, bx) + edge));
        int bottom = Math.Min(original.Height - 1, (int)Math.Ceiling(Math.Max(ay, by) + edge));
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                double px = x + .5 - ax, py = y + .5 - ay;
                double t = lengthSquared == 0 ? 0 : Math.Clamp((px * dx + py * dy) / lengthSquared, 0, 1);
                double ox = px - t * dx, oy = py - t * dy;
                int amount = (int)Math.Round(opacity * Math.Clamp(edge - Math.Sqrt(ox * ox + oy * oy), 0, 1));
                if (selection != null) amount = selection.ApplyToStrength(x, y, (ushort)amount);
                if (amount == 0) continue;

                // Evaluate every segment from the original sample, then keep whichever
                // result gets it farthest toward the fixed target. This is equivalent to
                // maximum brush coverage for the whole stroke, with no 8-bit buffer or
                // extra painted-channel storage and no build-up at segment joints.
                ushort prior = original.Get(x, y, 0);
                ushort blended = (ushort)(((long)prior * (Full - amount) + (long)targetInverted * amount + Full / 2) / Full);
                ushort existing = pixels.Get(x, y, 0);
                if (targetInverted >= prior ? blended <= existing : blended >= existing) continue;
                pixels.Set(x, y, 0, blended);
                Changed = true;
            }
    }
}
