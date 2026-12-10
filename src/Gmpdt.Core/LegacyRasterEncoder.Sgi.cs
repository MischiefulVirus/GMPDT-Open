// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal static partial class LegacyRasterEncoder
{
    // Standard uncompressed SGI stores one full component plane at a time,
    // starting at the bottom of the image. Preserve a fourth plane if needed.
    private static void EncodeSgi(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        CheckWorkstationInput(width, height, argb);
        int planes = 3;
        foreach (int px in argb)
            if ((uint)px >> 24 != 255) { planes = 4; break; }
        CheckWorkstationSize(512L + (long)planes * argb.Length);

        Span<byte> header = stackalloc byte[512];
        header.Clear();
        BinaryPrimitives.WriteUInt16BigEndian(header, 474);
        header[3] = 1; // storage=0 (raw), one byte per channel
        BinaryPrimitives.WriteUInt16BigEndian(header[4..], 3);
        BinaryPrimitives.WriteUInt16BigEndian(header[6..], checked((ushort)width));
        BinaryPrimitives.WriteUInt16BigEndian(header[8..], checked((ushort)height));
        BinaryPrimitives.WriteUInt16BigEndian(header[10..], (ushort)planes);
        BinaryPrimitives.WriteUInt32BigEndian(header[16..], 255);
        destination.Write(header);

        byte[] row = new byte[width];
        for (int plane = 0; plane < planes; plane++)
        {
            int shift = plane switch { 0 => 16, 1 => 8, 2 => 0, _ => 24 };
            for (int y = height - 1; y >= 0; y--)
            {
                var line = argb.Slice(y * width, width);
                for (int x = 0; x < width; x++) row[x] = unchecked((byte)((uint)line[x] >> shift));
                destination.Write(row);
            }
        }
    }
}
