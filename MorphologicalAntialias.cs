// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;

namespace PaintClone;

/// <summary>
/// Original CPU morphological antialiasing: recognize short, connected staircase runs
/// in a contrast mask, then integrate their implied straightened edge over each pixel.
/// </summary>
internal static class MorphologicalAntialias
{
    private const byte Right = 1, Bottom = 2;

    internal static int[] Render(int[] source, int width, int height, int threshold, int strength, int maximumRun,
        CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var output = (int[])source.Clone();
        if (width < 2 || height < 2 || strength == 0) return output;
        int gate = Math.Clamp(threshold, 1, 255) * 255;
        double mixStrength = Math.Clamp(strength, 0, 100) * (255.0 / 100);
        maximumRun = Math.Clamp(maximumRun, 1, 32);

        var edges = new byte[source.Length];
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int at = row + x, pixel = source[at];
                if ((at & 4095) == 0) cancel.ThrowIfCancellationRequested();
                if (x + 1 < width && Different(pixel, source[at + 1], gate)) edges[at] |= Right;
                if (y + 1 < height && Different(pixel, source[at + width], gate)) edges[at] |= Bottom;
            }
        }

        // Store the strongest corrective neighbor and its coverage at each pixel.
        // Taking only one neighbor avoids bleeding across two adjacent thin details.
        var corrections = new ushort[source.Length];
        Scan(transposed: false);
        Scan(transposed: true);
        for (int i = 0; i < source.Length; i++)
        {
            if ((i & 4095) == 0) cancel.ThrowIfCancellationRequested();
            int packed = corrections[i];
            if (packed == 0) continue;
            int neighbor = i + ((packed & 3) switch { 0 => width, 1 => -width, 2 => 1, _ => -1 });
            output[i] = MixPremultiplied(source[i], source[neighbor], packed >> 2);
        }
        return output;

        void Scan(bool transposed)
        {
            int runLimit = transposed ? height : width, lineLimit = transposed ? width : height;
            byte aligned = transposed ? Right : Bottom, connector = transposed ? Bottom : Right;
            for (int line = 0; line < lineLimit - 1; line++)
            {
                cancel.ThrowIfCancellationRequested();
                for (int u = 0; u < runLimit;)
                {
                    if ((u & 4095) == 0) cancel.ThrowIfCancellationRequested();
                    if (!Has(u, line, aligned)) { u++; continue; }
                    int start = u++;
                    while (u < runLimit && Has(u, line, aligned))
                    {
                        u++;
                        if ((u & 4095) == 0) cancel.ThrowIfCancellationRequested();
                    }
                    int length = u - start;
                    if (length > maximumRun || start == 0 || u == runLimit) continue;
                    int before = Step(start - 1, start - 1, line), after = Step(u, u - 1, line);
                    // An isolated corner or a U-shape isn't a diagonal staircase.
                    if (before == 0 || after != -before) continue;
                    for (int i = 0; i < length; i++)
                    {
                        double a = after * ((double)i / length - 0.5);
                        double b = after * ((double)(i + 1) / length - 0.5);
                        Record(Index(start + i, line), transposed ? 2 : 0, PositiveMean(-a, -b));
                        Record(Index(start + i, line + 1), transposed ? 3 : 1, PositiveMean(a, b));
                    }
                }
            }

            int Index(int u, int v) => transposed ? u * width + v : v * width + u;
            bool Has(int u, int v, byte type) => (uint)u < (uint)runLimit && (uint)v < (uint)lineLimit &&
                (edges[Index(u, v)] & type) != 0;

            int Step(int next, int connecting, int line)
            {
                bool up = Has(next, line - 1, aligned) && Has(connecting, line, connector);
                bool down = Has(next, line + 1, aligned) && Has(connecting, line + 1, connector);
                return up == down ? 0 : up ? -1 : 1;
            }
        }

        void Record(int index, int direction, double weight)
        {
            int coverage = (int)(weight * mixStrength + 0.5);
            if (coverage > (corrections[index] >> 2))
                corrections[index] = (ushort)((coverage << 2) | direction);
        }
    }

    private static double PositiveMean(double a, double b)
    {
        double maximum = Math.Max(a, b), minimum = Math.Min(a, b);
        if (maximum <= 0) return 0;
        return minimum >= 0 ? (maximum + minimum) * 0.5 : maximum * maximum / (2 * (maximum - minimum));
    }

    private static int Channel(int pixel, int shift) => (pixel >>> shift) & 255;

    private static bool Different(int p, int q, int gate)
    {
        if (p == q) return false;
        int a = p >>> 24, b = q >>> 24;
        if (Math.Abs(a - b) * 255 >= gate) return true;
        return Math.Abs(Channel(p, 16) * a - Channel(q, 16) * b) >= gate ||
            Math.Abs(Channel(p, 8) * a - Channel(q, 8) * b) >= gate ||
            Math.Abs(Channel(p, 0) * a - Channel(q, 0) * b) >= gate;
    }

    private static int MixPremultiplied(int left, int right, int rightWeight)
    {
        int a = (left >>> 24) * (255 - rightWeight), b = (right >>> 24) * rightWeight, sum = a + b;
        int alpha = (sum + 127) / 255;
        if (alpha == 0) return left & 0xFFFFFF;
        int Load(int shift) => (Channel(left, shift) * a + Channel(right, shift) * b + sum / 2) / sum;
        return (alpha << 24) | (Load(16) << 16) | (Load(8) << 8) | Load(0);
    }
}
