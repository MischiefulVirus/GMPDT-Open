// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal static partial class LegacyRasterEncoder
{
    // X11 XWD v7: ZPixmap, TrueColor, 24 bits/pixel. TrueColor has no alpha.
    private static void EncodeXwd(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        CheckWorkstationInput(width, height, argb);
        const int headerSize = 106; // 25 big-endian UInt32s, then "GMPDT" and its NUL.
        int stride = (width * 3 + 3) & ~3;
        CheckWorkstationSize(headerSize + (long)stride * height);
        ReadOnlySpan<uint> fields = stackalloc uint[]
        {
            headerSize, 7, 2, 24, (uint)width, (uint)height, 0, // format, depth, size, xoffset
            1, 32, 1, 32, 24, (uint)stride, // MSB first, 32-bit scanline padding
            4, 0x00ff0000, 0x0000ff00, 0x000000ff, 8, 256, 0, // TrueColor, no color records
            (uint)width, (uint)height, 0, 0, 0 // original window size, location and border
        };
        Span<byte> header = stackalloc byte[headerSize];
        for (int i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteUInt32BigEndian(header[(i * 4)..], fields[i]);
        "GMPDT\0"u8.CopyTo(header[100..]);
        destination.Write(header);
        WriteWorkstationRgbRows(destination, width, height, argb, stride);
    }
}
