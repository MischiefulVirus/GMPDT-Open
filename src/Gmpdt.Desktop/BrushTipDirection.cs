// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;

namespace PaintClone;

/// <summary>A causal, image-space tangent for direction-following image tips. Device
/// positions may alternate between adjacent pixel columns on a virtually straight line.
/// Integrate travel, not the count of pointer events or dabs; the stamp positions themselves
/// stay untouched. The result on a line is invariant to splitting a segment into packets.</summary>
internal sealed class BrushTipDirection(float diameter)
{
    private readonly float distanceScale = Math.Clamp(diameter * .35f, 3f, 16f);
    private bool ready;
    private float segmentStart, unitX, unitY, startX, startY, endX, endY;

    internal void Reset() => ready = false;

    internal void BeginSegment(PointF from, PointF to, float start)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (!(length > .00001f) || !float.IsFinite(length)) return;
        segmentStart = start;
        unitX = dx / length;
        unitY = dy / length;
        startX = ready ? endX : unitX;
        startY = ready ? endY : unitY;
        (endX, endY) = Evaluate(length);
        ready = true;
    }

    internal float At(float distance, float fallback)
    {
        if (!ready) return fallback; // A single tap retains the original tip orientation.
        var (x, y) = Evaluate(Math.Max(0, distance - segmentStart));
        return x * x + y * y < .00001f ? fallback : MathF.Atan2(y, x);
    }

    // The closed-form integral of an exponential average of unit tangent vectors. Do
    // not renormalize endX/endY after each segment: that would depend on packet rate.
    private (float X, float Y) Evaluate(float length)
    {
        float carry = MathF.Exp(-length / distanceScale);
        return (unitX + (startX - unitX) * carry, unitY + (startY - unitY) * carry);
    }
}
