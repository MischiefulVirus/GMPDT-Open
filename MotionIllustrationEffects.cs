// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace PaintClone
{
    public static partial class Fx
    {
        private static IEnumerable<Effect> MotionIllustrationEffects()
        {
            Param X() => P("Center X %", 0, 100, 50, false);
            Param Y() => P("Center Y %", 0, 100, 50, false);
            Param Samples() => P("Samples", 5, 33, 13);

            yield return new Effect
            {
                Name = "Radial Chromatic Aberration", Cat = "Artistic",
                Description = "Split channels increasingly farther from a movable optical center.",
                Ps = new[] { P("Edge offset (px)", -100, 100, 8, false), X(), Y(), P("Edge falloff %", 0, 100, 50) },
                Run = (s, w, h, p) => RadialChannelSplit(s, w, h, p[0], p[1] / 100, p[2] / 100, p[3] / 100)
            };
            yield return new Effect
            {
                Name = "Concentric Blur", Cat = "Blurs",
                Description = "Smear along circular arcs around a movable point.",
                Ps = new[] { P("Arc angle (°)", 0, 180, 18, false), X(), Y(), Samples() },
                Run = (s, w, h, p) => CenterMotionBlur(s, w, h, p[0] * Math.PI / 180, p[1] / 100, p[2] / 100, 0, (int)p[3], true)
            };
            yield return new Effect
            {
                Name = "Radial Streak Blur", Cat = "Blurs",
                Description = "Move sampling outward along rays, with graduated strength toward the outside.",
                Ps = new[] { P("Length %", 0, 100, 22, false), X(), Y(), P("Edge falloff %", 0, 100, 45), Samples() },
                Run = (s, w, h, p) => CenterMotionBlur(s, w, h, p[0] / 100, p[1] / 100, p[2] / 100, p[3] / 100, (int)p[4], false)
            };
            yield return new Effect
            {
                Name = "Spiral Speed Lines", Cat = "Comic", DrawsOnEmptyLayer = true,
                Description = "Generate curved comic motion lines, with a clear center for the subject.",
                Ps = new[] { P("Line count", 4, 128, 28), P("Twist (°)", -360, 360, 110), P("Open center %", 0, 95, 26),
                    P("Width (px)", 1, 25, 3, false), P("Opacity %", 0, 100, 95), X(), Y(), Ink("Ink", 0x000000, 1) },
                Run = (s, w, h, p) => SpiralMotionLines(s, w, h, (int)p[0], p[1] * Math.PI / 180,
                    p[2] / 100, p[3], p[4] / 100, p[5] / 100, p[6] / 100, (int)p[7])
            };
#if GMPDT_UNIFIED
            yield return new Effect
            {
                Name = "Sea-Urchin Emphasis Lines", Cat = "Comic", DrawsOnEmptyLayer = true,
                // The procedural full-frame work is bounded and cancellable in the effect
                // dialog, but should not run inside the non-cancellable layer compositor.
                SupportsLiveLayers = false,
                Description = "Add tapered straight comic strokes around a movable clear subject area. "
                    + "Use an empty layer for independent editing. Maximum 16 megapixels.",
                Ps = new[] { X(), Y(), P("Open center %", 0, 100, 42, false),
                    P("Tip taper %", 0, 100, 88, false), P("Line count", SeaUrchinEmphasisLines.MinimumDensity,
                        SeaUrchinEmphasisLines.MaximumDensity, 72),
                    P("Width (px)", .5, 96, 5.5, false), P("Length variation %", 0, 100, 55, false),
                    P("Opacity %", 0, 100, 95, false), Ink("Ink", 0x141414, 1), P("Seed", 0, 999999, 903) },
                Run = (source, width, height, p) => SeaUrchinEmphasisLines.RenderOver(source, width, height,
                    new SeaUrchinEmphasisLines.Options(p[0] / 100, p[1] / 100, p[2] / 100, p[3] / 100,
                        (int)p[4], p[5], p[6] / 100, p[7] / 100, (int)p[8], (int)p[9]),
                    RenderCancellation)
            };
#endif
        }

        private static double MotionEdgeRadius(int w, int h, double cx, double cy)
        {
            double dx = Math.Max(cx, w - 1 - cx), dy = Math.Max(cy, h - 1 - cy);
            return Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
        }

        private static int[] RadialChannelSplit(int[] source, int w, int h, double offset,
            double centerX, double centerY, double edgeFalloff)
        {
            if (offset == 0) return (int[])source.Clone();
            double cx = (w - 1) * centerX, cy = (h - 1) * centerY;
            double edge = MotionEdgeRadius(w, h, cx, cy);
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int original = source[i];
                if (A(original) == 0) return original;
                double dx = x - cx, dy = y - cy;
                double distance = Math.Sqrt(dx * dx + dy * dy);
                double scale = offset / edge * Math.Pow(distance / edge, edgeFalloff * 2);
                if (scale == 0 || distance == 0) return original;
                MotionSample red = default, blue = default;
                red.AddBilinear(source, w, h, x - dx * scale, y - dy * scale);
                blue.AddBilinear(source, w, h, x + dx * scale, y + dy * scale);
                return Pk(A(original), red.A > 0 ? red.R / red.A : R(original),
                    G(original), blue.A > 0 ? blue.B / blue.A : B(original));
            });
        }

        private static int[] CenterMotionBlur(int[] source, int w, int h, double amount,
            double centerX, double centerY, double falloff, int samples, bool concentric)
        {
            if (amount == 0) return (int[])source.Clone();
            double cx = (w - 1) * centerX, cy = (h - 1) * centerY;
            double edge = MotionEdgeRadius(w, h, cx, cy);
            // Angular offsets are global for a concentric blur; compute trig just once per sample.
            var offsets = new (double Cos, double Sin)[samples];
            if (concentric)
                for (int k = 0; k < samples; k++)
                {
                    double angle = amount * ((double)k / (samples - 1) - 0.5);
                    offsets[k] = (Math.Cos(angle), Math.Sin(angle));
                }
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double dx = x - cx, dy = y - cy;
                if (dx == 0 && dy == 0) return source[i];
                MotionSample total = default;
                if (concentric)
                {
                    foreach (var (cos, sin) in offsets)
                        total.AddBilinear(source, w, h, cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
                }
                else
                {
                    double distance = Math.Sqrt(dx * dx + dy * dy);
                    double spread = amount * Math.Pow(distance / edge, 2 * falloff);
                    for (int k = 0; k < samples; k++)
                    {
                        double scale = 1 + spread * k / (samples - 1);
                        total.AddBilinear(source, w, h, cx + dx * scale, cy + dy * scale);
                    }
                }
                return Cl(total.A / samples) is int alpha && alpha > 0
                    ? Pk(alpha, total.R / total.A, total.G / total.A, total.B / total.A)
                    : source[i] & 0xFFFFFF;
            });
        }

        private static int[] SpiralMotionLines(int[] source, int w, int h, int count,
            double twist, double open, double width, double opacity, double centerX, double centerY, int ink)
        {
            if (opacity == 0) return (int[])source.Clone();
            double cx = (w - 1) * centerX, cy = (h - 1) * centerY;
            double edge = MotionEdgeRadius(w, h, cx, cy);
            double openRadius = open * edge;
            double period = 2 * Math.PI / count;
            double slope = twist / Math.Max(1, edge - openRadius);
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double dx = x - cx, dy = y - cy, r = Math.Sqrt(dx * dx + dy * dy);
                if (r <= openRadius) return source[i];
                double angle = Math.Atan2(dy, dx) - (r - openRadius) * slope;
                double distance = Math.Abs(Math.IEEERemainder(angle, period));
                double angleGradient = Math.Sqrt(1 / (r * r) + slope * slope);
                double coverage = Math.Clamp(width / 2 + 0.5 - distance / angleGradient, 0, 1);
                coverage *= Math.Clamp((r - openRadius) / Math.Max(1, width * 2), 0, 1);
                int alpha = Cl(A(ink) * opacity * coverage);
                return alpha == 0 ? source[i] : Px.Over(source[i], (ink & 0xFFFFFF) | (alpha << 24));
            });
        }

        // Sample straight-alpha pixels with premultiplied weights so hidden RGB cannot halo.
        private struct MotionSample
        {
            internal double A, R, G, B;

            internal void AddBilinear(int[] source, int w, int h, double x, double y)
            {
                x = Math.Clamp(x, 0, w - 1);
                y = Math.Clamp(y, 0, h - 1);
                int x0 = (int)x, y0 = (int)y;
                int x1 = Math.Min(w - 1, x0 + 1), y1 = Math.Min(h - 1, y0 + 1);
                double dx = x - x0, dy = y - y0;
                Add(source[y0 * w + x0], (1 - dx) * (1 - dy));
                Add(source[y0 * w + x1], dx * (1 - dy));
                Add(source[y1 * w + x0], (1 - dx) * dy);
                Add(source[y1 * w + x1], dx * dy);
            }

            private void Add(int color, double weight)
            {
                double alpha = Fx.A(color) * weight;
                A += alpha;
                R += Fx.R(color) * alpha;
                G += Fx.G(color) * alpha;
                B += Fx.B(color) * alpha;
            }
        }
    }
}
