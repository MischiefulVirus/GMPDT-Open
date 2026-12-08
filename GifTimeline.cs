using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace PaintClone
{
    internal static class GifTimeline
    {
        internal static void Save(string path, IReadOnlyList<(Bitmap Image, int Delay)> frames)
        {
            if (frames.Count == 0) throw new InvalidOperationException("Capture at least one frame.");
            Save(path, frames[0].Image.Size, frames);
        }

        internal static void Save(string path, Size size, IEnumerable<(Bitmap Image, int Delay)> frames)
        {
            using var entries = frames.GetEnumerator();
            if (!entries.MoveNext()) throw new InvalidOperationException("No valid animation frames.");
            using var output = new BinaryWriter(File.Create(path));
            output.Write("GIF89a"u8);
            output.Write((ushort)size.Width);
            output.Write((ushort)size.Height);
            output.Write(new byte[] { 0x70, 0, 0 });
            output.Write(new byte[] { 0x21, 0xFF, 0x0B });
            output.Write("NETSCAPE2.0"u8);
            output.Write(new byte[] { 3, 1, 0, 0, 0 });
            do
            {
                var frame = entries.Current;
                using var encoded = new MemoryStream();
                frame.Image.Save(encoded, ImageFormat.Gif);
                WriteFrame(output, encoded.ToArray(), frame.Delay);
            } while (entries.MoveNext());
            output.Write((byte)0x3B);
        }

        private static void WriteFrame(BinaryWriter output, byte[] gif, int delay)
        {
            int i = 13;
            int header = gif[10];
            int tableBytes = (header & 0x80) != 0 ? 3 * (2 << (header & 7)) : 0;
            ReadOnlySpan<byte> table = gif.AsSpan(i, tableBytes);
            i += tableBytes;
            int transparent = -1;
            while (i < gif.Length && gif[i] == 0x21)
            {
                int kind = gif[i + 1];
                if (kind == 0xF9 && gif[i + 2] == 4)
                    transparent = (gif[i + 3] & 1) != 0 ? gif[i + 6] : -1;
                i += 2;
                SkipBlocks();
            }
            if (i >= gif.Length || gif[i] != 0x2C) throw new InvalidDataException("Could not encode GIF frame.");
            byte packed = gif[i + 9];
            var descriptor = gif.AsSpan(i, 10);
            i += 10;
            if ((packed & 0x80) != 0)
            {
                int size = 3 * (2 << (packed & 7));
                table = gif.AsSpan(i, size);
                i += size;
            }
            if (table.Length < 6) throw new InvalidDataException("GIF frame has no color table.");

            output.Write(new byte[] { 0x21, 0xF9, 4, (byte)(8 | (transparent >= 0 ? 1 : 0)) });
            output.Write((ushort)Math.Clamp((delay + 5) / 10, 2, ushort.MaxValue));
            output.Write((byte)Math.Max(0, transparent));
            output.Write((byte)0);
            output.Write(descriptor.Slice(0, 9));
            int bits = (int)Math.Log2(table.Length / 3) - 1;
            output.Write((byte)(0x80 | (packed & 0x40) | bits));
            output.Write(table);
            int start = i++;
            SkipBlocks();
            output.Write(gif.AsSpan(start, i - start));

            void SkipBlocks()
            {
                while (i < gif.Length)
                {
                    int n = gif[i++];
                    if (n == 0) return;
                    i += n;
                }
                throw new InvalidDataException("Invalid GIF data block.");
            }
        }
    }
}
