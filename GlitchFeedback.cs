using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintClone
{
    public static partial class Fx
    {
        private static int[] Feedback(int[] source, int w, int h, int passes, double mix, double zoom,
            double rotation, double drift, int key, int threshold)
        {
            if (mix == 0) return (int[])source.Clone();
            var a = new int[source.Length];
            var b = new int[source.Length];
            int[] current = source;
            int[] next = a;
            double radians = rotation * Math.PI / 180, ca = Math.Cos(radians), sa = Math.Sin(radians);
            double scale = 1 / (1 + zoom / 100), cx = (w - 1) / 2.0, cy = (h - 1) / 2.0;
            for (int pass = 0; pass < passes; pass++)
            {
                CheckRenderCancellation();
                var input = current;
                var output = next;
                RenderRows(w, h, (start, end) =>
                {
                    for (int y = start; y < end; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double dx = x - cx, dy = y - cy;
                        int sample = SamplePixel(input, w, h, cx + (dx * ca - dy * sa) * scale - drift,
                            cy + (dx * sa + dy * ca) * scale - drift * .36, true);
                        int i = y * w + x;
                        double strength = mix;
                        if (key != 0)
                        {
                            double lum = StudioY(sample);
                            double mask = key == 1 ? (lum - threshold) / (255 - threshold) : (threshold - lum) / threshold;
                            strength *= Math.Clamp(mask, 0, 1);
                        }
                        output[i] = MixPixel(input[i], sample, strength);
                    }
                });
                current = output;
                next = ReferenceEquals(next, a) ? b : a;
            }
            return current;
        }

        private static int[] Spectral(int[] source, int w, int h, int copies, double distance, double angle, double zoom, double amount)
        {
            if (amount == 0) return (int[])source.Clone();
            var transforms = new (double Cos, double Sin, double Scale, double Dx, double Dy, int Mask, double Weight)[copies];
            for (int n = 0; n < copies; n++)
            {
                double t = n + 1, r = angle * t * Math.PI / 180;
                transforms[n] = (Math.Cos(r), Math.Sin(r), Math.Pow(1 + zoom / 100, -t),
                    t * distance * Math.Cos(r), t * distance * Math.Sin(r),
                    n % 3 == 0 ? 0xFF4F73 : n % 3 == 1 ? 0x57FFA1 : 0x645DFF, amount * Math.Pow(.76, n) * .69);
            }
            double cx = (w - 1) / 2.0, cy = (h - 1) / 2.0;
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int ink = source[i];
                double dx = x - cx, dy = y - cy;
                for (int n = transforms.Length - 1; n >= 0; n--)
                {
                    var t = transforms[n];
                    int sample = SamplePixel(source, w, h, cx + (dx * t.Cos - dy * t.Sin) * t.Scale - t.Dx,
                        cy + (dx * t.Sin + dy * t.Cos) * t.Scale - t.Dy, false);
                    double weight = t.Weight * A(sample) / 255;
                    ink = MixPixel(ink, Pk(A(ink), (R(sample) + R(t.Mask)) * .5, (G(sample) + G(t.Mask)) * .5,
                        (B(sample) + B(t.Mask)) * .5), weight);
                }
                return ink;
            });
        }

        private static int[] Databend(int[] source, int w, int h, int passes, int block, int distance, double amount, int seed)
        {
            if (amount == 0 || distance == 0) return (int[])source.Clone();
            var a = new int[source.Length];
            var b = new int[source.Length];
            int[] current = source, next = a;
            int cols = (w + block - 1) / block, rows = (h + block - 1) / block;
            for (int pass = 0; pass < passes; pass++)
            {
                CheckRenderCancellation();
                var input = current;
                var output = next;
                int generationSeed = unchecked(seed + 7001 * pass);
                RenderRows(w * block, rows, (start, end) =>
                {
                    for (int by = start; by < end; by++)
                    for (int bx = 0; bx < cols; bx++)
                    {
                        double fixedPhase = Chance(seed, bx / 2, by / 2);
                        bool corrupt = .7 * fixedPhase + .3 * Chance(generationSeed, bx, by) < amount;
                        int dx = (int)(SignedNoise(seed, bx / 2, by / 2, 1) * distance * .75 +
                            SignedNoise(generationSeed, bx, by, 2) * distance * .25);
                        int dy = (int)(SignedNoise(seed, bx / 2, by / 2, 3) * distance * .55);
                        int x0 = bx * block, y0 = by * block, x1 = Math.Min(x0 + block, w), y1 = Math.Min(y0 + block, h);
                        for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            int i = y * w + x;
                            int old = input[i], reference = corrupt ? At(input, w, h, x + dx, y + dy) : old;
                            int bent = MixPixel(old, reference, corrupt ? 0.35 + .64 * amount : 0);
                            output[i] = MixPixel(bent, source[i], corrupt ? .09 + .18 * fixedPhase : .2);
                        }
                    }
                });
                current = output;
                next = ReferenceEquals(next, a) ? b : a;
            }
            return current;
        }

        private static int[] Reaction(int[] source, int w, int h, int steps, double feed, double kill,
            int simulationSide, double amount, int seed)
        {
            if (amount == 0) return (int[])source.Clone();
            double scale = Math.Min(1, (double)simulationSide / Math.Max(w, h));
            int sw = Math.Max(1, (int)Math.Round(w * scale)), sh = Math.Max(1, (int)Math.Round(h * scale));
            var u = new float[sw * sh]; var v = new float[u.Length];
            var nextU = new float[u.Length]; var nextV = new float[u.Length];
            for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
            {
                int point = At(source, w, h, x * w / sw, y * h / sh);
                double yValue = StudioY(point) / 255;
                double tile = Chance(seed, x / 4, y / 4);
                float deposit = (float)(Math.Clamp((yValue - .16) / .84, 0, 1) * (.16 + .65 * tile) + .025 * Chance(seed, x, y, 1));
                int i = y * sw + x;
                u[i] = 1 - .72f * deposit;
                v[i] = deposit;
            }
            float f = (float)feed, d = (float)(kill + feed);
            for (int step = 0; step < steps; step++)
            {
                CheckRenderCancellation();
                for (int y = 0; y < sh; y++)
                {
                    if ((y & 31) == 0) CheckRenderCancellation();
                    int prev = Cp(y - 1, sh) * sw, next = Cp(y + 1, sh) * sw, row = y * sw;
                    for (int x = 0; x < sw; x++)
                    {
                        int i = row + x, left = Cp(x - 1, sw), right = Cp(x + 1, sw);
                        float a = u[i], b = v[i], reaction = a * b * b;
                        float aDiff = u[row + left] + u[row + right] + u[prev + x] + u[next + x] - 4 * a;
                        float bDiff = v[row + left] + v[row + right] + v[prev + x] + v[next + x] - 4 * b;
                        nextU[i] = Math.Clamp(a + .19f * aDiff - reaction + f * (1 - a), 0, 1);
                        nextV[i] = Math.Clamp(b + .095f * bDiff + reaction - d * b, 0, 1);
                    }
                }
                (u, nextU) = (nextU, u);
                (v, nextV) = (nextV, v);
            }
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double px = (x + .5) * sw / w - .5, py = (y + .5) * sh / h - .5;
                int left = (int)Math.Floor(px), top = (int)Math.Floor(py);
                double fx = px - left, fy = py - top;
                int x0 = Cp(left, sw), x1 = Cp(left + 1, sw), t = Cp(top, sh) * sw, b = Cp(top + 1, sh) * sw;
                double value = (v[t + x0] * (1 - fx) + v[t + x1] * fx) * (1 - fy) +
                    (v[b + x0] * (1 - fx) + v[b + x1] * fx) * fy;
                double mask = Math.Clamp(value * 2.6, 0, 1);
                int deep = Pk(A(source[i]), 11 + 80 * mask, 19 + 140 * mask, 35 + 219 * mask);
                int coral = Pk(A(source[i]), 241, 73, 155);
                return MixPixel(source[i], MixPixel(deep, coral, Math.Max(0, (mask - .58) * 2.1)), amount);
            });
        }

        private sealed class PaletteBox
        {
            internal readonly List<(int Color, int Count)> Bins;
            internal readonly int Channel, Range, Weight;
            internal PaletteBox(List<(int Color, int Count)> bins)
            {
                Bins = bins;
                int rr = bins.Max(p => R(p.Color)) - bins.Min(p => R(p.Color));
                int gg = bins.Max(p => G(p.Color)) - bins.Min(p => G(p.Color));
                int bb = bins.Max(p => B(p.Color)) - bins.Min(p => B(p.Color));
                Range = Math.Max(rr, Math.Max(gg, bb));
                Channel = Range == rr ? 16 : Range == gg ? 8 : 0;
                Weight = bins.Sum(p => p.Count);
            }
        }

        private static int PaletteKey(int c) => ((R(c) >> 3) << 10) | ((G(c) >> 3) << 5) | (B(c) >> 3);

        private static int[] ReducePalette(int[] source, int size)
        {
            var counts = new int[32768];
            int skip = Math.Max(1, source.Length / 1_000_000);
            for (int i = 0; i < source.Length; i += skip)
            {
                if ((i & 16383) == 0) CheckRenderCancellation();
                int c = source[i];
                if (A(c) != 0) counts[PaletteKey(c)]++;
            }
            var bins = new List<(int, int)>();
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] > 0)
                {
                    int r = ((i >> 10) & 31) * 255 / 31, g = ((i >> 5) & 31) * 255 / 31, b = (i & 31) * 255 / 31;
                    bins.Add((Pk(255, r, g, b), counts[i]));
                }
            if (bins.Count == 0) return new[] { unchecked((int)0xff000000) };
            var boxes = new List<PaletteBox> { new PaletteBox(bins) };
            while (boxes.Count < size)
            {
                CheckRenderCancellation();
                int best = -1;
                double spread = 0;
                for (int i = 0; i < boxes.Count; i++)
                {
                    var item = boxes[i];
                    double importance = item.Range * Math.Sqrt(item.Weight);
                    if (item.Bins.Count > 1 && importance > spread) { best = i; spread = importance; }
                }
                if (best < 0) break;
                var box = boxes[best];
                box.Bins.Sort((a, b) => ((a.Color >> box.Channel) & 255).CompareTo((b.Color >> box.Channel) & 255));
                int half = box.Weight / 2, split = 1, count = box.Bins[0].Count;
                while (count < half && split < box.Bins.Count - 1) count += box.Bins[split++].Count;
                boxes[best] = new PaletteBox(box.Bins.GetRange(0, split));
                boxes.Add(new PaletteBox(box.Bins.GetRange(split, box.Bins.Count - split)));
            }
            return boxes.Select(box =>
            {
                long r = 0, g = 0, b = 0;
                foreach (var (color, count) in box.Bins)
                {
                    r += (long)R(color) * count; g += (long)G(color) * count; b += (long)B(color) * count;
                }
                return Pk(255, r / (double)box.Weight, g / (double)box.Weight, b / (double)box.Weight);
            }).OrderBy(c => StudioY(c)).ToArray();
        }

        private static int[] IndexDamage(int[] source, int w, int h, int size, int shift, int mode, int block, int seed)
        {
            var palette = ReducePalette(source, size);
            int n = palette.Length;
            var map = new byte[32768];
            var route = Enumerable.Range(0, n).ToArray();
            if (mode == 2)
            {
                var random = new Random(seed);
                for (int i = route.Length - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (route[i], route[j]) = (route[j], route[i]);
                }
            }
            for (int i = 0; i < map.Length; i++)
            {
                if ((i & 1023) == 0) CheckRenderCancellation();
                int r = (i >> 10) * 255 / 31, g = ((i >> 5) & 31) * 255 / 31, b = (i & 31) * 255 / 31;
                int best = int.MaxValue, index = 0;
                for (int j = 0; j < n; j++)
                {
                    int dr = r - R(palette[j]), dg = g - G(palette[j]), db = b - B(palette[j]);
                    int d = 2 * dr * dr + 4 * dg * dg + db * db;
                    if (d < best) { best = d; index = j; }
                }
                map[i] = (byte)index;
            }
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int c = source[i];
                if (A(c) == 0) return c;
                int index = map[PaletteKey(c)];
                int q = mode switch
                {
                    1 => (index ^ (int)(GlitchHash(seed, x / block, y / block) % (uint)(Math.Abs(shift) + 1))) % n,
                    2 => route[Wrap(index + shift, n)],
                    3 => Wrap(index + (int)Math.Round(Math.Sin(StudioY(c) * Math.Tau / (block + 3)) * shift), n),
                    _ => Wrap(index + (int)(SignedNoise(seed, 0, y / block) * shift), n)
                };
                return (c & AM) | (palette[q] & 0xFFFFFF);
            });
        }

        private static int[] PaletteFeedback(int[] source, int w, int h, int passes, int colors, int block, int seed)
        {
            var current = source;
            for (int pass = 0; pass < passes; pass++)
            {
                CheckRenderCancellation();
                var indexed = IndexDamage(current, w, h, colors, Math.Max(1, colors / 4), pass % 2, block, seed + pass * 947);
                var previous = current;
                current = PerPixel(source, w, h, (x, y, i) => MixPixel(MixPixel(previous[i], indexed[i], .72), source[i], .12));
            }
            return current;
        }
    }
}
