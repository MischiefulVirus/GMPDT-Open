// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal static partial class LegacyRasterDecoder
{
    private static LegacyRasterFrame DecodeSun(ReadOnlySpan<byte> source)
    {
        if (source.Length < 32 || BinaryPrimitives.ReadUInt32BigEndian(source) != 0x59a66a95)
            throw new InvalidDataException("Not a Sun rasterfile.");
        uint widthField = BinaryPrimitives.ReadUInt32BigEndian(source[4..]);
        uint heightField = BinaryPrimitives.ReadUInt32BigEndian(source[8..]);
        int count = PixelCount(widthField, heightField);
        int width = (int)widthField, height = (int)heightField;
        uint depth = BinaryPrimitives.ReadUInt32BigEndian(source[12..]);
        uint length = BinaryPrimitives.ReadUInt32BigEndian(source[16..]);
        uint type = BinaryPrimitives.ReadUInt32BigEndian(source[20..]);
        uint map = BinaryPrimitives.ReadUInt32BigEndian(source[24..]);
        uint mapLength = BinaryPrimitives.ReadUInt32BigEndian(source[28..]);
        if (depth is not (1 or 8 or 24) || type > 3)
            throw new InvalidDataException("Only 1-, 8-, and 24-bit Sun raster images are supported.");
        if (map > 1 || (map == 0 && mapLength != 0) ||
            (map == 1 && (depth != 8 || mapLength is 0 or > 768 || mapLength % 3 != 0)) ||
            mapLength > source.Length - 32)
            throw new InvalidDataException("Unsupported or incomplete Sun colormap.");

        int stride = ((width * (int)depth + 15) / 16) * 2;
        int rawSize = checked(stride * height);
        if (type == 0 && length == 0) length = (uint)rawSize;
        int dataStart = 32 + (int)mapLength;
        if (length == 0 || length > source.Length - dataStart ||
            (type != 2 && length != rawSize) || (type == 2 && (long)length * 256 < rawSize))
            throw new InvalidDataException("Sun raster data length does not match the image.");
        var data = source.Slice(dataStart, (int)length);
        var mapData = source.Slice(32, (int)mapLength);
        int mapEntries = mapData.Length / 3;
        var reader = new SunRleReader(data);
        byte[] rowBuffer = type == 2 ? new byte[stride] : Array.Empty<byte>();
        int[] pixels = new int[count];
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row;
            if (type == 2)
            {
                reader.Read(rowBuffer);
                row = rowBuffer;
            }
            else row = data.Slice(y * stride, stride);
            int dest = y * width;
            for (int x = 0; x < width; x++)
            {
                if (depth == 1)
                {
                    // The default monochrome map is white paper (0), black ink (1).
                    byte gray = (row[x >> 3] & (128 >> (x & 7))) == 0 ? (byte)255 : (byte)0;
                    pixels[dest + x] = Argb(gray, gray, gray);
                }
                else if (depth == 8)
                {
                    byte v = row[x];
                    if (map == 0) pixels[dest + x] = Argb(v, v, v);
                    else
                    {
                        if (v >= mapEntries) throw new InvalidDataException("Undefined Sun palette entry.");
                        pixels[dest + x] = Argb(mapData[v], mapData[mapEntries + v], mapData[2 * mapEntries + v]);
                    }
                }
                else
                {
                    int i = x * 3;
                    pixels[dest + x] = type == 3
                        ? Argb(row[i], row[i + 1], row[i + 2])
                        : Argb(row[i + 2], row[i + 1], row[i]);
                }
            }
        }
        if (type == 2 && !reader.Complete)
            throw new InvalidDataException("Excess Sun raster RLE data.");
        return new LegacyRasterFrame(width, height, pixels);
    }

    // A run can cross a padded scanline boundary. Decode into a single row at
    // a time rather than allocating a second image the size of the output.
    private ref struct SunRleReader
    {
        private ReadOnlySpan<byte> _data;
        private byte _value;
        private int _remaining;

        public SunRleReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            _value = 0;
            _remaining = 0;
        }

        public bool Complete => _remaining == 0 && _data.IsEmpty;

        private byte NextByte()
        {
            if (_data.IsEmpty) throw new InvalidDataException("Truncated Sun raster RLE packet.");
            byte value = _data[0];
            _data = _data[1..];
            return value;
        }

        public void Read(Span<byte> row)
        {
            while (!row.IsEmpty)
            {
                if (_remaining == 0)
                {
                    _value = NextByte();
                    _remaining = 1;
                    if (_value == 128)
                    {
                        int count = NextByte();
                        if (count != 0)
                        {
                            _remaining = count + 1;
                            _value = NextByte();
                        }
                    }
                }
                int take = Math.Min(_remaining, row.Length);
                row[..take].Fill(_value);
                row = row[take..];
                _remaining -= take;
            }
        }
    }
}
