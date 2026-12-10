// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Drawing;
using System.IO;

namespace PaintClone;

internal sealed record LegacyRasterFrame(int Width, int Height, int[] Argb);

// Only called with an ID selected by our own extension table and explicitly enabled by the user.
// No data-driven format sniffing, native plugins or external programs. Every decoder is bounded and read-only.
internal static partial class LegacyRasterDecoder
{
    internal const int MaxBytes = 32 * 1024 * 1024;
    internal const int MaxSide = 16384;
    internal const int MaxPixels = 16 * 1024 * 1024;
    internal static int PixelCount(long width, long height)
    {
        if (width < 1 || height < 1 || width > MaxSide || height > MaxSide || width * height > MaxPixels)
            throw new InvalidDataException($"Image dimensions exceed the codec pack limit ({MaxSide} per side, {MaxPixels:N0} pixels).");
        return (int)(width * height);
    }
    internal static int Argb(byte r, byte g, byte b, byte a = 255) =>
        unchecked((int)((uint)a << 24 | (uint)r << 16 | (uint)g << 8 | b));

    internal static LegacyRasterFrame Decode(string id, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes.Length > MaxBytes) throw new InvalidDataException("Legacy image is empty or exceeds 32 MiB.");
        return id switch
        {
            "sgi" => DecodeSgi(bytes), "sun" => DecodeSun(bytes), "xwd" => DecodeXwd(bytes),
            "dcx" => DecodeDcx(bytes), "wbmp" => DecodeWbmp(bytes), "avs" => DecodeAvs(bytes),
            "mtv" => DecodeMtv(bytes), "hrz" => DecodeHrz(bytes),
            _ => throw new NotSupportedException("Unknown codec reader."),
        };
    }

    internal static Bitmap Load(string id, string path)
    {
        var frame = Decode(id, ImageCodecPack.ReadBoundedFile(path, MaxBytes));
        var bitmap = Px.Make(frame.Width, frame.Height);
        try { Px.Set(bitmap, frame.Argb); return bitmap; }
        catch { bitmap.Dispose(); throw; }
    }

    private static LegacyRasterFrame DecodeAvs(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8) throw new InvalidDataException("Incomplete AVS header.");
        uint width = BinaryPrimitives.ReadUInt32BigEndian(bytes), height = BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]);
        int count = PixelCount(width, height);
        if (8L + 4L * count > bytes.Length) throw new InvalidDataException("Incomplete AVS image.");
        var pixels = new int[count];
        for (int i = 0, pos = 8; i < count; i++, pos += 4)
            pixels[i] = Argb(bytes[pos + 1], bytes[pos + 2], bytes[pos + 3], bytes[pos]);
        return new((int)width, (int)height, pixels);
    }

    private static int ReadWbmpDimension(ReadOnlySpan<byte> bytes, ref int pos)
    {
        int value = 0;
        for (int i = 0; i < 3 && pos < bytes.Length; i++)
        {
            int part = bytes[pos++];
            value = (value << 7) | (part & 127);
            if ((part & 128) == 0) return value;
        }
        throw new InvalidDataException("Invalid wireless bitmap dimensions.");
    }

    private static LegacyRasterFrame DecodeWbmp(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0 || bytes[1] != 0)
            throw new InvalidDataException("Only type 0 wireless bitmaps are supported.");
        int pos = 2, width = ReadWbmpDimension(bytes, ref pos), height = ReadWbmpDimension(bytes, ref pos);
        int count = PixelCount(width, height), stride = (width + 7) / 8;
        if (stride * (long)height != bytes.Length - pos) throw new InvalidDataException("Invalid wireless bitmap data length.");
        var pixels = new int[count];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = (bytes[pos + y * stride + (x >> 3)] & (128 >> (x & 7))) != 0
                    ? unchecked((int)0xffffffff) : unchecked((int)0xff000000);
        return new(width, height, pixels);
    }

    private static int ReadMtvDimension(ReadOnlySpan<byte> header, ref int pos)
    {
        int start = pos, value = 0;
        while (pos < header.Length && header[pos] is >= (byte)'0' and <= (byte)'9')
        {
            value = value * 10 + header[pos++] - '0';
            if (value > MaxSide) throw new InvalidDataException("MTV dimension is too large.");
        }
        if (pos == start) throw new InvalidDataException("Invalid MTV dimensions.");
        return value;
    }

    private static LegacyRasterFrame DecodeMtv(ReadOnlySpan<byte> bytes)
    {
        int headerLength = bytes[..Math.Min(bytes.Length, 64)].IndexOf((byte)'\n');
        if (headerLength < 0) throw new InvalidDataException("Missing MTV header.");
        var header = bytes[..headerLength];
        if (!header.IsEmpty && header[^1] == '\r') header = header[..^1];
        int pos = 0, width = ReadMtvDimension(header, ref pos);
        if (pos >= header.Length || header[pos] is not (32 or 9)) throw new InvalidDataException("Invalid MTV header.");
        while (pos < header.Length && header[pos] is 32 or 9) pos++;
        int height = ReadMtvDimension(header, ref pos);
        if (pos != header.Length) throw new InvalidDataException("Invalid MTV header.");
        int count = PixelCount(width, height);
        pos = headerLength + 1;
        if (3L * count > bytes.Length - pos) throw new InvalidDataException("Incomplete MTV image.");
        var pixels = new int[count];
        for (int i = 0; i < count; i++, pos += 3)
            pixels[i] = Argb(bytes[pos], bytes[pos + 1], bytes[pos + 2]);
        return new(width, height, pixels);
    }

    private static LegacyRasterFrame DecodeHrz(ReadOnlySpan<byte> bytes)
    {
        const int width = 256, height = 240;
        if (bytes.Length != width * height * 3) throw new InvalidDataException("An HRZ image must contain exactly 256 × 240 RGB samples.");
        var pixels = new int[width * height];
        for (int i = 0, pos = 0; i < pixels.Length; i++, pos += 3)
        {
            byte r = bytes[pos], g = bytes[pos + 1], b = bytes[pos + 2];
            if ((r | g | b) > 63) throw new InvalidDataException("HRZ channels must be 6-bit.");
            pixels[i] = Argb((byte)(r << 2), (byte)(g << 2), (byte)(b << 2));
        }
        return new(width, height, pixels);
    }
}
