// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    /// <summary>
    /// Select straight RGBA16 matches from the sample layer. Tolerance is the largest
    /// allowed change in any channel, including hidden RGB and effective tRNS alpha.
    /// </summary>
    internal PrecisionSelection SelectMatching(int seedX, int seedY, ushort tolerance = 0, bool contiguous = true,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckColorSeed(seedX, seedY);
        if (tolerance == ushort.MaxValue) return PrecisionSelection.Empty(Width, Height).Invert();
        var seed = Pixel(seedX, seedY);
        return PrecisionSelection.BuildBinary(Width, Height,
            mark => VisitMatchingRegion(seedX, seedY, seed, tolerance, contiguous, null,
                (x, y, _, _) => mark(x, y), cancellationToken));
    }

    private void CheckColorSeed(int seedX, int seedY)
    {
        if ((uint)seedX >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(seedX));
        if ((uint)seedY >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(seedY));
    }

    private static bool MatchesColor((ushort R, ushort G, ushort B, ushort A) original,
        (ushort R, ushort G, ushort B, ushort A) seed, ushort tolerance) =>
        Math.Abs(original.R - seed.R) <= tolerance && Math.Abs(original.G - seed.G) <= tolerance &&
        Math.Abs(original.B - seed.B) <= tolerance && Math.Abs(original.A - seed.A) <= tolerance;

    private void VisitMatchingRegion(int seedX, int seedY, (ushort R, ushort G, ushort B, ushort A) seed,
        ushort tolerance, bool contiguous, PrecisionSelection? barrier,
        Action<int, int, (ushort R, ushort G, ushort B, ushort A), ushort> visit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (contiguous)
            VisitConnected();
        else
        {
            // All-matching scans once in row order without allocating a queue or visited map.
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    if (((y * Width + x) & 4095) == 0) token.ThrowIfCancellationRequested();
                    VisitPixel(x, y);
                }
        }
        token.ThrowIfCancellationRequested();

        bool VisitPixel(int x, int y)
        {
            ushort amount = barrier?.GetCoverage(x, y) ?? ushort.MaxValue;
            if (amount == 0) return false;
            var original = Pixel(x, y); // no prior compositing, preview sampling, or edits
            if (!MatchesColor(original, seed, tolerance)) return false;
            visit(x, y, original, amount);
            return true;
        }

        void VisitConnected()
        {
            // At most one stack entry per non-empty 32-pixel pending word.
            int words = (checked(Width * Height) + 31) / 32;
            var discovered = new uint[words];
            var pending = new uint[words];
            var work = new Stack<int>();
            Schedule(seedY * Width + seedX);
            int checkedPixels = 0;
            while (work.Count != 0)
            {
                if ((checkedPixels++ & 4095) == 0) token.ThrowIfCancellationRequested();
                int word = work.Peek();
                int bit = BitOperations.TrailingZeroCount(pending[word]);
                pending[word] &= ~(1u << bit);
                if (pending[word] == 0) work.Pop();
                int index = word * 32 + bit;
                int y = index / Width, x = index - y * Width;
                if (!VisitPixel(x, y)) continue;

                if (x > 0) Schedule(index - 1);
                if (x + 1 < Width) Schedule(index + 1);
                if (y > 0) Schedule(index - Width);
                if (y + 1 < Height) Schedule(index + Width);
            }

            void Schedule(int index)
            {
                int word = index >> 5;
                uint mask = 1u << (index & 31);
                if ((discovered[word] & mask) != 0) return;
                discovered[word] |= mask;
                if (pending[word] == 0) work.Push(word);
                pending[word] |= mask;
            }
        }
    }
}
