// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;

namespace PaintClone;

internal static partial class LegacyRasterDecoder
{
    private static LegacyRasterFrame DecodeXwd(ReadOnlySpan<byte> source)
    {
        // Version 7 file headers and color records are always big-endian.
        // The packed pixels have an independent byte order specified by the header.
        if (source.Length < 100 || XwdField(source, 1) != 7 || XwdField(source, 2) != 2)
            throw new InvalidDataException("Only version 7 ZPixmap XWD images are supported.");
        uint headerSize = XwdField(source, 0), depth = XwdField(source, 3);
        uint widthField = XwdField(source, 4), heightField = XwdField(source, 5);
        int count = PixelCount(widthField, heightField);
        int width = (int)widthField, height = (int)heightField;
        uint order = XwdField(source, 7), unit = XwdField(source, 8), pad = XwdField(source, 10);
        uint bpp = XwdField(source, 11), stride = XwdField(source, 12);
        uint visual = XwdField(source, 13), numColors = XwdField(source, 19);
        if (headerSize < 100 || headerSize > source.Length || XwdField(source, 6) != 0 ||
            order > 1 || XwdField(source, 9) > 1 || unit is not (8 or 16 or 32) ||
            pad is not (8 or 16 or 32) || bpp is not (8 or 16 or 24 or 32) ||
            depth == 0 || depth > bpp || visual > 5 || numColors > 65536)
            throw new InvalidDataException("Unsupported XWD pixmap layout.");

        long start = (long)headerSize + numColors * 12L;
        long minStride = (((long)width * bpp + pad - 1) / pad) * (pad / 8);
        if (stride < minStride || start + stride * (long)height > source.Length)
            throw new InvalidDataException("Truncated XWD colormap or pixel data.");

        bool indexed = visual <= 3;
        int[] palette = Array.Empty<int>();
        bool[] defined = Array.Empty<bool>();
        XwdMask red = default, green = default, blue = default;
        if (indexed)
        {
            if (bpp != 8 || numColors == 0 || numColors > 1u << (int)depth)
                throw new InvalidDataException("Only 8-bit indexed XWD images with a colormap are supported.");
            palette = new int[1 << (int)depth];
            defined = new bool[palette.Length];
            for (int i = 0; i < (int)numColors; i++)
            {
                var entry = source.Slice((int)headerSize + 12 * i, 12);
                uint index = BinaryPrimitives.ReadUInt32BigEndian(entry);
                if (index >= palette.Length || defined[index]) throw new InvalidDataException("Invalid XWD colormap index.");
                defined[index] = true;
                palette[index] = Argb(XwdColor(entry[4..]), XwdColor(entry[6..]), XwdColor(entry[8..]));
            }
        }
        else
        {
            // DirectColor dumps without a colormap use linear component masks.
            // Arbitrary DirectColor lookup ramps are not equivalent to TrueColor.
            if (visual == 5 && numColors != 0)
                throw new InvalidDataException("XWD DirectColor lookup ramps are not supported.");
            uint r = XwdField(source, 14), g = XwdField(source, 15), b = XwdField(source, 16);
            uint all = r | g | b;
            if ((r & g) != 0 || (r & b) != 0 || (g & b) != 0 ||
                (bpp < 32 && (all >> (int)bpp) != 0) || BitOperations.PopCount(all) > depth)
                throw new InvalidDataException("Invalid XWD RGB component masks.");
            red = new XwdMask(r); green = new XwdMask(g); blue = new XwdMask(b);
        }

        int bytes = (int)bpp / 8;
        int[] pixels = new int[count];
        for (int y = 0; y < height; y++)
        {
            var row = source.Slice((int)(start + (long)y * stride), width * bytes);
            for (int x = 0; x < width; x++)
            {
                int dest = y * width + x, offset = x * bytes;
                if (indexed)
                {
                    byte index = row[offset];
                    if (index >= defined.Length || !defined[index]) throw new InvalidDataException("Undefined XWD color.");
                    pixels[dest] = palette[index];
                    continue;
                }
                uint pixel = 0;
                for (int j = 0; j < bytes; j++)
                    pixel |= (uint)row[offset + j] << ((order == 0 ? j : bytes - 1 - j) * 8);
                pixels[dest] = Argb(red.Read(pixel), green.Read(pixel), blue.Read(pixel));
            }
        }
        return new LegacyRasterFrame(width, height, pixels);
    }

    private static uint XwdField(ReadOnlySpan<byte> header, int index) =>
        BinaryPrimitives.ReadUInt32BigEndian(header[(index * 4)..]);

    private static byte XwdColor(ReadOnlySpan<byte> sample) =>
        (byte)((BinaryPrimitives.ReadUInt16BigEndian(sample) + 128) / 257);

    private readonly struct XwdMask
    {
        private readonly int _shift;
        private readonly uint _max;

        public XwdMask(uint mask)
        {
            _shift = BitOperations.TrailingZeroCount(mask);
            _max = mask >> _shift;
            if (mask == 0 || (_max & ((ulong)_max + 1)) != 0)
                throw new InvalidDataException("XWD RGB masks must have contiguous nonzero bits.");
        }

        public byte Read(uint pixel) => (byte)((((pixel >> _shift) & _max) * 255UL + _max / 2) / _max);
    }
}
