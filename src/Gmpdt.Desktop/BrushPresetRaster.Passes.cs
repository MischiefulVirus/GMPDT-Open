// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using SD = System.Drawing;

namespace PaintClone;

internal sealed partial class BrushPresetRaster
{
    private sealed class PassRaster(BrushPass spec, BrushMaterial tip, bool independent)
    {
        public readonly BrushPass Spec = spec;
        public readonly BrushMaterial Tip = tip;
        public readonly BrushPaperTexture Texture = spec.Texture is { Strength: > 0 } ? spec.Texture : null;
        public readonly bool Independent = independent && spec.Opacity > 0;
        public double DistanceToDab;
        public int PaperX, PaperY;
    }

    private float previousPassPressure, previousPassSpeed;

    private static PassRaster[] PreparePassRasters(BrushPass[] options, double diameter, bool stippleEnabled)
    {
        if (options == null) return null;
        var result = new PassRaster[options.Length];
        for (int i = 0; i < options.Length; i++)
        {
            var pass = options[i];
            var tip = pass.Tip;
            if (tip?.VectorTip != null)
                tip = SvgBrushTipImport.RenderForStroke(tip,
                    (int)Math.Clamp(Math.Ceiling(diameter * pass.Width * 2), BrushMaterial.MaxSize, 512));
            // Stipple needs one bounded combined footprint per accepted base dab.
            result[i] = new PassRaster(pass, tip, !stippleEnabled && pass.HasIndependentDabs);
        }
        return result;
    }

    private void BeginBrushPasses(SD.PointF point)
    {
        for (int i = 0; i < passRasters.Length; i++)
        {
            var pass = passRasters[i];
            pass.DistanceToDab = 0;
            if (pass.Spec.UseOwnTexture && pass.Texture is { RandomOffset: true } texture)
            {
                int x = (int)(point.X * 8), y = (int)(point.Y * 8);
                uint hash = unchecked((uint)(preset.Seed ^ (x * 73856093) ^ (y * 19349663) ^ ((i + 1) * 15485863)));
                hash ^= hash >> 16; hash *= 0x7FEB352Du; hash ^= hash >> 15; hash *= 0x846CA68Bu; hash ^= hash >> 16;
                pass.PaperX = (int)(hash & 65535u) % texture.Tile.Width;
                pass.PaperY = (int)(hash >> 16) % texture.Tile.Height;
            }
        }
    }

    private void ScheduleBrushPasses(SD.PointF point, SD.PointF previous, float priorDistance, bool first,
        float pressure, float speed)
    {
        float dx = point.X - previous.X, dy = point.Y - previous.Y;
        double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
        float heading = first ? 0 : MathF.Atan2(dy, dx);
        for (int i = 0; i < passRasters.Length; i++)
        {
            var pass = passRasters[i];
            if (!pass.Independent) continue;
            if (first)
            {
                Dab(i, point, 0, pressure, speed, heading);
                pass.DistanceToDab = BrushPassSpacing(pass, pressure, speed, 0);
            }
            else if (length is > .0001 and <= 262144)
            {
                double distance = pass.DistanceToDab;
                while (distance <= length)
                {
                    float t = (float)(distance / length);
                    float p = previousPassPressure + (pressure - previousPassPressure) * t;
                    float v = previousPassSpeed + (speed - previousPassSpeed) * t;
                    Dab(i, new SD.PointF(previous.X + dx * t, previous.Y + dy * t),
                        priorDistance + (float)distance, p, v, heading);
                    distance += BrushPassSpacing(pass, p, v, priorDistance + (float)distance);
                }
                pass.DistanceToDab = distance - length;
            }
        }
        previousPassPressure = pressure;
        previousPassSpeed = speed;
    }

    private float BrushPassSpacing(PassRaster pass, float pressure, float speed, float distance)
    {
        if (pass.Spec.SpacingPercent <= 0) return Math.Max(.7f, SpacingAt(pressure, speed, distance));
        var script = ScriptAt(distance, pressure, speed);
        float dynamics = SizeAt(pressure, speed) * script.Size * script.Spacing
            * (speedEnabled ? SpeedScale(advanced.SpeedSpacing, speed, curves?.SpeedSpacing) : 1)
            * (usesRawPressure && curves?.PressureSpacing != null
                ? Math.Max(.1f, curves.PressureSpacing.Evaluate(pressure)) : 1);
        return Math.Max(.7f, radius * 2 * pass.Spec.Width * pass.Spec.SpacingPercent / 100 * dynamics);
    }

    private void Dab(int index, SD.PointF point, float distance, float pressure, float speed, float heading)
    {
        var script = ScriptAt(distance, pressure, speed);
        float opacity = OpacityAt(pressure, speed) * script.Opacity;
        PaintBrushPass(index, point, point, RadiusAt(distance) * SizeAt(pressure, speed) * script.Size, -1,
            opacity, opacity, heading, script.Hue, script.Angle);
    }

    private void PaintBrushPass(int index, SD.PointF a, SD.PointF b, float localRadius, float endRadius,
        float opacityA, float opacityB, float heading, float hueShift, float addedAngle = 0)
    {
        var render = passRasters[index];
        var pass = render.Spec;
        if (pass.Opacity <= 0) return;
        float diameter = radius * 2;
        float offsetX = pass.OffsetX * diameter, offsetY = pass.OffsetY * diameter;
        float angle = (pass.Rotation + addedAngle) * MathF.PI / 180 + (pass.FollowStroke ? heading : 0);
        PaintComponent(new SD.PointF(a.X + offsetX, a.Y + offsetY), new SD.PointF(b.X + offsetX, b.Y + offsetY),
            localRadius * pass.Width, angle, endRadius < 0 ? -1 : endRadius * pass.Width,
            opacityA * pass.Opacity, opacityB * pass.Opacity, render.Tip, index + 1, hueShift);
    }
}
