// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal static partial class LegacyRasterDecoder
{
    // DCX is a page directory followed by independently encoded PCX images. Limit
    // the reader to page one even when locating an indexed image's end palette.
    private static LegacyRasterFrame DecodeDcx(ReadOnlySpan<byte> source)
    {
        if (source.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(source) != 0x3ADE68B1u)
            throw new InvalidDataException("Not a DCX image.");
        uint first = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        if (first < 12 || first >= (uint)source.Length)
            throw new InvalidDataException("Invalid first DCX page offset.");
        uint end = (uint)source.Length, previous = first;
        for (int i = 1; i < 1024; i++)
        {
            int cursor = 4 + i * 4;
            if ((uint)(cursor + 4) > first)
                throw new InvalidDataException("Incomplete DCX page directory.");
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(source[cursor..]);
            if (offset == 0) break;
            if (offset <= previous || offset >= (uint)source.Length)
                throw new InvalidDataException("Invalid DCX page directory.");
            if (i == 1) end = offset;
            previous = offset;
        }

        var page = source[(int)first..(int)end];
        if (page.Length < 128 || page[0] != 0x0A || page[1] is not (0 or 2 or 3 or 4 or 5) || page[2] > 1)
            throw new InvalidDataException("Unsupported PCX header in DCX.");
        int width = BinaryPrimitives.ReadUInt16LittleEndian(page[8..]) - BinaryPrimitives.ReadUInt16LittleEndian(page[4..]) + 1;
        int height = BinaryPrimitives.ReadUInt16LittleEndian(page[10..]) - BinaryPrimitives.ReadUInt16LittleEndian(page[6..]) + 1;
        int pixelCount = PixelCount(width, height);
        int bits = page[3], planes = page[65];
        bool rgb = bits == 8 && planes == 3;
        bool indexed8 = bits == 8 && planes == 1;
        bool planar = bits == 1 && planes is >= 1 and <= 4;
        bool packed = planes == 1 && bits is 2 or 4;
        if (!(rgb || indexed8 || planar || packed))
            throw new InvalidDataException("Unsupported PCX color layout in DCX.");
        int bytesPerPlane = BinaryPrimitives.ReadUInt16LittleEndian(page[66..]);
        int needed = (width * bits + 7) / 8;
        // Accept both the normal even scanline and its common unpadded variant.
        if (bytesPerPlane != needed && bytesPerPlane != ((needed + 1) & ~1))
            throw new InvalidDataException("Unsupported PCX scanline width.");
        int rowBytes = bytesPerPlane * planes;
        var raster = page[128..];
        Span<int> palette = stackalloc int[256];
        bool grayscale = indexed8 && BinaryPrimitives.ReadUInt16LittleEndian(page[68..]) == 2;
        int paletteOffset = indexed8 && raster.Length >= 769 && raster[^769] == 0x0C ? raster.Length - 769 : -1;
        if (indexed8 && !grayscale)
        {
            if (paletteOffset < 0) throw new InvalidDataException("Indexed PCX page is missing its 256-color palette.");
            raster = raster[..paletteOffset];
        }
        else if (!rgb && !indexed8)
        {
            bool implicitPalette = page[1] is 0 or 3;
            if (implicitPalette && !(bits == 1 && planes == 1))
                throw new InvalidDataException("Legacy PCX system palettes are not supported.");
            DcxReadPalette(page.Slice(16, 48), palette);
            // Monochrome fax writers often leave both palette entries unset.
            if (bits == 1 && planes == 1 && (implicitPalette || palette[0] == palette[1]))
            {
                palette[0] = Argb(0, 0, 0);
                palette[1] = Argb(255, 255, 255);
            }
        }

        bool raw = page[2] == 0;
        if ((long)height * (raw ? rowBytes : (rowBytes + 62) / 63) > raster.Length)
            throw new InvalidDataException("Truncated PCX raster.");
        byte[] line = new byte[rowBytes];
        int[] pixels = new int[pixelCount];
        int read = 0;
        for (int y = 0; y < height; y++)
        {
            if (raw)
            {
                raster.Slice(read, rowBytes).CopyTo(line);
                read += rowBytes;
            }
            else
                DcxReadRleRow(raster, ref read, line);
            int at = y * width;
            for (int x = 0; x < width; x++)
            {
                if (rgb) pixels[at + x] = Argb(line[x], line[bytesPerPlane + x], line[2 * bytesPerPlane + x]);
                else if (indexed8) pixels[at + x] = line[x];
                else
                {
                    int bit = x * bits;
                    int shift = 8 - bits - (bit & 7);
                    int mask = (1 << bits) - 1;
                    int index = 0;
                    for (int p = 0; p < planes; p++)
                        index |= ((line[p * bytesPerPlane + (bit >> 3)] >> shift) & mask) << (p * bits);
                    pixels[at + x] = palette[index];
                }
            }
        }
        if (indexed8)
        {
            // For grayscale an end palette is optional. Only recognize its marker
            // outside the data actually read; 0x0C is also a valid sample value.
            if (paletteOffset >= read) DcxReadPalette(page[^768..], palette);
            else
                for (int i = 0; i < 256; i++) palette[i] = Argb((byte)i, (byte)i, (byte)i);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = palette[pixels[i]];
        }
        return new LegacyRasterFrame(width, height, pixels);
    }

    private static void DcxReadPalette(ReadOnlySpan<byte> triplets, Span<int> palette)
    {
        for (int i = 0; i < triplets.Length / 3; i++)
            palette[i] = Argb(triplets[3 * i], triplets[3 * i + 1], triplets[3 * i + 2]);
    }

    private static void DcxReadRleRow(ReadOnlySpan<byte> input, ref int read, Span<byte> row)
    {
        int written = 0;
        while (written < row.Length)
        {
            if (read >= input.Length) throw new InvalidDataException("Truncated PCX scanline.");
            byte value = input[read++];
            if (value < 0xC0)
                row[written++] = value;
            else
            {
                int count = value & 63;
                if (count == 0 || count > row.Length - written || read >= input.Length)
                    throw new InvalidDataException("Invalid PCX scanline run.");
                row.Slice(written, count).Fill(input[read++]);
                written += count;
            }
        }
    }
}
