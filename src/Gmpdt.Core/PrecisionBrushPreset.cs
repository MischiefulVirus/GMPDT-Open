// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace PaintClone;

/// <summary>Portable standalone data for a precision raster brush; contains no references or executable content.</summary>
internal sealed class PrecisionBrushPreset
{
    private static ReadOnlySpan<byte> Magic => "GMP16BR\0"u8;
    private const byte Version = 1, TextureFlag = 1;
    private const int HeaderSize = 28, DigestSize = 32;
    internal const string Extension = ".gmp16brush";
    internal const int MaximumEncodedBytes = HeaderSize + HighDepthPng.PaintTexture.MaxTextureSide *
        HighDepthPng.PaintTexture.MaxTextureSide * sizeof(ushort) + DigestSize;
    internal static PrecisionBrushPreset Default { get; } = new(12, ushort.MaxValue, ushort.MaxValue);

    internal double Diameter { get; }
    internal ushort Opacity { get; }
    internal ushort Hardness { get; }
    internal HighDepthPng.PaintTexture? Texture { get; }

    internal PrecisionBrushPreset(double diameter, ushort opacity, ushort hardness, HighDepthPng.PaintTexture? texture = null)
    {
        if (!ValidDiameter(diameter))
            throw new ArgumentOutOfRangeException(nameof(diameter), "Brush diameter must be between 1 and 256 pixels.");
        (Diameter, Opacity, Hardness, Texture) = (diameter, opacity, hardness, texture);
    }

    internal HighDepthPng.PaintStrokeStyle? CreateStyle() => Hardness == ushort.MaxValue && Texture == null
        ? null : new HighDepthPng.PaintStrokeStyle(Hardness, Texture);

    /// <summary>Read one complete frame, even on non-seekable streams. Do not mutate a brush on failure.</summary>
    internal static PrecisionBrushPreset Load(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanRead) throw new ArgumentException("The precision brush preset stream must be readable.", nameof(input));

        Span<byte> header = stackalloc byte[HeaderSize];
        ReadFrameBytes(input, header);
        if (!header[..8].SequenceEqual(Magic))
            throw new InvalidDataException("Not a GMPDT precision brush preset.");
        if (header[8] != Version)
            throw new InvalidDataException("Unsupported precision brush preset version.");
        if ((header[9] & ~TextureFlag) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(header[10..]) != 0)
            throw new InvalidDataException("Unsupported precision brush preset flags.");
        double diameter = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(header[12..]));
        if (!ValidDiameter(diameter)) throw new InvalidDataException("Invalid precision brush diameter.");

        ushort opacity = BinaryPrimitives.ReadUInt16LittleEndian(header[20..]);
        ushort hardness = BinaryPrimitives.ReadUInt16LittleEndian(header[22..]);
        int width = BinaryPrimitives.ReadUInt16LittleEndian(header[24..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(header[26..]);
        bool hasTexture = (header[9] & TextureFlag) != 0;
        int maxSide = HighDepthPng.PaintTexture.MaxTextureSide;
        if (hasTexture ? width < 1 || width > maxSide || height < 1 || height > maxSide : width != 0 || height != 0)
            throw new InvalidDataException("Invalid precision brush texture dimensions.");

        // Dimensions and flags were validated before allocating; the whole
        // self-contained payload is tightly bounded regardless of input size.
        int count = width * height;
        var bytes = new byte[HeaderSize + count * sizeof(ushort)];
        header.CopyTo(bytes);
        Span<byte> coverage = bytes.AsSpan(HeaderSize);
        ReadFrameBytes(input, coverage);
        Span<byte> digest = stackalloc byte[DigestSize];
        ReadFrameBytes(input, digest);
        if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected data after the precision brush preset.");
        Span<byte> computed = stackalloc byte[DigestSize];
        SHA256.HashData(bytes, computed);
        if (!CryptographicOperations.FixedTimeEquals(digest, computed))
            throw new InvalidDataException("The precision brush preset failed its integrity check.");

        HighDepthPng.PaintTexture? texture = null;
        if (hasTexture)
        {
            var samples = new ushort[count];
            for (int i = 0; i < count; i++)
                samples[i] = BinaryPrimitives.ReadUInt16LittleEndian(coverage[(i * sizeof(ushort))..]);
            texture = HighDepthPng.PaintTexture.FromExactCoverage(width, height, samples);
        }
        return new PrecisionBrushPreset(diameter, opacity, hardness, texture);
    }

    internal void Save(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite) throw new ArgumentException("The precision brush preset stream must be writable.", nameof(output));
        int width = Texture?.Width ?? 0, height = Texture?.Height ?? 0;
        var bytes = new byte[HeaderSize + width * height * sizeof(ushort)];
        Span<byte> data = bytes;
        Magic.CopyTo(data);
        data[8] = Version;
        data[9] = Texture == null ? (byte)0 : TextureFlag;
        BinaryPrimitives.WriteInt64LittleEndian(data[12..], BitConverter.DoubleToInt64Bits(Diameter));
        BinaryPrimitives.WriteUInt16LittleEndian(data[20..], Opacity);
        BinaryPrimitives.WriteUInt16LittleEndian(data[22..], Hardness);
        BinaryPrimitives.WriteUInt16LittleEndian(data[24..], (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(data[26..], (ushort)height);
        if (Texture != null)
        {
            int index = HeaderSize;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++, index += sizeof(ushort))
                    BinaryPrimitives.WriteUInt16LittleEndian(data[index..], Texture.Sample(x, y));
        }
        Span<byte> digest = stackalloc byte[DigestSize];
        SHA256.HashData(data, digest);
        output.Write(data);
        output.Write(digest);
    }

    private static bool ValidDiameter(double value) => double.IsFinite(value) && value is >= 1 and <= 256;

    private static void ReadFrameBytes(Stream input, Span<byte> target)
    {
        if (input.ReadAtLeast(target, target.Length, throwOnEndOfStream: false) != target.Length)
            throw new InvalidDataException("Truncated precision brush preset.");
    }
}
