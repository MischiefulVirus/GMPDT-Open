using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintClone
{
    public static partial class Fx
    {
        internal static IEnumerable<Effect> DenpaEffects()
        {
            var effects = DenpaPsychEffects()
                .Concat(DenpaOpticsEffects())
                .Concat(DenpaFineArtEffects())
                .Concat(DenpaComputationalEffects())
                .Concat(DenpaGrowthEffects())
                .Append(DenpaPowerlines())
                .Append(DenpaGlyphMosaic());
            foreach (var effect in effects)
            {
                if (!effect.DrawsOnEmptyLayer)
                {
                    var render = effect.Run;
                    effect.Run = (source, width, height, parameters) => DenpaHasPixels(source)
                        ? render(source, width, height, parameters) : (int[])source.Clone();
                }
                yield return effect;
            }
        }

        internal static Param DenpaChoice(string name, int def, params string[] choices) => new Param
        {
            Name = name,
            Min = 0,
            Max = choices.Length - 1,
            Def = def,
            Choices = choices
        };

        internal static Param DenpaColor(string name, int def) => new Param
        {
            Name = name,
            Min = int.MinValue,
            Max = int.MaxValue,
            Def = def,
            Color = true
        };

        internal static double DenpaClamp(double value, double min, double max) =>
            value < min ? min : value > max ? max : value;

        internal static double DenpaClamp01(double value) => DenpaClamp(value, 0, 1);

        internal static double DenpaMix(double a, double b, double t) => a + (b - a) * DenpaClamp01(t);

        internal static int DenpaPack(double r, double g, double b, double a) =>
            unchecked((int)((uint)Cl(a) << 24 | (uint)Cl(r) << 16 | (uint)Cl(g) << 8 | (uint)Cl(b)));

        internal static double DenpaLuma(int pixel) =>
            (0.2126 * R(pixel) + 0.7152 * G(pixel) + 0.0722 * B(pixel)) / 255.0;

        private static bool DenpaHasPixels(int[] pixels)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                if ((i & 16383) == 0) CheckRenderCancellation();
                if (A(pixels[i]) != 0) return true;
            }
            return false;
        }

        private static int[] DenpaCompositeInk(int[] ink, int inkWidth, int inkHeight,
            int[] source, int width, int height)
        {
            if (inkWidth != width || inkHeight != height)
                ink = PsychResizePremultiplied(ink, inkWidth, inkHeight, width, height);
            RenderRows(width, height, (start, end) =>
            {
                for (int i = start * width; i < end * width; i++)
                {
                    if ((i & 4095) == 0) CheckRenderCancellation();
                    ink[i] = Px.Over(source[i], ink[i]);
                }
            });
            return ink;
        }

        private static int DenpaInk(int rgb, double opacity)
        {
            int alpha = Cl(255 * opacity);
            return alpha == 0 ? 0 : (rgb & 0xFFFFFF) | (alpha << 24);
        }

        private static int DenpaMixSelection(int source, int result, int coverage)
        {
            if (coverage == 0) return source;
            int from = A(source) * (255 - coverage), to = A(result) * coverage;
            int total = from + to;
            if (total == 0) return 0;
            return Pk((total + 127) / 255,
                (R(source) * from + R(result) * to) / (double)total,
                (G(source) * from + G(result) * to) / (double)total,
                (B(source) * from + B(result) * to) / (double)total);
        }

        internal static uint DenpaHash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ (uint)seed * 0xCB1AB31Fu;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h;
            }
        }

        internal static double DenpaHash01(int x, int y, int seed) => DenpaHash(x, y, seed) / 4294967296.0;

        internal static double DenpaNoise(double x, double y, int seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            double fx = x - ix, fy = y - iy;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            double a = DenpaHash01(ix, iy, seed);
            double b = DenpaHash01(ix + 1, iy, seed);
            double c = DenpaHash01(ix, iy + 1, seed);
            double d = DenpaHash01(ix + 1, iy + 1, seed);
            return DenpaMix(DenpaMix(a, b, fx), DenpaMix(c, d, fx), fy);
        }

        internal static double DenpaFbm(double x, double y, int seed, int octaves = 4)
        {
            double sum = 0, amp = 0.5, total = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += DenpaNoise(x, y, seed + i * 1013) * amp;
                total += amp;
                x = x * 2.03 + 17.17;
                y = y * 2.01 - 11.13;
                amp *= 0.5;
            }
            return sum / total;
        }

        internal static int DenpaSample(int[] source, int width, int height, double x, double y, bool clamp = true)
        {
            if (width <= 0 || height <= 0) return 0;
            if (!clamp && (x < -0.5 || y < -0.5 || x > width - 0.5 || y > height - 0.5)) return 0;
            x = DenpaClamp(x, 0, width - 1);
            y = DenpaClamp(y, 0, height - 1);
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
            double tx = x - x0, ty = y - y0;
            int p00 = source[y0 * width + x0], p10 = source[y0 * width + x1];
            int p01 = source[y1 * width + x0], p11 = source[y1 * width + x1];
            if ((p00 & p10 & p01 & p11 & AM) != AM)
            {
                double a = A(p00) * (1 - tx) * (1 - ty), b = A(p10) * tx * (1 - ty);
                double c = A(p01) * (1 - tx) * ty, d = A(p11) * tx * ty;
                double alpha = a + b + c + d;
                if (alpha <= .5) return 0;
                return DenpaPack((R(p00) * a + R(p10) * b + R(p01) * c + R(p11) * d) / alpha,
                    (G(p00) * a + G(p10) * b + G(p01) * c + G(p11) * d) / alpha,
                    (B(p00) * a + B(p10) * b + B(p01) * c + B(p11) * d) / alpha, alpha);
            }
            return DenpaPack(
                DenpaMix(DenpaMix(R(p00), R(p10), tx), DenpaMix(R(p01), R(p11), tx), ty),
                DenpaMix(DenpaMix(G(p00), G(p10), tx), DenpaMix(G(p01), G(p11), tx), ty),
                DenpaMix(DenpaMix(B(p00), B(p10), tx), DenpaMix(B(p01), B(p11), tx), ty),
                255);
        }

        internal static void DenpaSobel(int[] source, int width, int height, int x, int y, out double gx, out double gy)
        {
            int xm = Math.Max(0, x - 1), xp = Math.Min(width - 1, x + 1);
            int ym = Math.Max(0, y - 1), yp = Math.Min(height - 1, y + 1);
            double tl = DenpaLuma(source[ym * width + xm]), t = DenpaLuma(source[ym * width + x]);
            double tr = DenpaLuma(source[ym * width + xp]), l = DenpaLuma(source[y * width + xm]);
            double r = DenpaLuma(source[y * width + xp]), bl = DenpaLuma(source[yp * width + xm]);
            double b = DenpaLuma(source[yp * width + x]), br = DenpaLuma(source[yp * width + xp]);
            gx = -tl - 2 * l - bl + tr + 2 * r + br;
            gy = -tl - 2 * t - tr + bl + 2 * b + br;
        }
    }
}
