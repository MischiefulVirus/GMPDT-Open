using System;

namespace PaintClone
{
    internal static class SelectionMask
    {
        internal const int MaxFeatherRadius = 127;

        // A separable box filter produces a linear edge transition, with samples at the
        // image edge extended outwards. Keep exact horizontal sums to round only once.
        internal static byte[] Feather(byte[] source, int width, int height, int radius)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (width < 1 || height < 1 || (long)width * height != source.Length)
                throw new ArgumentException("Selection dimensions do not match the canvas.", nameof(source));
            if (radius < 1 || radius > MaxFeatherRadius) throw new ArgumentOutOfRangeException(nameof(radius));
            if (source.AsSpan().IndexOfAnyExcept(source[0]) < 0) return source;

            int firstX = width, lastX = -1, firstY = height, lastY = -1;
            for (int y = 0; y < height; y++)
            {
                var row = source.AsSpan(y * width, width);
                int first = row.IndexOfAnyExcept((byte)0);
                if (first < 0) continue;
                firstX = Math.Min(firstX, first);
                lastX = Math.Max(lastX, row.LastIndexOfAnyExcept((byte)0));
                firstY = Math.Min(firstY, y);
                lastY = y;
            }

            int left = Math.Max(0, firstX - radius), right = Math.Min(width - 1, lastX + radius);
            int top = Math.Max(0, firstY - radius), bottom = Math.Min(height - 1, lastY + radius);
            var result = new byte[source.Length];
            // Recompute the entering and leaving horizontal row sums instead of storing
            // another canvas-sized buffer. Repeated edge rows count with their weight.
            var sums = new int[right - left + 1];
            for (int y = Math.Max(0, top - radius); y <= Math.Min(height - 1, top + radius); y++)
            {
                int weight = 1;
                if (y == 0) weight += Math.Max(0, radius - top);
                if (y == height - 1) weight += Math.Max(0, top + radius - (height - 1));
                AccumulateRow(y, weight);
            }

            int diameter = radius * 2 + 1, divisor = diameter * diameter;
            bool hasCoverage = false;
            for (int y = top; y <= bottom; y++)
            {
                int output = y * width + left;
                for (int x = 0; x < sums.Length; x++)
                {
                    byte coverage = (byte)((sums[x] + divisor / 2) / divisor);
                    result[output + x] = coverage;
                    hasCoverage |= coverage != 0;
                }
                int leaving = Math.Max(0, y - radius);
                int entering = Math.Min(height - 1, y + radius + 1);
                if (y < bottom && leaving != entering)
                {
                    AccumulateRow(leaving, -1);
                    AccumulateRow(entering, 1);
                }
            }

            // An empty mask means unrestricted editing in an 8-bit document. If a
            // tiny selection rounds to zero everywhere, keep it instead of clearing it.
            return !hasCoverage || result.AsSpan().SequenceEqual(source) ? source : result;

            void AccumulateRow(int y, int weight)
            {
                if (y < firstY || y > lastY) return;
                int input = y * width;
                int sum = 0;
                for (int x = left - radius; x <= left + radius; x++)
                    sum += source[input + Math.Clamp(x, 0, width - 1)];
                for (int x = 0; x < sums.Length; x++)
                {
                    int column = left + x;
                    sums[x] += sum * weight;
                    sum += source[input + Math.Min(width - 1, column + radius + 1)] -
                        source[input + Math.Max(0, column - radius)];
                }
            }
        }

        internal static byte[] Morph(byte[] source, int w, int h, int radius, bool expand)
        {
            var intermediate = new byte[source.Length];
            var result = new byte[source.Length];
            Scan(source, intermediate, h, w, w, 1);
            Scan(intermediate, result, w, h, 1, w);
            return result;

            void Scan(byte[] input, byte[] output, int lines, int length, int lineStride, int sampleStride)
            {
                var deque = new int[length + radius * 2];
                for (int line = 0; line < lines; line++)
                {
                    if ((line & 15) == 0) Fx.CheckRenderCancellation();
                    int origin = line * lineStride, first = 0, tail = 0;
                    for (int i = -radius; i < length + radius; i++)
                    {
                        byte value = Read(i);
                        while (first < tail && (expand ? Read(deque[tail - 1]) <= value : Read(deque[tail - 1]) >= value)) tail--;
                        deque[tail++] = i;
                        while (deque[first] < i - radius * 2) first++;
                        if (i >= radius) output[origin + (i - radius) * sampleStride] = Read(deque[first]);
                    }
                    byte Read(int index) => (uint)index < (uint)length ? input[origin + index * sampleStride] : (byte)0;
                }
            }
        }
    }
}
