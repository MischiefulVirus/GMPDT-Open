// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

/// <summary>
/// Texture coordinates for one piece of a repeating ribbon. The phase uses distance
/// along the whole stroke, not the current input event or the current brush width.
/// </summary>
internal readonly record struct BrushRibbonSection(
    double ArcStart, double RepeatLength, float TangentX, float TangentY)
{
    internal (float X, float Y) SampleAt(float x, float y, float radius, int width, int height)
    {
        // Project beyond each endpoint rather than clamping the phase: overlapping
        // caps of collinear pieces must sample exactly the same part of a repeat.
        double along = x * (double)TangentX + y * (double)TangentY;
        double phase = (ArcStart + along) / RepeatLength;
        float textureX = (float)((phase - Math.Floor(phase)) * width);
        float cross = y * TangentX - x * TangentY;
        float textureY = (.5f + cross / (2 * radius)) * height;
        return (textureX >= width ? 0 : textureX, textureY);
    }
}
