// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal static partial class LegacyRasterEncoder
{
    // RT_FORMAT_RGB (3) explicitly selects RGB, not historical BGR.
    // This truecolor raster variant has no alpha; stored RGB itself is unchanged.
    private static void EncodeSun(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        CheckWorkstationInput(width, height, argb);
        int stride = (width * 3 + 1) & ~1;
        long dataSize = (long)stride * height;
        CheckWorkstationSize(32L + dataSize);
        Span<byte> header = stackalloc byte[32];
        header.Clear();
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x59a66a95);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header[8..], (uint)height);
        BinaryPrimitives.WriteUInt32BigEndian(header[12..], 24);
        BinaryPrimitives.WriteUInt32BigEndian(header[16..], checked((uint)dataSize));
        BinaryPrimitives.WriteUInt32BigEndian(header[20..], 3);
        destination.Write(header);
        WriteWorkstationRgbRows(destination, width, height, argb, stride);
    }

    private static void CheckWorkstationInput(int width, int height, ReadOnlySpan<int> argb)
    {
        if (LegacyRasterDecoder.PixelCount(width, height) != argb.Length)
            throw new InvalidDataException("The source pixel count does not match its dimensions.");
    }

    private static void CheckWorkstationSize(long fileSize)
    {
        if (fileSize > LegacyRasterDecoder.MaxBytes)
            throw new InvalidDataException("The encoded image exceeds the codec pack's 32 MiB file limit.");
    }

    private static void WriteWorkstationRgbRows(Stream destination, int width, int height, ReadOnlySpan<int> argb, int stride)
    {
        // The untouched trailing bytes stay zero on every row for Sun and XWD.
        byte[] row = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            var line = argb.Slice(y * width, width);
            for (int x = 0; x < width; x++)
            {
                uint px = unchecked((uint)line[x]);
                int pos = x * 3;
                row[pos] = unchecked((byte)(px >> 16));
                row[pos + 1] = unchecked((byte)(px >> 8));
                row[pos + 2] = unchecked((byte)px);
            }
            destination.Write(row);
        }
    }
}
