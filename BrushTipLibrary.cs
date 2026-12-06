using System;

namespace PaintClone
{
    internal static class BrushTipLibrary
    {
        internal const int Side = 48;
        internal enum Shape { Nib, Flat, Rake, Chalk, Petal, Cross, DotCluster }

        internal static BrushPreset WithTip(this BrushPreset preset, Shape shape, float aspect = 1, float edge = .1f)
        {
            var tip = new byte[Side * Side];
            for (int row = 0; row < Side; row++)
            for (int col = 0; col < Side; col++)
            {
                float x = 2 * (col + .5f) / Side - 1, y = 2 * (row + .5f) / Side - 1;
                float v = y / aspect;
                float ellipse = 1 - MathF.Sqrt(x*x + v*v);
                float field = shape switch
                {
                    Shape.Nib => ellipse,
                    Shape.Flat => 1 - Math.Max(Math.Abs(x), Math.Abs(v)),
                    Shape.Rake => Math.Min(ellipse, .25f + .23f * MathF.Cos(v * 24)),
                    Shape.Chalk => ellipse + .12f * MathF.Sin(x * 18 + v * 7) * MathF.Sin(v * 17),
                    Shape.Petal => 1 - MathF.Sqrt(x*x + v*v) + .16f * MathF.Cos(5 * MathF.Atan2(v,x)),
                    Shape.Cross => Math.Max(1 - Math.Abs(x) - 4 * Math.Abs(v), 1 - Math.Abs(v) - 4 * Math.Abs(x)),
                    _ => Math.Max(.29f - Dist(x+.37f,v+.39f),
                        Math.Max(.45f - Dist(x-.24f,v-.19f), .24f - Dist(x+.36f,v-.42f)))
                };
                tip[row * Side + col] = (byte)(255 * Math.Clamp(field / edge, 0, 1) + .5f);
            }
            return preset with { Tip = tip, TipWidth = Side, TipHeight = Side };

            static float Dist(float x, float y) => MathF.Sqrt(x*x+y*y);
        }
    }
}
