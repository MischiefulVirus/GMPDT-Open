using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PaintClone
{
    public static partial class Fx
    {
        public static readonly Effect[] Effects = CoreEffects().Concat(ExtendedEffects()).Concat(StudioEffects()).Concat(MotionIllustrationEffects()).Concat(GlitchEffects()).Concat(ExperimentalGlitches()).Concat(DenpaEffects()).Append(AdvancedDithering()).ToArray();

        static IEnumerable<Effect> ExtendedEffects()
        {
            yield return new Effect
            {
                Name = "Morphological Anti-alias", Cat = "Artistic",
                Description = "Smooth contrasting stair-step edges without blurring straight lines.",
                Ps = new[] { P("Threshold", 1, 255, 42), P("Strength %", 0, 100, 85), P("Maximum stair span", 1, 32, 12) },
                Run = (source, width, height, p) => MorphologicalAntialias.Render(source, width, height,
                    (int)p[0], (int)p[1], (int)p[2], RenderCancellation)
            };
            yield return new Effect { Name = "Dream", Cat = "Artistic", Ps = new[] { P("Softness", 1, 40, 12), P("Glow", 0, 100, 45), P("Fade", 0, 100, 20) },
                Run = (s, w, h, p) => Dream(s, w, h, (int)p[0], p[1] / 100, p[2] / 100) };
            yield return new Effect { Name = "Pastel", Cat = "Artistic", Ps = new[] { P("Softness", 1, 30, 7), P("Levels", 2, 32, 12), P("Brightness", 0, 40, 12) },
                Run = (s, w, h, p) => Pastel(s, w, h, (int)p[0], (int)p[1], p[2]) };
            yield return new Effect { Name = "Splatter", Cat = "Artistic", Ps = new[] { P("Splats", 1, 300, 70), P("Size", 1, 30, 8), P("Seed", 1, 999, 42), P("Opacity", 1, 100, 80) },
                Run = (s, w, h, p) => Splatter(s, w, h, (int)p[0], (int)p[1], (int)p[2], p[3] / 100) };

            yield return new Effect { Name = "Bokeh Blur", Cat = "Blurs", Ps = new[] { P("Radius", 1, 40, 12), P("Highlights", 100, 255, 180), P("Strength", 0, 100, 65) },
                Run = (s, w, h, p) => BokehBlur(s, w, h, (int)p[0], p[1], p[2] / 100) };
            yield return new Effect { Name = "Fragment Blur", Cat = "Blurs", Ps = new[] { P("Fragment size", 2, 80, 18), P("Distance", 1, 60, 16), P("Seed", 1, 999, 42) },
                Run = (s, w, h, p) => FragmentBlur(s, w, h, (int)p[0], (int)p[1], (int)p[2]) };
            yield return new Effect { Name = "Gradient Blocks", Cat = "Blurs", Ps = new[] { P("Block size", 2, 100, 20), P("Softness", 0, 100, 35) },
                Run = (s, w, h, p) => GradientBlocks(s, w, h, (int)p[0], p[1] / 100) };
            yield return new Effect { Name = "Sketch Blur", Cat = "Blurs", Ps = new[] { P("Radius", 1, 30, 8), P("Strength", 0, 100, 65), P("Detail", 0, 100, 45) },
                Run = (s, w, h, p) => SketchBlur(s, w, h, (int)p[0], p[1] / 100, p[2] / 100) };

            yield return new Effect { Name = "Crystalize", Cat = "Distort", Ps = new[] { P("Cell size", 4, 100, 24), P("Seed", 1, 999, 42), P("Edges", 0, 100, 35) },
                Run = (s, w, h, p) => Crystalize(s, w, h, (int)p[0], (int)p[1], p[2] / 100) };
            yield return new Effect { Name = "Dents", Cat = "Distort", Ps = new[] { P("Size", 4, 100, 24), P("Depth", -100, 100, 55), P("Softness", 0, 100, 45) },
                Run = (s, w, h, p) => Dents(s, w, h, (int)p[0], p[1] / 100, p[2] / 100) };
            yield return new Effect { Name = "Jitter", Cat = "Distort", Ps = new[] { P("Amount", 1, 100, 15), P("Coverage", 1, 100, 80), P("Seed", 1, 999, 42) },
                Run = (s, w, h, p) => Jitter(s, w, h, (int)p[0], p[1] / 100, (int)p[2]) };
            yield return new Effect { Name = "Morphology", Cat = "Distort", Ps = new[] { P("Radius", 1, 20, 3), P("Dilate / Erode", -100, 100, 60) },
                Run = (s, w, h, p) => Morphology(s, w, h, (int)p[0], p[1] / 100) };
            yield return new Effect { Name = "Stitch", Cat = "Distort", Ps = new[] { P("Spacing", 8, 80, 22), P("Width", 1, 6, 2), P("Angle", 15, 75, 45), P("Opacity", 1, 100, 65) },
                Run = (s, w, h, p) => Stitch(s, w, h, (int)p[0], (int)p[1], p[2], p[3] / 100) };
            yield return new Effect { Name = "Tile Reflection", Cat = "Distort", Ps = new[] { P("Tile size", 4, 200, 80), P("Rotation", 0, 360, 0), P("Offset", 0, 100, 0) },
                Run = (s, w, h, p) => TileReflection(s, w, h, (int)p[0], p[1], p[2] / 100) };
            yield return new Effect { Name = "Twist", Cat = "Distort", Ps = new[] { P("Amount", 1, 100, 25), P("Wavelength", 10, 300, 100), P("Angle", 0, 360, 0) },
                Run = (s, w, h, p) => Twist(s, w, h, p[0], p[1], p[2]) };

            yield return new Effect { Name = "Apply Mask", Cat = "Object", Special = "ApplyMask" };
            yield return new Effect { Name = "Bevel Object", Cat = "Object", Ps = new[] { P("Width", 1, 20, 4), P("Light", 0, 255, 225), P("Shadow", 0, 255, 35), P("Angle", 0, 360, 135) },
                Run = (s, w, h, p) => BevelObject(s, w, h, (int)p[0], p[1], p[2], p[3]) };
            yield return new Effect { Name = "Paste Alpha", Cat = "Object", Special = "PasteAlpha" };
            yield return new Effect { Name = "Trail", Cat = "Object", Ps = new[] { P("Offset X", -100, 100, 12), P("Offset Y", -100, 100, 0), P("Copies", 1, 20, 6), P("Opacity", 1, 100, 35) },
                Run = (s, w, h, p) => Trail(s, w, h, (int)p[0], (int)p[1], (int)p[2], p[3] / 100) };

            yield return new Effect { Name = "Film", Cat = "Photo", Ps = new[] { P("Intensity", 0, 100, 60), P("Grain", 0, 100, 25), P("Fade", 0, 100, 15) },
                Run = (s, w, h, p) => Film(s, w, h, p[0] / 100, p[1] / 100, p[2] / 100) };
            yield return new Effect { Name = "Glow", Cat = "Photo", Ps = new[] { P("Threshold", 80, 255, 175), P("Radius", 1, 50, 12), P("Strength", 0, 100, 60) },
                Run = (s, w, h, p) => Glow(s, w, h, p[0], (int)p[1], p[2] / 100) };
            yield return new Effect { Name = "Level Horizon / Plumb Bob", Cat = "Photo", Ps = new[] { P("Search range", 1, 30, 12), P("Correction", 0, 100, 100), P("Zoom", 100, 120, 105) },
                Run = (s, w, h, p) => AutoStraighten(s, w, h, (int)p[0], p[1] / 100, p[2] / 100) };
            yield return new Effect { Name = "Meme Maker", Cat = "Photo", Special = "Meme" };
            yield return new Effect { Name = "Red Eye Removal", Cat = "Photo", Ps = new[] { P("Threshold", 10, 100, 45), P("Amount", 0, 100, 90) },
                Run = (s, w, h, p) => RedEyeRemoval(s, w, h, p[0] / 100, p[1] / 100) };
            yield return new Effect { Name = "Remove Dust", Cat = "Photo", Ps = new[] { P("Threshold", 5, 100, 35), P("Radius", 1, 2, 1) },
                Run = (s, w, h, p) => RemoveDust(s, w, h, p[0], (int)p[1]) };
            yield return new Effect { Name = "Seam Carving - Horizontal", Cat = "Photo", Ps = new[] { P("Seams", 1, 50, 12) },
                Run = (s, w, h, p) => SeamCarve(s, w, h, (int)p[0], true) };
            yield return new Effect { Name = "Seam Carving - Vertical", Cat = "Photo", Ps = new[] { P("Seams", 1, 50, 12) },
                Run = (s, w, h, p) => SeamCarve(s, w, h, (int)p[0], false) };
            yield return new Effect { Name = "Sharpen Landscape", Cat = "Photo", Ps = new[] { P("Amount", 0, 100, 45), P("Radius", 1, 20, 3), P("Threshold", 0, 100, 8) },
                Run = (s, w, h, p) => SharpenLandscape(s, w, h, p[0] / 100, (int)p[1], p[2]) };
            yield return new Effect { Name = "Soften Portrait", Cat = "Photo", Ps = new[] { P("Radius", 1, 40, 12), P("Strength", 0, 100, 70), P("Detail", 0, 100, 25) },
                Run = (s, w, h, p) => SoftenPortrait(s, w, h, (int)p[0], p[1] / 100, p[2] / 100) };
            yield return new Effect { Name = "Straighten", Cat = "Photo", Ps = new[] { P("Angle", -45, 45, 0), P("Zoom", 100, 120, 105) },
                Run = (s, w, h, p) => RotatePixels(s, w, h, p[0], p[1] / 100) };

            yield return new Effect { Name = "Random Effect", Cat = "Uncategorized", Special = "Random" };
        }

        static int SamplePixel(int[] s, int w, int h, double x, double y, bool clamp)
        {
            if (clamp) { x = Math.Max(0, Math.Min(w - 1, x)); y = Math.Max(0, Math.Min(h - 1, y)); }
            else if (x < 0 || y < 0 || x > w - 1 || y > h - 1) return 0;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y), x1 = Math.Min(w - 1, x0 + 1), y1 = Math.Min(h - 1, y0 + 1);
            double fx = x - x0, fy = y - y0;
            int c00 = s[y0 * w + x0], c10 = s[y0 * w + x1], c01 = s[y1 * w + x0], c11 = s[y1 * w + x1];
            double a = A(c00) * (1 - fx) * (1 - fy) + A(c10) * fx * (1 - fy) + A(c01) * (1 - fx) * fy + A(c11) * fx * fy;
            if (a < .5) return 0;
            double Channel(int shift)
            {
                double sum = 0;
                sum += ((c00 >> shift) & 255) * A(c00) * (1 - fx) * (1 - fy);
                sum += ((c10 >> shift) & 255) * A(c10) * fx * (1 - fy);
                sum += ((c01 >> shift) & 255) * A(c01) * (1 - fx) * fy;
                sum += ((c11 >> shift) & 255) * A(c11) * fx * fy;
                return sum / a;
            }
            return Pk((int)(a + .5), Channel(16), Channel(8), Channel(0));
        }

        public static int[] ResizePixels(int[] s, int w, int h, int nw, int nh)
        {
            if (w == nw && h == nh) return (int[])s.Clone();
            var d = new int[nw * nh];
            for (int y = 0; y < nh; y++) for (int x = 0; x < nw; x++)
                d[y * nw + x] = SamplePixel(s, w, h, (x + .5) * w / nw - .5, (y + .5) * h / nh - .5, true);
            return d;
        }

        static int[] RotatePixels(int[] s, int w, int h, double degrees, double zoom)
        {
            if (Math.Abs(degrees) < .001 && Math.Abs(zoom - 1) < .001) return (int[])s.Clone();
            double a = degrees * Math.PI / 180, cs = Math.Cos(a), sn = Math.Sin(a), cx = w / 2.0, cy = h / 2.0;
            var d = new int[s.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                double dx = x - cx, dy = y - cy;
                d[y * w + x] = SamplePixel(s, w, h, cx + (dx * cs + dy * sn) / zoom, cy + (-dx * sn + dy * cs) / zoom, false);
            }
            return d;
        }

        static int[] Transpose(int[] s, int w, int h)
        {
            var d = new int[s.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) d[x * h + y] = s[y * w + x];
            return d;
        }

        static int[] SeamCarve(int[] s, int w, int h, int count, bool horizontal)
        {
            int cw = horizontal ? h : w, ch = horizontal ? w : h;
            var cur = horizontal ? Transpose(s, w, h) : (int[])s.Clone();
            count = Math.Max(0, Math.Min(count, cw - 1));
            var energy = new double[cw * ch];
            var cost = new double[cw * ch];
            var direction = new sbyte[cw * ch];
            var marked = new byte[cw * ch];
            for (int seam = 0; seam < count; seam++)
            {
                for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++)
                {
                    int i = y * cw + x, c = cur[i];
                    double e = A(c) / 255.0;
                    if (x + 1 < cw) e += Math.Abs(Lm(c) - Lm(cur[i + 1])) / 255 + Math.Abs(A(c) - A(cur[i + 1])) / 510.0;
                    if (y + 1 < ch) e += Math.Abs(Lm(c) - Lm(cur[i + cw])) / 255 + Math.Abs(A(c) - A(cur[i + cw])) / 510.0;
                    energy[i] = e + .0001;
                    cost[i] = energy[i];
                }
                for (int y = 1; y < ch; y++) for (int x = 0; x < cw; x++)
                {
                    int i = y * cw + x, best = (y - 1) * cw + x; sbyte dir = 0;
                    if (x > 0 && cost[best - 1] < cost[best]) { best--; dir = -1; }
                    if (x + 1 < cw && cost[best + 1] < cost[best]) { best++; dir = 1; }
                    cost[i] += cost[best]; direction[i] = dir;
                }
                int bottom = 0;
                for (int x = 1; x < cw; x++) if (cost[(ch - 1) * cw + x] < cost[(ch - 1) * cw + bottom]) bottom = x;
                Array.Clear(marked, 0, marked.Length);
                for (int y = ch - 1; y >= 0; y--) { marked[y * cw + bottom] = 1; bottom += direction[y * cw + bottom]; }
                int nw = cw - 1; var next = new int[nw * ch];
                for (int y = 0; y < ch; y++)
                {
                    int to = y * nw;
                    for (int x = 0; x < cw; x++) if (marked[y * cw + x] == 0) next[to++] = cur[y * cw + x];
                }
                cur = next; cw--;
            }
            if (horizontal) { cur = Transpose(cur, cw, ch); cw = ch; ch = cur.Length / cw; }
            return ResizePixels(cur, cw, ch, w, h);
        }

        static double DetectHorizon(int[] s, int w, int h, int range)
        {
            var gray = new double[w * h];
            for (int i = 0; i < gray.Length; i++) gray[i] = Lm(s[i]);
            int step = Math.Max(1, (int)Math.Ceiling(Math.Max(w, h) / 256.0));
            int bins = range * 8 + 1, center = range * 4;
            var scores = new double[bins];
            for (int y = step; y < h - step; y += step) for (int x = step; x < w - step; x += step)
            {
                double gx = gray[y * w + x + step] - gray[y * w + x - step];
                double gy = gray[(y + step) * w + x] - gray[(y - step) * w + x];
                double mag = Math.Sqrt(gx * gx + gy * gy);
                if (mag < 12) continue;
                double angle = Math.Atan2(gy, gx) * 180 / Math.PI - 90;
                while (angle > 90) angle -= 180;
                while (angle < -90) angle += 180;
                if (Math.Abs(angle) > range) continue;
                int bin = center + (int)Math.Round(angle * 4);
                if (bin >= 0 && bin < bins) scores[bin] += mag * mag;
            }
            for (int i = 1; i < bins - 1; i++) scores[i] = (scores[i - 1] + scores[i] * 2 + scores[i + 1]) / 4;
            int best = 0;
            for (int i = 1; i < bins; i++) if (scores[i] > scores[best]) best = i;
            return (best - center) / 4.0;
        }

        static int[] AutoStraighten(int[] s, int w, int h, int range, double correction, double zoom)
            => RotatePixels(s, w, h, -DetectHorizon(s, w, h, range) * correction, zoom);

        static int ScreenPixel(int a, int b)
        {
            int Ch(int shift) { int x = ((a >> shift) & 255), y = ((b >> shift) & 255); return 255 - (255 - x) * (255 - y) / 255; }
            return Pk(Math.Max(A(a), A(b)), Ch(16), Ch(8), Ch(0));
        }

        static int[] Dream(int[] s, int w, int h, int radius, double glowAmount, double fade)
        {
            var bl = Blur(s, w, h, radius); var hi = new int[s.Length]; var d = new int[s.Length];
            for (int i = 0; i < s.Length; i++) { int c = bl[i]; double t = Math.Max(0, (Lm(c) - 110) / 145.0); hi[i] = Pk(A(c), R(c) * t, G(c) * t, B(c) * t); }
            var bloom = Blur(hi, w, h, Math.Max(2, radius));
            for (int i = 0; i < s.Length; i++)
            {
                int c = Px.Lerp(s[i], bl[i], (int)(fade * 150)); c = ScreenPixel(c, Px.Lerp(0, bloom[i], (int)(glowAmount * 255)));
                d[i] = Px.Lerp(c, Pk(A(c), 244, 230, 250), (int)(fade * 45));
            }
            return d;
        }

        static int[] Pastel(int[] s, int w, int h, int radius, int levels, double brightness)
        {
            var bl = Blur(s, w, h, radius); var d = new int[s.Length]; int n = Math.Max(2, levels) - 1;
            for (int i = 0; i < s.Length; i++)
            {
                int c = bl[i]; int Q(int v) => Cl(Math.Round(v / 255.0 * n) * 255.0 / n + brightness * 2.55);
                int paper = 242 + (int)(Hash2(19, i % w, i / w) * 10);
                d[i] = Pk(A(c), Q(R(c)) * .82 + paper * .18, Q(G(c)) * .82 + paper * .18, Q(B(c)) * .82 + paper * .18);
            }
            return d;
        }

        static double Hash2(int seed, int x, int y)
        {
            uint n = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
            n = (n ^ (n >> 13)) * 1274126177u; n ^= n >> 16;
            return (n & 0x7FFFFFFF) / (double)0x7FFFFFFF;
        }

        static void PaintSplat(int[] d, int w, int h, int cx, int cy, int radius, int color, double opacity, double phase)
        {
            int x0 = Math.Max(0, cx - radius - 1), x1 = Math.Min(w - 1, cx + radius + 1), y0 = Math.Max(0, cy - radius - 1), y1 = Math.Min(h - 1, cy + radius + 1);
            int alpha = Cl(A(color) * opacity);
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                double dx = x - cx, dy = y - cy, dist = Math.Sqrt(dx * dx + dy * dy), angle = Math.Atan2(dy, dx);
                double edge = radius * (.76 + .24 * Math.Sin(angle * 5 + phase));
                if (dist <= edge) d[y * w + x] = Px.Over(d[y * w + x], Pk(alpha, R(color), G(color), B(color)));
            }
        }

        static int[] Splatter(int[] s, int w, int h, int count, int size, int seed, double opacity)
        {
            var d = (int[])s.Clone(); var rnd = new Random(seed);
            for (int i = 0; i < count; i++)
            {
                int x = rnd.Next(w), y = rnd.Next(h), r = Math.Max(1, (int)(size * (.35 + rnd.NextDouble() * .9)));
                int c = s[y * w + x];
                if (A(c) < 20) c = FromHsl(rnd.NextDouble() * 360, .65, .55);
                double lift = .75 + rnd.NextDouble() * .5;
                c = Pk(255, R(c) * lift, G(c) * lift, B(c) * lift);
                PaintSplat(d, w, h, x, y, r, c, opacity, rnd.NextDouble() * Math.PI * 2);
                for (int j = 0; j < 3; j++)
                {
                    double a = rnd.NextDouble() * Math.PI * 2, distance = r * (1.2 + rnd.NextDouble() * 2.2);
                    PaintSplat(d, w, h, x + (int)Math.Round(Math.Cos(a) * distance), y + (int)Math.Round(Math.Sin(a) * distance), Math.Max(1, r / 4), c, opacity, a);
                }
            }
            return d;
        }

        static int[] BokehBlur(int[] s, int w, int h, int radius, double threshold, double strength)
        {
            var bl = Blur(s, w, h, radius); var hi = new int[s.Length];
            for (int i = 0; i < s.Length; i++) { int c = s[i]; double t = Math.Max(0, (Lm(c) - threshold) / Math.Max(1, 255 - threshold)); hi[i] = Pk(A(c), R(c) * t, G(c) * t, B(c) * t); }
            var bloom = Blur(hi, w, h, Math.Max(2, radius * 2)); var d = new int[s.Length];
            for (int i = 0; i < s.Length; i++) d[i] = ScreenPixel(bl[i], Px.Lerp(0, bloom[i], (int)(strength * 255)));
            return d;
        }

        static int[] FragmentBlur(int[] s, int w, int h, int cell, int distance, int seed)
        {
            int gw = (w + cell - 1) / cell + 2, gh = (h + cell - 1) / cell + 2;
            var angles = new double[gw * gh];
            for (int i = 0; i < angles.Length; i++) angles[i] = Hash2(seed, i % gw, i / gw) * Math.PI * 2;
            var d = new int[s.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                double a = angles[(y / cell) * gw + x / cell]; long aa = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                for (int k = -2; k <= 2; k++)
                {
                    int c = SamplePixel(s, w, h, x + Math.Cos(a) * distance * k / 2, y + Math.Sin(a) * distance * k / 2, true);
                    aa += A(c); rr += R(c) * A(c); gg += G(c) * A(c); bb += B(c) * A(c); n++;
                }
                int avg = aa == 0 ? 0 : Pk(aa / n, rr / aa, gg / aa, bb / aa);
                d[y * w + x] = Px.Lerp(s[y * w + x], avg, 185);
            }
            return d;
        }

        static int[] GradientBlocks(int[] s, int w, int h, int size, double softness)
        {
            var d = new int[s.Length];
            for (int by = 0; by < h; by += size) for (int bx = 0; bx < w; bx += size)
            {
                int xe = Math.Min(w, bx + size), ye = Math.Min(h, by + size); long aa = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++) { int c = s[y * w + x]; aa += A(c); rr += R(c) * A(c); gg += G(c) * A(c); bb += B(c) * A(c); n++; }
                int avg = aa == 0 ? 0 : Pk(aa / n, rr / aa, gg / aa, bb / aa);
                for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++)
                {
                    double tx = (x - bx + .5) / size, ty = (y - by + .5) / size;
                    double shade = 1 + (tx - ty) * .22 * (1 - softness) + (Lm(avg) / 255 - .5) * .18;
                    d[y * w + x] = Pk(A(avg), R(avg) * shade, G(avg) * shade, B(avg) * shade);
                }
            }
            if (softness <= 0) return d;
            var blurred = Blur(d, w, h, Math.Max(1, size / 5));
            for (int i = 0; i < d.Length; i++) d[i] = Px.Lerp(d[i], blurred[i], Cl(softness * 255));
            return d;
        }

        static int[] SketchBlur(int[] s, int w, int h, int radius, double strength, double detail)
        {
            var bl = Blur(s, w, h, radius); var d = new int[s.Length];
            double L(int[] a, int x, int y) => Lm(a[Cp(y, h) * w + Cp(x, w)]);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x, c = bl[i]; double gx = L(bl, x + 1, y) - L(bl, x - 1, y), gy = L(bl, x, y + 1) - L(bl, x, y - 1);
                double edge = Math.Min(1, Math.Sqrt(gx * gx + gy * gy) / (70 - detail * 45));
                double gray = Lm(c) * .88 + 12, paper = gray * (1 - edge * strength) + 244 * edge * strength;
                d[i] = Pk(A(c), paper * .93 + R(c) * .07, paper * .96 + G(c) * .04, paper + B(c) * .04);
            }
            return d;
        }

        static int[] Crystalize(int[] s, int w, int h, int cell, int seed, double edges)
        {
            int gw = (w + cell - 1) / cell + 2, gh = (h + cell - 1) / cell + 2;
            var sx = new int[gw * gh]; var sy = new int[gw * gh]; var rnd = new Random(seed);
            for (int gy = 0; gy < gh; gy++) for (int gx = 0; gx < gw; gx++)
            { int i = gy * gw + gx; sx[i] = gx * cell + (int)((.15 + rnd.NextDouble() * .7) * cell); sy[i] = gy * cell + (int)((.15 + rnd.NextDouble() * .7) * cell); }
            var d = new int[s.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int gx = x / cell, gy = y / cell, nearest = 0; double d1 = double.MaxValue, d2 = double.MaxValue;
                for (int yy = gy - 1; yy <= gy + 1; yy++) for (int xx = gx - 1; xx <= gx + 1; xx++)
                {
                    int si = (yy + 1) * gw + xx + 1; double dd = (x - sx[si]) * (x - sx[si]) + (y - sy[si]) * (y - sy[si]);
                    if (dd < d1) { d2 = d1; d1 = dd; nearest = si; } else if (dd < d2) d2 = dd;
                }
                int c = s[Cp(sy[nearest], h) * w + Cp(sx[nearest], w)];
                double border = 1 - Math.Min(1, (d2 - d1) / (cell * cell * .08));
                double facet = 1 + (sx[nearest] - x) / (double)Math.Max(1, cell) * .08 - (sy[nearest] - y) / (double)Math.Max(1, cell) * .05;
                double shade = facet * (1 - border * edges * .48);
                d[y * w + x] = Pk(A(c), R(c) * shade, G(c) * shade, B(c) * shade);
            }
            return d;
        }

        static int[] Dents(int[] s, int w, int h, int size, double depth, double softness)
        {
            var d = new int[s.Length]; double radius = size * (.3 + softness * .35);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                double cx = (Math.Floor(x / (double)size) + .5) * size, cy = (Math.Floor(y / (double)size) + .5) * size;
                double dx = x - cx, dy = y - cy, r = Math.Sqrt(dx * dx + dy * dy);
                double t = Math.Max(0, 1 - r / Math.Max(1, radius)), profile = Math.Pow(t, 1.4 + softness);
                int c = SamplePixel(s, w, h, x - dx / Math.Max(1, r) * depth * size * .22 * profile, y - dy / Math.Max(1, r) * depth * size * .22 * profile, true);
                double shade = 1 - depth * profile * .38 + Math.Max(0, .5 - r / Math.Max(1, radius)) * depth * .08;
                d[y * w + x] = Pk(A(c), R(c) * shade, G(c) * shade, B(c) * shade);
            }
            return d;
        }

        static int[] Jitter(int[] s, int w, int h, int amount, double coverage, int seed)
        {
            var d = new int[s.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (Hash2(seed, x, y) > coverage) { d[i] = s[i]; continue; }
                int dx = (int)Math.Round((Hash2(seed + 1, x, y) * 2 - 1) * amount), dy = (int)Math.Round((Hash2(seed + 2, x, y) * 2 - 1) * amount);
                d[i] = s[Cp(y + dy, h) * w + Cp(x + dx, w)];
            }
            return d;
        }

        static int[] ExtremeChannel(int[] s, int w, int h, int radius, bool maximum)
        {
            int n = w * h, span = Math.Max(w, h); var tmp = new int[n]; var d = new int[n]; var queue = new int[span];
            for (int y = 0; y < h; y++)
            {
                int head = 0, tail = 0, row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int add = x + radius;
                    if (add < w)
                    {
                        while (tail > head && (maximum ? s[row + queue[tail - 1]] <= s[row + add] : s[row + queue[tail - 1]] >= s[row + add])) tail--;
                        queue[tail++] = add;
                    }
                    while (head < tail && queue[head] < x - radius) head++;
                    tmp[row + x] = s[row + queue[head]];
                }
            }
            for (int x = 0; x < w; x++)
            {
                int head = 0, tail = 0;
                for (int y = 0; y < h; y++)
                {
                    int add = y + radius;
                    if (add < h)
                    {
                        int idx = add * w + x;
                        while (tail > head && (maximum ? tmp[queue[tail - 1] * w + x] <= tmp[idx] : tmp[queue[tail - 1] * w + x] >= tmp[idx])) tail--;
                        queue[tail++] = add;
                    }
                    while (head < tail && queue[head] < y - radius) head++;
                    d[y * w + x] = tmp[queue[head] * w + x];
                }
            }
            return d;
        }

        static int[] Morphology(int[] s, int w, int h, int radius, double amount)
        {
            if (Math.Abs(amount) < .001) return (int[])s.Clone();
            bool max = amount > 0; int blend = Cl(Math.Abs(amount) * 255);
            var ar = ExtremeChannel(Map(s, A), w, h, radius, max); var rr = ExtremeChannel(Map(s, R), w, h, radius, max);
            var gg = ExtremeChannel(Map(s, G), w, h, radius, max); var bb = ExtremeChannel(Map(s, B), w, h, radius, max);
            var d = new int[s.Length];
            for (int i = 0; i < s.Length; i++) d[i] = Px.Lerp(s[i], Pk(ar[i], rr[i], gg[i], bb[i]), blend);
            return d;
        }

        static int[] Stitch(int[] s, int w, int h, int spacing, int width, double angle, double opacity)
        {
            using var bmp = Px.Make(w, h); var px = (int[])s.Clone();
            for (int i = 0; i < px.Length; i++) px[i] = Px.Lerp(px[i], Pk(A(px[i]), 25, 24, 28), 45);
            Px.Set(bmp, px);
            using var g = Graphics.FromImage(bmp); g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(Cl(opacity * 220), 235, 226, 213), width) { DashStyle = DashStyle.Dash, DashPattern = new float[] { 4, 3 } };
            double slope = Math.Tan(angle * Math.PI / 180), diag = Math.Sqrt(w * w + h * h), step = spacing * Math.Sqrt(1 + slope * slope);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                double m = slope * sign;
                double lo = Math.Min(0, Math.Min(h - m * w, Math.Min(m * h, h + m * w)));
                double hi = Math.Max(0, Math.Max(h - m * w, Math.Max(m * h, h + m * w)));
                for (double b = lo; b <= hi; b += step) g.DrawLine(pen, (float)-diag, (float)(b - m * diag), (float)(w + diag), (float)(b + m * (w + diag)));
            }
            return Px.Get(bmp);
        }

        static int[] TileReflection(int[] s, int w, int h, int size, double degrees, double offset)
        {
            double a = degrees * Math.PI / 180, cs = Math.Cos(a), sn = Math.Sin(a), cx = w / 2.0, cy = h / 2.0;
            int shift = (int)(size * offset); var d = new int[s.Length];
            double Reflect(double v) { double m = ((v % (2 * size)) + 2 * size) % (2 * size); return m <= size ? m : 2 * size - m; }
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                double dx = x - cx, dy = y - cy, rx = dx * cs + dy * sn, ry = -dx * sn + dy * cs;
                d[y * w + x] = s[Cp((int)Math.Round(cy + Reflect(ry)), h) * w + Cp((int)Math.Round(cx + Reflect(rx + shift)), w)];
            }
            return d;
        }

        static int[] Twist(int[] s, int w, int h, double amount, double wavelength, double degrees)
        {
            double a = degrees * Math.PI / 180, cs = Math.Cos(a), sn = Math.Sin(a); var d = new int[s.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                double projection = x * cs + y * sn, wave = Math.Sin(projection * Math.PI * 2 / wavelength) * amount;
                d[y * w + x] = SamplePixel(s, w, h, x - sn * wave, y + cs * wave, true);
            }
            return d;
        }

        static int[] BevelObject(int[] s, int w, int h, int width, double light, double shadow, double degrees)
        {
            var alpha = BlurAlpha(s, w, h, width); var d = new int[s.Length];
            double a = degrees * Math.PI / 180, lx = Math.Cos(a), ly = Math.Sin(a);
            double Al(int x, int y) => alpha[Cp(y, h) * w + Cp(x, w)];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x, c = s[i]; if (A(c) == 0) { d[i] = c; continue; }
                double gx = Al(x + 1, y) - Al(x - 1, y), gy = Al(x, y + 1) - Al(x, y - 1), mag = Math.Sqrt(gx * gx + gy * gy);
                double edge = Math.Min(1, (255 - alpha[i]) / 45), dot = mag < .001 ? 0 : (gx * lx + gy * ly) / mag;
                double k = dot * edge;
                double target = k >= 0 ? light : shadow, mix = Math.Min(1, Math.Abs(k) * .65);
                d[i] = Pk(A(c), R(c) * (1 - mix) + target * mix, G(c) * (1 - mix) + target * mix, B(c) * (1 - mix) + target * mix);
            }
            return d;
        }

        static int[] Trail(int[] s, int w, int h, int dx, int dy, int copies, double opacity)
        {
            var d = new int[s.Length];
            for (int k = copies; k >= 1; k--)
            {
                double alpha = opacity * (1 - k / (double)(copies + 1));
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int sx = x - dx * k, sy = y - dy * k;
                    if ((uint)sx >= (uint)w || (uint)sy >= (uint)h) continue;
                    int c = s[sy * w + sx]; d[y * w + x] = Px.Over(d[y * w + x], Pk(Cl(A(c) * alpha), R(c), G(c), B(c)));
                }
            }
            for (int i = 0; i < s.Length; i++) d[i] = Px.Over(d[i], s[i]);
            return d;
        }

        static int[] Film(int[] s, int w, int h, double intensity, double grain, double fade)
        {
            var bl = Blur(s, w, h, 3); var hi = new int[s.Length]; var rnd = new Random(731); var d = new int[s.Length];
            for (int i = 0; i < s.Length; i++) { int c = s[i]; double t = Math.Max(0, (Lm(c) - 150) / 105); hi[i] = Pk(A(c), 255 * t, 210 * t, 150 * t); }
            var bloom = Blur(hi, w, h, 5);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x, c = ScreenPixel(s[i], Px.Lerp(0, bloom[i], (int)(intensity * 70)));
                double l = Lm(c) / 255.0, shadow = 1 - l, highlight = l;
                double r = R(c) * (1 - shadow * .10 * intensity) + highlight * 12 * intensity;
                double g = G(c) * (1 + shadow * .035 * intensity) + highlight * 3 * intensity;
                double b = B(c) * (1 + shadow * .14 * intensity) - highlight * 10 * intensity;
                double noise = (rnd.NextDouble() - .5) * grain * 34;
                d[i] = Pk(A(c), (r * (1 - fade * .18) + 255 * fade * .10 + noise), g * (1 - fade * .18) + 248 * fade * .10 + noise, b * (1 - fade * .18) + 240 * fade * .10 + noise);
            }
            return d;
        }

        static int[] Glow(int[] s, int w, int h, double threshold, int radius, double strength)
        {
            var hi = new int[s.Length];
            for (int i = 0; i < s.Length; i++) { int c = s[i]; double t = Math.Max(0, (Lm(c) - threshold) / Math.Max(1, 255 - threshold)); hi[i] = Pk(A(c), R(c) * t, G(c) * t, B(c) * t); }
            var bl = Blur(hi, w, h, radius); var d = new int[s.Length];
            for (int i = 0; i < s.Length; i++) d[i] = ScreenPixel(s[i], Px.Lerp(0, bl[i], (int)(strength * 255)));
            return d;
        }

        static int[] RedEyeRemoval(int[] s, int w, int h, double threshold, double amount)
        {
            var d = (int[])s.Clone(); double limit = threshold * 100;
            for (int i = 0; i < s.Length; i++)
            {
                int c = s[i]; double r = R(c), g = G(c), b = B(c), excess = r - Math.Max(g, b);
                if (r < 55 || excess < limit || r < g * 1.25 || r < b * 1.15) continue;
                double replacement = Math.Max(g, b) * .72 + Lm(c) * .28;
                d[i] = Px.Lerp(c, Pk(A(c), replacement, replacement, replacement), Cl(amount * 255));
            }
            return d;
        }

        static int[] RemoveDust(int[] s, int w, int h, double threshold, int radius)
        {
            var med = MedianFilter(s, w, h, radius); var d = (int[])s.Clone(); double limit = threshold * 2.55, spreadLimit = threshold * 4.2;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x; if (Math.Abs(Lm(s[i]) - Lm(med[i])) < limit) continue;
                double min = 255, max = 0;
                for (int yy = Math.Max(0, y - radius); yy <= Math.Min(h - 1, y + radius); yy++) for (int xx = Math.Max(0, x - radius); xx <= Math.Min(w - 1, x + radius); xx++)
                { double l = Lm(s[yy * w + xx]); min = Math.Min(min, l); max = Math.Max(max, l); }
                if (max - min < spreadLimit) d[i] = med[i];
            }
            return d;
        }

        static int[] SharpenLandscape(int[] s, int w, int h, double amount, int radius, double threshold)
        {
            var near = Blur(s, w, h, radius); var far = Blur(s, w, h, radius + 4); var d = new int[s.Length];
            for (int i = 0; i < s.Length; i++)
            {
                int c = s[i]; double high = Lm(c) - Lm(near[i]), local = Lm(near[i]) - Lm(far[i]);
                double k = Math.Sign(high) * Math.Max(0, Math.Abs(high) - threshold * 1.2) * amount * 1.8;
                d[i] = Pk(A(c), R(c) + k * .8 + local * amount * .25, G(c) + k + local * amount * .3, B(c) + k * .65 + local * amount * .2);
            }
            return d;
        }

        static int[] SoftenPortrait(int[] s, int w, int h, int radius, double strength, double detail)
        {
            var bl = Blur(s, w, h, radius); var d = new int[s.Length]; double limit = 12 + detail * 65;
            double L(int[] a, int x, int y) => Lm(a[Cp(y, h) * w + Cp(x, w)]);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x, c = s[i]; double r = R(c), g = G(c), b = B(c);
                bool skin = r > g && g > b && r - b > 12 && r - g < 90 && r < 250;
                double edge = Math.Abs(L(s, x + 1, y) - L(s, x - 1, y)) + Math.Abs(L(s, x, y + 1) - L(s, x, y - 1));
                double keep = Math.Min(1, edge / limit);
                d[i] = Px.Lerp(c, bl[i], (int)(strength * (skin ? 1 : .35) * (1 - keep) * 255));
            }
            return d;
        }

        public static int[] PasteAlpha(int[] source, int[] pasted, int w, int h, int pw, int ph, int ox, int oy, bool invert)
        {
            var d = (int[])source.Clone();
            for (int y = Math.Max(0, oy); y < Math.Min(h, oy + ph); y++) for (int x = Math.Max(0, ox); x < Math.Min(w, ox + pw); x++)
            {
                int i = y * w + x, a = A(pasted[(y - oy) * pw + x - ox]); if (invert) a = 255 - a;
                d[i] = (d[i] & 0xFFFFFF) | (a << 24);
            }
            return d;
        }

        public static int[] AddMemeText(int[] s, int w, int h, string top, string bottom, double fontSize, double stroke)
        {
            using var bmp = Px.Make(w, h); Px.Set(bmp, s);
            using var g = Graphics.FromImage(bmp); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var scratch = new Bitmap(1, 1);
            using var measure = Graphics.FromImage(scratch);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            void Caption(string text, bool atTop)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                text = text.ToUpperInvariant(); float size = (float)Math.Max(4, Math.Min(fontSize, h * .28));
                while (size > 8)
                {
                    using var f = new Font("Arial Black", size, FontStyle.Bold, GraphicsUnit.Pixel);
                    if (measure.MeasureString(text, f, w - 32, format).Width <= w - 28) break;
                    size *= .94f;
                }
                using var font = new Font("Arial Black", size, FontStyle.Bold, GraphicsUnit.Pixel);
                var bounds = new RectangleF(12, atTop ? 8 : h - size * 1.35f - 8, w - 24, size * 1.35f);
                using var path = new GraphicsPath();
                path.AddString(text, font.FontFamily, (int)font.Style, size, bounds, format);
                if (stroke > 0) using (var outline = new Pen(Color.Black, (float)stroke) { LineJoin = LineJoin.Round }) g.DrawPath(outline, path);
                using var brush = new SolidBrush(Color.White); g.FillPath(brush, path);
            }
            Caption(top, true); Caption(bottom, false);
            return Px.Get(bmp);
        }

        public static int[] ApplySelectionMask(int[] s, int w, int h, byte[] selection, double threshold, double softness, bool invert)
        {
            var maskPixels = new int[s.Length];
            for (int i = 0; i < maskPixels.Length; i++) maskPixels[i] = Pk(selection?[i] ?? 0, 255, 255, 255);
            if (softness > 0) { var blurred = Blur(maskPixels, w, h, (int)Math.Ceiling(softness)); for (int i = 0; i < maskPixels.Length; i++) maskPixels[i] = Pk(A(blurred[i]), 255, 255, 255); }
            var d = new int[s.Length];
            for (int i = 0; i < s.Length; i++)
            {
                double coverage;
                if (softness <= 0) coverage = A(maskPixels[i]) >= threshold ? 255 : 0;
                else coverage = Math.Max(0, Math.Min(255, (A(maskPixels[i]) - threshold + softness * 2) / (softness * 4) * 255));
                if (invert) coverage = 255 - coverage;
                d[i] = (s[i] & 0xFFFFFF) | ((A(s[i]) * Cl(coverage) / 255) << 24);
            }
            return d;
        }
    }
}
