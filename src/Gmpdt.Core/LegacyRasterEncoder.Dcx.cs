// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal static partial class LegacyRasterEncoder
{
    // One page, three 8-bit color planes. No seeking or native codec is required.
    private static void EncodeDcx(Stream destination, int width, int height, ReadOnlySpan<int> argb)
    {
        const int directoryBytes = 4 + 1024 * 4;
        int stride = (width + 1) & ~1; // PCX pads *each plane* to an even number of bytes.
        byte[] header = new byte[directoryBytes + 128];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x3ADE68B1u);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), directoryBytes);
        var page = header.AsSpan(directoryBytes);
        page[0] = 10; // PC Paintbrush
        page[1] = 5;  // version supporting 24-bit images
        page[2] = 1;  // PCX RLE
        page[3] = 8;  // per plane
        BinaryPrimitives.WriteUInt16LittleEndian(page[8..], checked((ushort)(width - 1)));
        BinaryPrimitives.WriteUInt16LittleEndian(page[10..], checked((ushort)(height - 1)));
        BinaryPrimitives.WriteUInt16LittleEndian(page[12..], 72);
        BinaryPrimitives.WriteUInt16LittleEndian(page[14..], 72);
        page[65] = 3; // red, green, blue; PCX RGB has no alpha
        BinaryPrimitives.WriteUInt16LittleEndian(page[66..], checked((ushort)stride));
        BinaryPrimitives.WriteUInt16LittleEndian(page[68..], 1); // color
        destination.Write(header);

        byte[] line = new byte[3 * stride];
        byte[] encoded = new byte[2 * line.Length]; // worst case: one escape per sample
        for (int y = 0; y < height; y++)
        {
            var row = argb.Slice(y * width, width);
            for (int x = 0; x < row.Length; x++)
            {
                int pixel = row[x];
                line[x] = (byte)(pixel >> 16);
                line[stride + x] = (byte)(pixel >> 8);
                line[2 * stride + x] = (byte)pixel;
            }
            // Leave the zero-initialized padding untouched. Break runs at each
            // plane boundary for old readers that expand one plane at a time.
            int written = 0;
            for (int plane = 0; plane < 3; plane++)
            {
                int pos = stride * plane, end = pos + stride;
                while (pos < end)
                {
                    byte value = line[pos++];
                    int count = 1;
                    while (pos < end && count < 63 && line[pos] == value)
                    {
                        pos++;
                        count++;
                    }
                    if (count != 1 || value >= 0xC0)
                        encoded[written++] = (byte)(0xC0 | count);
                    encoded[written++] = value;
                }
            }
            destination.Write(encoded.AsSpan(0, written));
        }
    }
}
