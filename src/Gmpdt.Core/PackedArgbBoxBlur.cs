// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace PaintClone;

/// <summary>Classic Box Blur: clamped edges and separate truncated straight-ARGB averages.</summary>
internal static class PackedArgbBoxBlur
{
    // (2*127 + 1)*255 = 65025 fits each unsigned 16-bit accumulator lane.
    internal const int MaxRadius = 127;
    private const int ColumnBlock = 128;
    private const uint ReciprocalScale = 1u << 24;

    internal static int[] Apply(int[] source, int width, int height, int radius, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (width < 0 || height < 0 || (long)width * height != source.Length)
            throw new ArgumentException("Box blur dimensions do not match the packed ARGB pixels.", nameof(source));
        if (radius is < 1 or > MaxRadius) throw new ArgumentOutOfRangeException(nameof(radius));
        cancellation.ThrowIfCancellationRequested();
        if (source.Length == 0) return new int[0];

        uint divisor = (uint)(2 * radius + 1);
        // Exact floor(n/divisor) for 0 <= n <= 255*divisor, divisor <= 255:
        // ceil(2^24/divisor) overestimates by < 1 unit. Scaled error is
        // < n/2^24 <= 65025/2^24 < 1/255, smaller than half-open integer interval
        // distance for any nonzero remainder. Product stays below uint.MaxValue.
        uint reciprocal = (ReciprocalScale + divisor - 1) / divisor;
        var horizontal = new int[source.Length];
        var result = new int[source.Length];
        int lastX = width - 1, lastY = height - 1;
        bool cancellableWide = cancellation.CanBeCanceled && width > 4096;

        for (int y = 0, start = 0; y < height; y++, start += width)
        {
            cancellation.ThrowIfCancellationRequested();
            ulong sum = Expand(source[start]) * (uint)(radius + 1);
            for (int j = 1; j <= radius; j++)
                sum += Expand(source[start + Math.Min(j, lastX)]);

            for (int x = 0; x < width; x++)
            {
                if (cancellableWide && (x & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                horizontal[start + x] = Average(sum, reciprocal);
                // Each leaving lane is part of the sum, so this cannot borrow across lanes.
                sum -= Expand(source[start + Math.Max(0, x - radius)]);
                sum += Expand(source[start + (int)Math.Min((long)x + radius + 1, lastX)]);
            }
        }

        // Maintain one running vertical sum per column, working over a small
        // column strip so input and output are contiguous within each row.
        Span<ulong> sums = stackalloc ulong[ColumnBlock];
        for (int left = 0; left < width;)
        {
            cancellation.ThrowIfCancellationRequested();
            int count = Math.Min(ColumnBlock, width - left);
            for (int x = 0; x < count; x++) sums[x] = Expand(horizontal[left + x]) * (uint)(radius + 1);
            for (int j = 1; j <= radius; j++)
            {
                int row = Math.Min(j, lastY) * width + left;
                for (int x = 0; x < count; x++) sums[x] += Expand(horizontal[row + x]);
            }
            for (int y = 0, write = left; y < height; y++)
            {
                if ((y & 31) == 0) cancellation.ThrowIfCancellationRequested();
                int oldRow = Math.Max(0, y - radius) * width + left;
                int nextRow = (int)Math.Min((long)y + radius + 1, lastY) * width + left;
                for (int x = 0; x < count; x++)
                {
                    ulong sum = sums[x];
                    result[write + x] = Average(sum, reciprocal);
                    sums[x] = sum - Expand(horizontal[oldRow + x]) + Expand(horizontal[nextRow + x]);
                }
                if (y < lastY) write += width;
            }
            left += count;
        }

        cancellation.ThrowIfCancellationRequested();
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Expand(int argb)
    {
        uint p = (uint)argb;
        return (p & 0xffu) | ((ulong)(p & 0xff00u) << 8) |
            ((ulong)(p & 0xff0000u) << 16) | ((ulong)(p & 0xff000000u) << 24);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Average(ulong sum, uint reciprocal)
    {
        uint b = ((uint)(ushort)sum * reciprocal) >> 24;
        uint g = ((uint)(ushort)(sum >> 16) * reciprocal) >> 24;
        uint r = ((uint)(ushort)(sum >> 32) * reciprocal) >> 24;
        uint a = ((uint)(ushort)(sum >> 48) * reciprocal) >> 24;
        return unchecked((int)(b | (g << 8) | (r << 16) | (a << 24)));
    }
}
