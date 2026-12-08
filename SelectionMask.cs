namespace PaintClone
{
    internal static class SelectionMask
    {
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
