// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal static partial class LegacyRasterDecoder
{
    private static LegacyRasterFrame DecodeSgi(ReadOnlySpan<byte> source)
    {
        const int headerSize = 512;
        if (source.Length < headerSize || BinaryPrimitives.ReadUInt16BigEndian(source) != 474)
            throw new InvalidDataException("Not an SGI image.");
        int storage = source[2], sampleSize = source[3];
        int dimension = BinaryPrimitives.ReadUInt16BigEndian(source[4..]);
        int width = BinaryPrimitives.ReadUInt16BigEndian(source[6..]);
        int height = BinaryPrimitives.ReadUInt16BigEndian(source[8..]);
        int channels = BinaryPrimitives.ReadUInt16BigEndian(source[10..]);
        if (storage is not (0 or 1) || sampleSize is not (1 or 2) ||
            dimension is < 1 or > 3 || channels is < 1 or > 4 ||
            (dimension == 1 && height != 1) || (dimension < 3 && channels != 1) ||
            BinaryPrimitives.ReadUInt32BigEndian(source[104..]) != 0)
            throw new InvalidDataException("Unsupported SGI storage, dimension, or colormap.");
        int count = PixelCount(width, height);
        int rows = height * channels;
        int rowSize = width * sampleSize;
        int firstData = headerSize + (storage == 1 ? rows * 8 : 0);
        if (source.Length < firstData ||
            (storage == 0 && (long)rowSize * rows > source.Length - firstData))
            throw new InvalidDataException("Truncated SGI image data.");

        if (storage == 1)
        {
            // Row table entries can share data, and need not have increasing offsets.
            // The per-row work bound is still one scanline of output.
            for (int i = 0; i < rows; i++)
            {
                uint start = BinaryPrimitives.ReadUInt32BigEndian(source[(headerSize + i * 4)..]);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(source[(headerSize + (rows + i) * 4)..]);
                if (start < firstData || length < 2 * sampleSize || length > (width * 2 + 1) * sampleSize ||
                    length % sampleSize != 0 || (long)start + length > source.Length)
                    throw new InvalidDataException("Invalid SGI compressed row table.");
            }
        }

        int[] pixels = new int[count];
        byte[] row = new byte[width];
        for (int c = 0; c < channels; c++)
        for (int y = 0; y < height; y++)
        {
            // SGI's origin is the lower left, and its planes are stored separately.
            int i = c * height + y;
            if (storage == 0)
            {
                var raw = source.Slice(firstData + i * rowSize, rowSize);
                if (sampleSize == 1) raw.CopyTo(row);
                else for (int x = 0; x < width; x++)
                    row[x] = SgiToByte(BinaryPrimitives.ReadUInt16BigEndian(raw[(x * 2)..]));
            }
            else
            {
                int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(source[(headerSize + i * 4)..]);
                int length = (int)BinaryPrimitives.ReadUInt32BigEndian(source[(headerSize + (rows + i) * 4)..]);
                SgiUnpackRow(source.Slice(offset, length), sampleSize, row);
            }

            int start = (height - y - 1) * width;
            for (int x = 0; x < width; x++)
            {
                int index = start + x;
                byte v = row[x];
                pixels[index] = c switch
                {
                    0 when channels < 3 => Argb(v, v, v),
                    0 => Argb(v, 0, 0),
                    1 when channels >= 3 => pixels[index] | v << 8,
                    2 => pixels[index] | v,
                    _ => (pixels[index] & 0x00ffffff) | (v << 24)
                };
            }
        }
        return new LegacyRasterFrame(width, height, pixels);
    }

    private static byte SgiToByte(int sample) => (byte)((sample + 128) / 257);

    private static int SgiTakeSample(ref ReadOnlySpan<byte> data, int sampleSize)
    {
        if (data.Length < sampleSize) throw new InvalidDataException("Truncated SGI packet.");
        int value = sampleSize == 1 ? data[0] : BinaryPrimitives.ReadUInt16BigEndian(data);
        data = data[sampleSize..];
        return value;
    }

    private static void SgiUnpackRow(ReadOnlySpan<byte> data, int sampleSize, Span<byte> row)
    {
        int x = 0;
        while (!data.IsEmpty)
        {
            int control = SgiTakeSample(ref data, sampleSize);
            if (control > 255) throw new InvalidDataException("Invalid SGI packet header.");
            int length = control & 127;
            if (length == 0)
            {
                if (x == row.Length && data.IsEmpty) return;
                break;
            }
            if (length > row.Length - x) break;
            if ((control & 128) == 0)
            {
                int value = SgiTakeSample(ref data, sampleSize);
                row.Slice(x, length).Fill(sampleSize == 1 ? (byte)value : SgiToByte(value));
                x += length;
            }
            else
            {
                for (int i = 0; i < length; i++)
                {
                    int value = SgiTakeSample(ref data, sampleSize);
                    row[x++] = sampleSize == 1 ? (byte)value : SgiToByte(value);
                }
            }
        }
        throw new InvalidDataException("SGI packets did not describe one complete row.");
    }
}
