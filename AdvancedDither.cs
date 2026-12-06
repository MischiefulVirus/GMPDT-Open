using System;

namespace PaintClone
{
    public static partial class Fx
    {
        static Param DitherChoice(string name, params string[] choices) =>
            new() { Name = name, Min = 0, Max = choices.Length - 1, Def = 0, Choices = choices };

        static Effect AdvancedDithering() => new()
        {
            Name = "Advanced Dithering", Cat = "Color",
            Ps = new[]
            {
                DitherChoice("Preset", "Custom", "Game Handheld", "Comic Ink", "Newsprint", "Retro Terminal", "CGA Poster", "Soft Film", "Pixel Art"),
                DitherChoice("Algorithm", "Floyd–Steinberg", "Atkinson", "Sierra Lite", "Stucki", "Bayer 2×2", "Bayer 4×4", "Bayer 8×8", "Clustered dots", "Noise"),
                DitherChoice("Palette", "Per-channel RGB", "Grayscale", "Handheld Greens", "Amber Terminal", "CGA", "Custom Duotone"),
                P("Levels", 2, 16, 4), P("Strength %", 0, 150, 100), P("Threshold offset", -128, 128, 0),
                P("Cell size", 1, 16, 1), P("Angle", 0, 359, 0), P("Seed", 0, 65535, 1234),
                DitherChoice("Scan direction", "Serpentine", "Left to right"),
                new Param { Name = "Shadow color", Color = true, Min = int.MinValue, Max = int.MaxValue, Def = unchecked((int)0xFF20132C) },
                new Param { Name = "Highlight color", Color = true, Min = int.MinValue, Max = int.MaxValue, Def = unchecked((int)0xFFFFEDB6) }
            },
            Run = RunAdvancedDither
        };

        static readonly (int X, int Y, int Weight)[][] DitherTaps =
        {
            new[] { (1, 0, 7), (-1, 1, 3), (0, 1, 5), (1, 1, 1) },
            new[] { (1, 0, 1), (2, 0, 1), (-1, 1, 1), (0, 1, 1), (1, 1, 1), (0, 2, 1) },
            new[] { (1, 0, 2), (-1, 1, 1), (0, 1, 1) },
            new[] { (1, 0, 8), (2, 0, 4), (-2, 1, 2), (-1, 1, 4), (0, 1, 8), (1, 1, 4), (2, 1, 2),
                (-2, 2, 1), (-1, 2, 2), (0, 2, 4), (1, 2, 2), (2, 2, 1) }
        };

