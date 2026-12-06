using System;

namespace PaintClone
{
    public static partial class Fx
    {
        private static int[] MoshSort(int[] source, int w, int h, int quality, int block, int distance,
            int low, int seed, double amount)
        {
            if (amount == 0) return (int[])source.Clone();
            var compressed = DctDamage(source, w, h, quality, Math.Max(1, quality / 2), 4, amount * .65, seed);
            int cols = (w + block - 1) / block, rows = (h + block - 1) / block;
            var damaged = new bool[cols * rows];
            var output = Desync(compressed, w, h, block, distance, amount, 0, seed + 137, damaged);
            RenderRows(w * block, rows, (start, end) =>
            {
                var buffer = new ulong[block];
                for (int by = start; by < end; by++)
                for (int bx = 0; bx < cols; bx++)
                {
                    if (!damaged[by * cols + bx]) continue;
                    int x0 = bx * block, x1 = Math.Min(w, x0 + block);
                    int y0 = by * block, y1 = Math.Min(h, y0 + block);
                    bool reverse = (GlitchHash(seed, bx, by) & 1) != 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int x = x0;
                        while (x < x1)
                        {
                            int c = output[y * w + x];
                            if (StudioY(c) < low || A(c) == 0) { x++; continue; }
                            int first = x;
                            while (x < x1 && StudioY(output[y * w + x]) >= low && A(output[y * w + x]) != 0)
                            {
                                buffer[x - first] = SortKey(output[y * w + x], x - first, 0, reverse);
                                x++;
                            }
                            Array.Sort(buffer, 0, x - first);
                            for (int ix = first; ix < x; ix++) output[y * w + ix] = (int)buffer[ix - first];
                        }
                    }
                }
            });
            return PerPixel(source, w, h, (x, y, i) => MixPixel(source[i], output[i], amount));
        }

        private static int[] AwareDestruction(int[] source, int w, int h, int block, double distance,
            int preserve, double amount, int seed)
        {
            if (amount == 0) return (int[])source.Clone();
            return PerPixel(source, w, h, (x, y, i) =>
            {
                var edge = Sobel(source, w, h, x, y);
                double len = Math.Sqrt(edge.X * edge.X + edge.Y * edge.Y);
                int c = source[i], bx = x / block, by = y / block;
                if (len > 31)
                {
                    double scale = distance * Math.Clamp(len / 90, .4, 1) / len;
                    int sample = SamplePixel(source, w, h, x - edge.Y * scale, y + edge.X * scale, true);
                    return MixPixel(c, sample, amount * (1 - preserve / 100.0));
                }
                if (len < 8)
                {
                    int dx = (int)(SignedNoise(seed, bx / 2, by / 2, 1) * distance);
                    int dy = (int)(SignedNoise(seed, bx / 2, by / 2, 2) * distance);
                    return MixPixel(c, At(source, w, h, x + dx, y + dy), amount * Chance(seed, bx, by));
                }
                int mask = ((int)GlitchHash(seed, x, y) & 0x001F3F1F);
                double yValue = Math.Round(StudioY(c) / 26) * 26;
                return MixPixel(c, Ycc(A(c), yValue, StudioCb(c), StudioCr(c)) ^ mask, amount * .8);
            });
        }

        private static int[] CorruptSeeded(int[] source, int w, int h, int block, double distance, int passes,
            double amount, int seed)
        {
            if (amount == 0) return (int[])source.Clone();
            int[] current = source;
            for (int generation = 0; generation < passes; generation++)
            {
                var input = current;
                int salt = unchecked(seed + generation * 12007);
                current = PerPixel(input, w, h, (x, y, i) =>
                {
                    int bx = x / block, by = y / block;
                    if (Chance(salt, bx, by) >= amount) return input[i];
                    int op = (int)(GlitchHash(salt, bx, by, 1) % 6), c = input[i];
                    switch (op)
                    {
                        case 0:
                            return c ^ ((int)GlitchHash(salt, x / 3, y / 3, 2) & 0xE0E0E0);
                        case 1:
                            return input[y * w + Wrap(x + (int)(SignedNoise(salt, bx, by, 3) * distance), w)];
                        case 2:
                            return Pk(A(c), B(c), 255 - R(c), G(c));
                        case 3:
                            return At(input, w, h, x + (int)(SignedNoise(salt, bx, by, 3) * distance),
                                y + (int)(SignedNoise(salt, bx, by, 4) * distance));
                        case 4:
                            int shift = (int)(SignedNoise(salt, bx, by, 5) * 255);
                            return (c & AM) | (((R(c) + shift) & 255) << 16) |
                                (((G(c) - shift / 2) & 255) << 8) | ((B(c) + shift / 3) & 255);
                        default:
                            int x0 = bx * block, y0 = by * block;
                            return At(input, w, h, x0 + block - 1 - x % block, y0 + block - 1 - y % block);
                    }
                });
            }
            return current;
        }
    }
}
