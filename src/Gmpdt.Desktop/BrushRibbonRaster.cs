// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

/// <summary>
/// Texture coordinates for one piece of a repeating ribbon. The phase uses distance
/// along the whole stroke, not the current input event or the current brush width.
/// </summary>
internal readonly record struct BrushRibbonSection(
    double ArcStart, double RepeatLength, float TangentX, float TangentY, BrushRibbonTape Tape = null)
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

    internal bool TrySampleTape(float x, float y, float radius,
        out BrushMaterial tip, out float textureX, out float textureY, out float hue)
    {
        double along = x * (double)TangentX + y * (double)TangentY;
        textureY = 0;
        if (!Tape.TryLocate(ArcStart + along, out tip, out textureX, out hue)) return false;
        float cross = y * TangentX - x * TangentY;
        textureY = (.5f + cross / (2 * radius)) * tip.Height;
        return textureY >= 0 && textureY < tip.Height;
    }
}

/// <summary>A bounded, arc-length-indexed tape assembled from original material tips.</summary>
internal sealed class BrushRibbonTape
{
    private readonly BrushMaterial[] materials;
    private readonly double[] start;
    private readonly float hue, hueVariation;
    private readonly int seed;
    private readonly bool once;

    internal BrushRibbonTape(BrushMaterial[] tips, BrushRibbonMode mode, BrushMaterialOrder order,
        double diameter, double repeatScale, int seed, float hue, float hueVariation)
    {
        materials = (BrushMaterial[])tips.Clone();
        if (mode != BrushRibbonMode.FirstTip && order == BrushMaterialOrder.SeededRandom)
        {
            var random = new Random(unchecked(seed ^ (int)0xC87B319Du));
            for (int i = materials.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (materials[i], materials[j]) = (materials[j], materials[i]);
            }
        }
        if (mode != BrushRibbonMode.RepeatAll) materials = new[] { materials[0] };
        this.hue = hue;
        this.hueVariation = hueVariation;
        this.seed = seed;
        once = mode == BrushRibbonMode.DrawOne;
        start = new double[materials.Length + 1];
        for (int i = 0; i < materials.Length; i++)
            start[i + 1] = start[i] + Math.Max(.25, diameter * materials[i].Width / materials[i].Height * repeatScale);
    }

    internal bool TryLocate(double arc, out BrushMaterial material, out float textureX, out float tintRotation)
    {
        material = null;
        textureX = tintRotation = 0;
        double repeat = start[^1];
        if (once && (arc < 0 || arc >= repeat)) return false;
        arc = Math.Max(0, arc);
        double cycle = Math.Floor(arc / repeat);
        double phase = arc - cycle * repeat;
        int index = 0;
        while (index + 1 < materials.Length && phase >= start[index + 1]) index++;
        material = materials[index];
        textureX = Math.Clamp((float)((phase - start[index]) / (start[index + 1] - start[index]) * material.Width),
            0, MathF.BitDecrement((float)material.Width));
        tintRotation = hue;
        if (hueVariation > 0)
        {
            uint hash = unchecked((uint)(seed ^ (int)(cycle * materials.Length + index) * 19349663));
            hash ^= hash >> 16; hash *= 0x7FEB352Du; hash ^= hash >> 15; hash *= 0x846CA68Bu; hash ^= hash >> 16;
            tintRotation += ((hash & 65535u) / 32767.5f - 1) * hueVariation;
        }
        return true;
    }
}