        static int[] RunAdvancedDither(int[] source, int width, int height, double[] values)
        {
            int preset = (int)values[0], mode = (int)values[1], paletteMode = (int)values[2], levels = (int)values[3];
            float amount = (float)(values[4] / 100), bias = (float)values[5];
            int cell = (int)values[6], seed = (int)values[8];
            double angle = values[7] * Math.PI / 180;
            bool serpentine = values[9] == 0;
            (mode, paletteMode, levels) = preset switch
            {
                1 => (6, 2, 4), 2 => (1, 1, 2), 3 => (7, 1, 2), 4 => (5, 3, 4),
                5 => (0, 4, 4), 6 => (8, 1, 7), 7 => (4, 0, 4),
                _ => (mode, paletteMode, levels)
            };
            int[] palette = paletteMode switch
            {
                2 => new[] { 0x0F380F, 0x306230, 0x8BAC0F, 0x9BBC0F },
                3 => new[] { 0x180C01, 0x824105, 0xDC7A11, 0xFFD387 },
                4 => new[] { 0x000000, 0x55FFFF, 0xFF55FF, 0xFFFFFF },
                5 => new[] { (int)values[10], (int)values[11] },
                _ => null
            };
            var output = new int[source.Length];
            float step = 255f / (levels - 1), cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            int SelectColor(float r, float g, float b)
            {
                r = Math.Clamp(r, 0, 255); g = Math.Clamp(g, 0, 255); b = Math.Clamp(b, 0, 255);
                if (palette == null)
                {
                    if (paletteMode == 1) r = g = b = .2126f * r + .7152f * g + .0722f * b;
                    return Pk(255, MathF.Round(r / step) * step, MathF.Round(g / step) * step, MathF.Round(b / step) * step);
                }
                int chosen = 0;
                float minimum = float.PositiveInfinity;
                foreach (int color in palette)
                {
                    float dr = r - R(color), dg = g - G(color), db = b - B(color);
                    float distance = dr * dr * .25f + dg * dg * .60f + db * db * .15f;
                    if (distance < minimum) { minimum = distance; chosen = color; }
                }
                return chosen;
            }

            if (mode >= 4)
            {
                RenderRows(width, height, (first, end) =>
                {
                    int side = mode is >= 4 and <= 6 ? 1 << (mode - 3) : 8;
                    for (int y = first; y < end; y++)
                        for (int x = 0; x < width; x++)
                        {
                            int i = y * width + x, p = source[i];
                            if (A(p) == 0) { output[i] = p; continue; }
                            int u = (int)MathF.Floor((x * cos - y * sin) / cell);
                            int v = (int)MathF.Floor((x * sin + y * cos) / cell);
                            float noise = mode switch
                            {
                                7 => (MathF.Pow((u & 7) - 3.5f, 2) + MathF.Pow((v & 7) - 3.5f, 2)) / 24.5f,
                                8 => DitherHash(u, v, seed),
                                _ => (DitherBayer(u, v, side) + .5f) / (side * side)
                            };
                            float offset = bias + (noise - .5f) * amount * (palette != null ? 95 : step);
                            output[i] = (p & AM) | (SelectColor(R(p) + offset, G(p) + offset, B(p) + offset) & 0xFFFFFF);
                        }
                });
            }
            else
            {
                float[][] errors = { new float[width * 3], new float[width * 3], new float[width * 3] };
                int divisor = mode switch { 0 => 16, 1 => 8, 2 => 4, _ => 42 };
                for (int y = 0; y < height; y++)
                {
                    CheckRenderCancellation();
                    int direction = serpentine && (y & 1) == 1 ? -1 : 1;
                    var row = errors[y % 3];
                    for (int x = direction > 0 ? 0 : width - 1; (uint)x < (uint)width; x += direction)
                    {
                        int i = y * width + x, p = source[i], j = x * 3;
                        if (A(p) == 0) { output[i] = p; continue; }
                        float r = Math.Clamp(R(p) + bias + row[j], 0, 255);
                        float g = Math.Clamp(G(p) + bias + row[j + 1], 0, 255);
                        float b = Math.Clamp(B(p) + bias + row[j + 2], 0, 255);
                        int q = SelectColor(r, g, b);
                        output[i] = (p & AM) | (q & 0xFFFFFF);
                        foreach (var tap in DitherTaps[mode])
                        {
                            int tx = x + tap.X * direction, ty = y + tap.Y;
                            if ((uint)tx >= (uint)width || ty >= height || A(source[ty * width + tx]) == 0) continue;
                            var dest = errors[ty % 3];
                            float weight = amount * tap.Weight / divisor;
                            dest[tx * 3] += (r - R(q)) * weight;
                            dest[tx * 3 + 1] += (g - G(q)) * weight;
                            dest[tx * 3 + 2] += (b - B(q)) * weight;
                        }
                    }
                    Array.Clear(row);
                }
            }
            return output;
        }

        static int DitherBayer(int x, int y, int side)
        {
            int rank = 0;
            for (int bit = 1; bit < side; bit <<= 1)
            {
                int a = (x & bit) == 0 ? 0 : 1, b = (y & bit) == 0 ? 0 : 1;
                rank = rank * 4 + ((a ^ b) * 2 + b);
            }
            return rank;
        }

        static float DitherHash(int x, int y, int seed)
        {
            uint bits = unchecked((uint)x * 0x9E3779B9u ^ (uint)y * 0x85EBCA6Bu ^ (uint)seed);
            bits ^= bits >> 16;
            bits *= 0x7FEB352Du;
            bits ^= bits >> 15;
            return (bits & 0xFFFF) / 65535f;
        }
    }
}
