using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintClone
{
    public static partial class Fx
    {
        private static int[] SortPixels(int[] source, int w, int h, int low, int high, int axis,
            int mode, int order, int protect)
        {
            if (low > high) (low, high) = (high, low);
            var output = (int[])source.Clone();
            bool Eligible(int index)
            {
                int c = source[index];
                float y = StudioY(c);
                return A(c) != 0 && y >= low && y <= high &&
                    (protect == 0 || LumaGradient(source, w, h, index % w, index / w) < 260 - 2.44 * protect);
            }

            if (axis < 2)
            {
                int lines = axis == 0 ? h : w, length = axis == 0 ? w : h, stride = axis == 0 ? 1 : w;
                RenderRows(length, lines, (start, end) =>
                {
                    var buffer = new ulong[length];
                    for (int line = start; line < end; line++)
                    {
                        int origin = axis == 0 ? line * w : line;
                        int i = 0, run = line;
                        while (i < length)
                        {
                            if (!Eligible(origin + i * stride)) { i++; continue; }
                            int first = i;
                            bool reverse = order == 1 || order == 2 && (run++ & 1) != 0;
                            while (i < length && Eligible(origin + i * stride))
                            {
                                buffer[i - first] = SortKey(source[origin + i * stride], i - first, mode, reverse);
                                i++;
                            }
                            Array.Sort(buffer, 0, i - first);
                            for (int j = first; j < i; j++) output[origin + j * stride] = (int)buffer[j - first];
                        }
                    }
                });
                return output;
            }

            // One record per image pixel. Sorting by ring/ray and then position makes
            // the paths disjoint, even at the center and on non-square canvases.
            const int pixelBits = 29, positionBits = 20;
            const ulong mask = (1u << pixelBits) - 1u;
            const int pathShift = pixelBits + positionBits;
            var paths = new ulong[source.Length];
            double cx = (w - 1) / 2.0, cy = (h - 1) / 2.0, max = Math.Max(1, Math.Sqrt(cx * cx + cy * cy));
            int rays = Math.Clamp((int)max, 24, 16384);
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++)
                for (int x = 0; x < w; x++)
                {
                    double dx = x - cx, dy = y - cy, radius = Math.Sqrt(dx * dx + dy * dy);
                    double angle = (Math.Atan2(dy, dx) + Math.PI) / (2 * Math.PI);
                    int group = axis == 2 ? (int)radius : Math.Min(rays - 1, (int)(angle * rays));
                    int position = (int)((axis == 2 ? angle : radius / max) * ((1 << positionBits) - 1));
                    int index = y * w + x;
                    paths[index] = ((ulong)group << pathShift) | ((ulong)position << pixelBits) | (uint)index;
                }
            });
            CheckRenderCancellation();
            Array.Sort(paths);
            CheckRenderCancellation();
            var radialBuffer = new ulong[256];
            for (int i = 0, segment = 0; i < paths.Length;)
            {
                if ((i & 4095) == 0) CheckRenderCancellation();
                if (!Eligible((int)(paths[i] & mask))) { i++; continue; }
                ulong group = paths[i] >> pathShift;
                int first = i;
                bool reverse = order == 1 || order == 2 && (segment++ & 1) != 0;
                while (i < paths.Length && (paths[i] >> pathShift) == group && Eligible((int)(paths[i] & mask)))
                {
                    int offset = i - first;
                    if (offset == radialBuffer.Length) Array.Resize(ref radialBuffer, radialBuffer.Length * 2);
                    radialBuffer[offset] = SortKey(source[(int)(paths[i] & mask)], offset, mode, reverse);
                    i++;
                }
                Array.Sort(radialBuffer, 0, i - first);
                for (int j = first; j < i; j++) output[(int)(paths[j] & mask)] = (int)radialBuffer[j - first];
            }
            return output;
        }

        private static ulong SortKey(int color, int index, int mode, bool reverse)
        {
            int key;
            if (mode is 1 or 2)
            {
                ToHsl(color, out double hue, out double saturation, out _);
                key = mode == 1 ? (int)(hue * 10) : (int)(saturation * 4095);
            }
            else key = mode == 3 ? R(color) * 16 : mode == 4 ? A(color) * 16 : (int)(StudioY(color) * 16);
            if (reverse) key = 4095 - key;
            return ((ulong)(((uint)key << 20) | (uint)index) << 32) | (uint)color;
        }

        private static int[] BitDamage(int[] source, int w, int h, int startBit, int count, int mode, double amount, int seed)
        {
            int mask = ((1 << Math.Min(8 - startBit, count)) - 1) << startBit;
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int original = source[i], result = original & AM;
                int shift = 1 + startBit % 7;
                for (int c = 0; c < 3; c++)
                {
                    int v = (original >> (8 * c)) & 255;
                    if (Chance(seed, x, y, c) < amount)
                    {
                        int nextChannel = (original >> (8 * ((c + 1) % 3))) & 255;
                        v = mode switch
                        {
                            0 => v ^ mask,
                            1 => v & ~mask,
                            2 => v | mask,
                            3 => (v & ~mask) | (((v << shift) | (v >> (8 - shift))) & mask),
                            _ => (v & ~mask) | (nextChannel & mask)
                        };
                    }
                    result |= v << (c * 8);
                }
                return result;
            });
        }

        private static int[] ByteDatabend(int[] source, int w, int h, int packet, int distance, int mode, double amount, int seed)
        {
            if (distance == 0 || amount == 0) return (int[])source.Clone();
            long length = source.LongLength * 3;
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int composed = source[i] & AM;
                for (int channel = 0; channel < 3; channel++)
                {
                    long index = (long)i * 3 + channel;
                    int group = (int)(index / packet), position = (int)(index % packet);
                    long mapped = index;
                    if (Chance(seed, group / 2, 0) < amount)
                    {
                        int delta = 1 + (int)(GlitchHash(seed, group, 0, 1) % (uint)distance);
                        mapped = mode switch
                        {
                            1 => Math.Max(0L, (long)group * packet - delta - packet) + position,
                            2 => index + (long)(y + 1) * delta,
                            3 => index ^ 1,
                            _ => index + delta
                        };
                    }
                    mapped %= length;
                    int donor = source[(int)(mapped / 3)];
                    int value = (donor >> ((2 - (int)(mapped % 3)) * 8)) & 255;
                    composed |= value << ((2 - channel) * 8);
                }
                return composed;
            });
        }

        private static int[] PermuteTiles(int[] source, int w, int h, int block, int mode, double amount, int seed)
        {
            int bw = mode == 2 ? w : block, bh = mode == 3 ? h : block;
            int cols = (w + bw - 1) / bw, rows = (h + bh - 1) / bh;
            int count = cols * rows;
            var targets = Enumerable.Range(0, count).ToArray();
            if (mode != 1)
            {
                // Only exchange tiles of identical dimensions. Odd image sizes remain permutations.
                var groups = new Dictionary<(int, int), List<int>>();
                for (int j = 0; j < count; j++)
                {
                    if ((j & 4095) == 0) CheckRenderCancellation();
                    if (Chance(seed, j, 0) >= amount) continue;
                    int x = j % cols * bw, y = j / cols * bh;
                    var key = (Math.Min(bw, w - x), Math.Min(bh, h - y));
                    if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new List<int>());
                    group.Add(j);
                }
                var random = new Random(seed);
                foreach (var group in groups.Values)
                {
                    for (int j = group.Count - 1; j > 0; j--)
                    {
                        int a = group[j], b = group[random.Next(j + 1)];
                        (targets[a], targets[b]) = (targets[b], targets[a]);
                    }
                }
            }

            var output = new int[source.Length];
            RenderRows(w * Math.Min(bh, h), rows, (start, end) =>
            {
                for (int by = start; by < end; by++)
                for (int bx = 0; bx < cols; bx++)
                {
                    int left = bx * bw, top = by * bh, width = Math.Min(bw, w - left), height = Math.Min(bh, h - top);
                    int tile = by * cols + bx, target = targets[tile], pixels = width * height;
                    int rx = target % cols * bw, ry = target / cols * bh;
                    bool within = mode == 1 && pixels > 1 && Chance(seed, bx, by) < amount;
                    if (!within)
                    {
                        for (int y = 0; y < height; y++)
                            Array.Copy(source, (ry + y) * w + rx, output, (top + y) * w + left, width);
                        continue;
                    }
                    int a = 1 + (int)(GlitchHash(seed, bx, by, 1) % (uint)(pixels - 1));
                    while (Gcd(a, pixels) != 1) a++;
                    int b = 1 + (int)(GlitchHash(seed, bx, by, 2) % (uint)(pixels - 1));
                    for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int j = (a * (y * width + x) + b) % pixels;
                        output[(top + y) * w + left + x] = source[(top + j / width) * w + left + j % width];
                    }
                }
            });
            return output;

            static int Gcd(int a, int b)
            {
                while (b != 0) (a, b) = (b, a % b);
                return a;
            }
        }

        private static int[] Overflow(int[] source, int w, int h, double gain, double period, int mode, int seed)
        {
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int result = source[i] & AM;
                double carrier = Math.Sin((x * .65 + y) * Math.Tau / period);
                for (int k = 0; k < 3; k++)
                {
                    int v = (source[i] >> (8 * k)) & 255;
                    int partner = (source[i] >> (8 * ((k + 1) % 3))) & 255;
                    int pattern = (int)(carrier * (35 + k * 21) + 28 * SignedNoise(seed, x / 8, y / 8, k));
                    int q = mode switch
                    {
                        1 => (int)(v - partner * gain) + pattern,
                        2 => (int)(v * gain) ^ pattern,
                        _ => (int)(v * gain) + pattern
                    };
                    result |= (q & 255) << (8 * k);
                }
                return result;
            });
        }

        private static int[] WaveletDamage(int[] source, int w, int h, int levels, int band, double amount, int mode, int seed)
        {
            if (amount == 0) return (int[])source.Clone();
            var plane = new float[source.Length];
            RenderRows(w, h, (start, end) =>
            {
                for (int i = start * w; i < end * w; i++) plane[i] = StudioY(source[i]);
            });
            var dimensions = new List<(int W, int H)>();
            int width = w, height = h;
            for (int l = 0; l < levels && (width > 1 || height > 1); l++)
            {
                CheckRenderCancellation();
                dimensions.Add((width, height));
                Axis(width, height, false, false);
                Axis(width, height, true, false);
                width = (width + 1) / 2;
                height = (height + 1) / 2;
            }
            for (int l = dimensions.Count - 1; l >= 0; l--)
            {
                CheckRenderCancellation();
                int phase = l;
                (int xSize, int ySize) = dimensions[l];
                int lowW = (xSize + 1) / 2, lowH = (ySize + 1) / 2;
                bool changeDetails = band == 0 || band == 1 && l == 0 ||
                    band == 2 && l == dimensions.Count / 2 || band == 3 && l == dimensions.Count - 1;
                bool changeApproximation = band == 4 && l == dimensions.Count - 1;
                if (changeDetails || changeApproximation)
                {
                    RenderRows(xSize, ySize, (start, end) =>
                    {
                        for (int y = start; y < end; y++)
                        for (int x = 0; x < xSize; x++)
                        {
                            bool approximation = x < lowW && y < lowH;
                            if (approximation != changeApproximation) continue;
                            int i = y * w + x;
                            float q = plane[i];
                            double drift = SignedNoise(seed + phase * 137, x, y);
                            plane[i] = mode switch
                            {
                                1 => (float)(q * (1 + 4 * amount)),
                                2 => (float)(q * (1 + 2 * amount * drift) + 40 * amount * drift),
                                _ => (float)(q * (1 - amount))
                            };
                        }
                    });
                }
                Axis(xSize, ySize, true, true);
                Axis(xSize, ySize, false, true);
            }
            return PerPixel(source, w, h, (x, y, i) => Ycc(A(source[i]), plane[i], StudioCb(source[i]), StudioCr(source[i])));

            void Axis(int width, int height, bool vertical, bool inverse)
            {
                int length = vertical ? height : width, lines = vertical ? width : height, stride = vertical ? w : 1;
                int low = (length + 1) / 2;
                RenderRows(length, lines, (start, end) =>
                {
                    var temp = new float[length];
                    for (int line = start; line < end; line++)
                    {
                        int origin = vertical ? line : line * w;
                        for (int i = 0; i < length / 2; i++)
                        {
                            int first = inverse ? i : i * 2, second = inverse ? low + i : i * 2 + 1;
                            float a = plane[origin + first * stride], b = plane[origin + second * stride];
                            if (inverse) { temp[i * 2] = a + b; temp[i * 2 + 1] = a - b; }
                            else { temp[i] = (a + b) * .5f; temp[low + i] = (a - b) * .5f; }
                        }
                        if ((length & 1) != 0) temp[inverse ? length - 1 : low - 1] =
                            plane[origin + (inverse ? low - 1 : length - 1) * stride];
                        for (int i = 0; i < length; i++) plane[origin + i * stride] = temp[i];
                    }
                });
            }
        }

        private static int[] HilbertRemap(int[] source, int w, int h, int mode, int offset, int flip)
        {
            var path = BuildHilbertPath(w, h);
            var output = new int[source.Length];
            int phase = (int)((long)offset * source.Length / 100);
            for (int i = 0; i < path.Length; i++)
            {
                if ((i & 8191) == 0) CheckRenderCancellation();
                int j = Wrap((flip == 0 ? i : path.Length - 1 - i) + phase, path.Length);
                if (mode == 1) output[path[i]] = source[j];
                else if (mode == 2) output[(i % h) * w + i / h] = source[path[j]];
                else if (mode == 3)
                {
                    int dst = path[i];
                    output[dst / w * w + w - 1 - dst % w] = source[path[j]];
                }
                else output[i] = source[path[j]];
            }
            return output;

        }

        private static int[] BuildHilbertPath(int w, int h)
        {
            var path = new int[checked(w * h)];
            int size = 1, written = 0, side = Math.Max(w, h);
            while (size < side) size <<= 1;
            Visit(0, 0, size, 0, 0, size, size);
            if (written != path.Length) throw new InvalidOperationException("Incomplete image traversal.");
            return path;

            void Visit(int x, int y, int ax, int ay, int bx, int by, int step)
            {
                int left = x + Math.Min(0, ax) + Math.Min(0, bx), top = y + Math.Min(0, ay) + Math.Min(0, by);
                if (left >= w || top >= h || left + step <= 0 || top + step <= 0) return;
                if (step == 1)
                {
                    if ((written & 8191) == 0) CheckRenderCancellation();
                    path[written++] = top * w + left;
                    return;
                }
                int ahx = ax / 2, ahy = ay / 2, bhx = bx / 2, bhy = by / 2, half = step / 2;
                Visit(x, y, bhx, bhy, ahx, ahy, half);
                Visit(x + ahx, y + ahy, ahx, ahy, bhx, bhy, half);
                Visit(x + ahx + bhx, y + ahy + bhy, ahx, ahy, bhx, bhy, half);
                Visit(x + ahx + bx, y + ahy + by, -bhx, -bhy, -ahx, -ahy, half);
            }
        }
    }
}
