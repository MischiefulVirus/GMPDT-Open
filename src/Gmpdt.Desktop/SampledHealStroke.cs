// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using SD = System.Drawing;

namespace PaintClone;

// A sampled healing stroke transfers high-frequency donor detail into the local destination
// tone. The same immutable baseline drives pickup, compositing, and feathered selections.
internal sealed class SampledHealStroke
{
    private static readonly (double X, double Y)[] Ring = MakeRing();
    private readonly SD.Bitmap target;
    private readonly int width, height;
    private readonly int[] original;
    private readonly byte[] mask;
    private readonly Dictionary<(int X, int Y), byte[]> coverage = new();
    internal bool Changed { get; private set; }

    internal SampledHealStroke(SD.Bitmap target, byte[] mask)
    {
        this.target = target;
        width = target.Width; height = target.Height;
        this.mask = mask;
        original = Px.Get(target);
    }

    internal bool Draw(SD.PointF offset, SD.PointF from, SD.PointF to, float diameter)
    {
        float radius = Math.Max(.5f, diameter * .5f);
        float dx = to.X - from.X, dy = to.Y - from.Y;
        int steps = Math.Clamp((int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / Math.Max(1f, radius * .4f)), 1, 4096);
        int ox = (int)MathF.Round(offset.X), oy = (int)MathF.Round(offset.Y);
        if (ox == 0 && oy == 0) return false;
        bool wrote = false;
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps;
            wrote |= Dab(from.X + dx * t, from.Y + dy * t, ox, oy, radius);
        }
        Changed |= wrote;
        return wrote;
    }

    private unsafe bool Dab(float cx, float cy, int ox, int oy, float radius)
    {
        int left = Math.Max(0, (int)Math.Floor(cx - radius)), right = Math.Min(width, (int)Math.Ceiling(cx + radius));
        int top = Math.Max(0, (int)Math.Floor(cy - radius)), bottom = Math.Min(height, (int)Math.Ceiling(cy + radius));
        if (left >= right || top >= bottom) return false;

        // The outside ring estimates the color of healthy surrounding skin or scenery;
        // the spot being removed never contributes to its own replacement tone.
        double rr = 0, gg = 0, bb = 0, sum = 0;
        double ringRadius = Math.Max(1.5, radius + .5);
        foreach (var (rx, ry) in Ring)
        {
            int x = (int)Math.Floor(cx + ringRadius * rx), y = (int)Math.Floor(cy + ringRadius * ry);
            if (!In(x, y) || !In(x + ox, y + oy)) continue;
            int d = original[y * width + x], s = original[(y + oy) * width + x + ox];
            int weight = Math.Min(s >>> 24, d >>> 24);
            rr += (((d >> 16) & 255) - ((s >> 16) & 255)) * weight;
            gg += (((d >> 8) & 255) - ((s >> 8) & 255)) * weight;
            bb += ((d & 255) - (s & 255)) * weight;
            sum += weight;
        }
        if (sum <= 0) return false;
        int dr = (int)Math.Round(rr / sum), dg = (int)Math.Round(gg / sum), db = (int)Math.Round(bb / sum);
        bool wrote = false;
        var data = target.LockBits(SD.Rectangle.FromLTRB(left, top, right, bottom), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = top; y < bottom; y++)
            {
                int* row = (int*)((byte*)data.Scan0 + (long)(y - top) * data.Stride);
                for (int x = left; x < right; x++)
                {
                    if (!In(x + ox, y + oy)) continue;
                    int i = y * width + x, dest = original[i], source = original[(y + oy) * width + x + ox];
                    if ((dest >>> 24) == 0 || (source >>> 24) == 0) continue;
                    float dx = x + .5f - cx, dy = y + .5f - cy;
                    float edge = Math.Clamp((1 - MathF.Sqrt(dx * dx + dy * dy) / radius) / .35f, 0, 1);
                    int weight = (int)MathF.Round(edge * (mask == null ? 255 : mask[i]) * (source >>> 24) / 255f);
                    if (weight <= 0) continue;
                    int goal = (dest & unchecked((int)0xff000000)) | (Math.Clamp(((source >> 16) & 255) + dr, 0, 255) << 16)
                        | (Math.Clamp(((source >> 8) & 255) + dg, 0, 255) << 8) | Math.Clamp((source & 255) + db, 0, 255);
                    if (goal == dest) continue;
                    var key = (x >> 6, y >> 6);
                    if (!coverage.TryGetValue(key, out var tile)) coverage.Add(key, tile = new byte[4096]);
                    int local = (y & 63) * 64 + (x & 63);
                    if (tile[local] >= weight) continue;
                    tile[local] = (byte)weight;
                    int result = Px.Lerp(dest, goal, weight);
                    if (row[x - left] == result) continue;
                    row[x - left] = result;
                    wrote = true;
                }
            }
        }
        finally { target.UnlockBits(data); }
        return wrote;
    }

    private bool In(int x, int y) => (uint)x < (uint)width && (uint)y < (uint)height;

    private static (double, double)[] MakeRing()
    {
        var result = new (double, double)[24];
        for (int k = 0; k < result.Length; k++)
            result[k] = (Math.Cos(2 * Math.PI * k / result.Length), Math.Sin(2 * Math.PI * k / result.Length));
        return result;
    }
}
