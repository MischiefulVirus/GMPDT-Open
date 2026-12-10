// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace PaintClone;

internal static partial class LegacyRasterEncoder
{
    private static void EncodeAvs(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        CheckSimpleExport(8L + (long)width * height * 4);
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)height);
        destination.Write(header);
        var row = new byte[checked(width * 4)];
        for (int y = 0; y < height; y++)
        {
            var input = argb.Slice(y * width, width);
            for (int x = 0; x < width; x++)
            {
                // AVS X stores straight A/R/G/B byte order.
                BinaryPrimitives.WriteUInt32BigEndian(row.AsSpan(x * 4), unchecked((uint)input[x]));
            }
            destination.Write(row);
        }
    }

    private static void EncodeMtv(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"{width} {height}\n"));
        CheckSimpleExport(header.Length + (long)width * height * 3);
        destination.Write(header);
        WriteSimpleRgb(destination, width, height, argb, 0);
    }

    private static void EncodeHrz(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        if (width != 256 || height != 240)
            throw new InvalidDataException("HRZ export requires a 256 × 240 image. Resize a copy first if needed.");
        WriteSimpleRgb(destination, width, height, argb, 2);
    }

    private static void WriteSimpleRgb(Stream destination, int width, int height, ReadOnlySpan<int> argb, int shift)
    {
        var row = new byte[checked(width * 3)];
        for (int y = 0; y < height; y++)
        {
            var input = argb.Slice(y * width, width);
            for (int x = 0, offset = 0; x < width; x++)
            {
                int pixel = input[x];
                row[offset++] = (byte)(((pixel >> 16) & 255) >> shift);
                row[offset++] = (byte)(((pixel >> 8) & 255) >> shift);
                row[offset++] = (byte)((pixel & 255) >> shift);
            }
            destination.Write(row);
        }
    }

    private static void EncodeWbmp(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        int stride = (width + 7) / 8;
        CheckSimpleExport(8L + (long)height * stride);
        destination.WriteByte(0); // WBMP type field: uncompressed monochrome.
        destination.WriteByte(0); // Fixed header, no external extensions.
        WriteWbmpDimension(destination, width);
        WriteWbmpDimension(destination, height);
        var row = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            Array.Clear(row);
            var input = argb.Slice(y * width, width);
            for (int x = 0; x < width; x++)
            {
                int pixel = input[x];
                int luminance = 2126 * ((pixel >> 16) & 255)
                              + 7152 * ((pixel >> 8) & 255)
                              + 722 * (pixel & 255);
                if (luminance >= 1_280_000)
                    row[x >> 3] |= (byte)(0x80 >> (x & 7)); // A 1 bit represents white.
            }
            destination.Write(row);
        }
    }

    private static void WriteWbmpDimension(Stream destination, int dimension)
    {
        // WBMP multi-byte integers use base-128, big-endian 7-bit digits.
        if (dimension >= 16_384) destination.WriteByte((byte)((dimension >> 14) | 0x80));
        if (dimension >= 128) destination.WriteByte((byte)(((dimension >> 7) & 127) | 0x80));
        destination.WriteByte((byte)(dimension & 127));
    }

    private static void CheckSimpleExport(long size)
    {
        if (size > LegacyRasterDecoder.MaxBytes)
            throw new InvalidDataException("Legacy export would exceed the 32 MiB limit.");
    }
}
