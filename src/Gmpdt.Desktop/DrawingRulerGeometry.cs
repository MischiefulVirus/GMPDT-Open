// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Drawing;

namespace PaintClone
{
    internal readonly record struct DrawingRulerSettings(
        RulerKind Kind, float Angle, int Copies, float Spacing, float Aspect, PointF? Anchor)
    {
        internal static DrawingRulerSettings Default => new(RulerKind.Off, 0f, 6, 50f, .65f, null);
        internal PointF Center(int width, int height) => Anchor ?? new PointF(width / 2f, height / 2f);
    }

    // Same projection and independent pass ordering as the WinForms RulerStroke.
    internal enum RulerKind { Off, Straight, Circular, Elliptical, Radial, Mirror, Kaleidoscope, Array, PerspectiveArray }

    internal sealed class DrawingRulerStroke
    {
        private readonly RulerKind kind;
        private readonly PointF center, start;
        private readonly float angle, aspect, gap;
        private readonly int repeat;
        private readonly float radius;
        private readonly CanvasGuideProjection? guideProjection;
        internal int Passes => kind switch { RulerKind.Mirror => 2, RulerKind.Kaleidoscope or RulerKind.Array or RulerKind.PerspectiveArray => repeat, _ => 1 };

        internal DrawingRulerStroke(DrawingRulerSettings opts, int width, int height, PointF down, CanvasGuideProjection? projection = null)
        {
            guideProjection = projection;
            kind = opts.Kind;
            center = opts.Center(width, height);
            start = down;
            angle = opts.Angle * MathF.PI / 180;
            aspect = kind == RulerKind.Elliptical ? opts.Aspect : 1;
            gap = opts.Spacing;
            repeat = opts.Copies;
            float x = start.X - center.X, y = (start.Y - center.Y) / aspect;
            radius = MathF.Sqrt(x*x + y*y);
        }

        internal bool TraceCurve(PointF pointer, Action<PointF> emit) =>
            guideProjection?.TraceCurve(pointer, emit) == true;

        internal PointF Point(PointF p, int index)
        {
            float x = p.X - center.X, y = p.Y - center.Y;
            float c = MathF.Cos(angle), s = MathF.Sin(angle);
            switch (kind)
            {
                case RulerKind.Straight:
                    float along = (p.X - start.X) * c + (p.Y - start.Y) * s;
                    return new PointF(start.X + along * c, start.Y + along * s);
                case RulerKind.Radial:
                    float vx = start.X - center.X, vy = start.Y - center.Y, length = vx*vx + vy*vy;
                    if (length < .01f) return p;
                    float t = Math.Max(0, (x*vx + y*vy) / length);
                    return new PointF(center.X + vx*t, center.Y + vy*t);
                case RulerKind.Circular: case RulerKind.Elliptical:
                    float a = MathF.Atan2(y / aspect, x);
                    return radius < .01f ? p : new PointF(center.X + radius*MathF.Cos(a), center.Y + radius*MathF.Sin(a)*aspect);
                case RulerKind.Mirror:
                    if (index == 0) return p;
                    float forward = x*c + y*s, normal = -x*s + y*c;
                    return new PointF(center.X + forward*c + normal*s, center.Y + forward*s - normal*c);
                case RulerKind.Kaleidoscope:
                    if (index == 0) return p;
                    if ((index & 1) != 0)
                    {
                        float a1 = x*c + y*s, b1 = -x*s + y*c;
                        x = a1*c + b1*s;
                        y = a1*s - b1*c;
                    }
                    float turn = index * MathF.PI * 2 / repeat;
                    return new PointF(center.X + x*MathF.Cos(turn)-y*MathF.Sin(turn), center.Y + x*MathF.Sin(turn)+y*MathF.Cos(turn));
                case RulerKind.Array:
                    return new PointF(p.X + c*gap*index, p.Y + s*gap*index);
                case RulerKind.PerspectiveArray:
                    float scale = 1 / (1 + index * gap / 180);
                    return new PointF(center.X + x*scale, center.Y + y*scale);
                default: return guideProjection?.Map(p) ?? p;
            }
        }
    }

}
