// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    private const int PsdHeaderSize = 26, PsdMaxSide = 30_000;
    private const int PsdMaxFileBytes = 64 * 1024 * 1024, PsdMaxResourceBytes = 8 * 1024 * 1024;
    private const int PsdMaxResources = 4096;

    // A routing probe, not an acceptance check. In particular, an RGB16 file
    // with layers or unsupported compression should receive a precision-import
    // error, not be silently opened as its flattened preview.
    internal static bool LooksLikeSixteenBitPsd(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Span<byte> header = stackalloc byte[PsdHeaderSize];
        return input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
            header[..4].SequenceEqual("8BPS"u8) &&
            BinaryPrimitives.ReadUInt16BigEndian(header[4..6]) is 1 or 2 &&
            BinaryPrimitives.ReadUInt16BigEndian(header[22..24]) == 16;
    }

    /// <summary>Read the original native samples of a strictly flattened RGB16
    /// PSD v1. No color conversion, composite fallback, or 8-bit image is used.</summary>
    internal static HighDepthPng ReadFlattenedRgb16Psd(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanRead || !input.CanSeek)
            throw new ArgumentException("The PSD input must be a readable, seekable stream.", nameof(input));
        long remaining = input.Length - input.Position;
        if (remaining < PsdHeaderSize + 14) throw new InvalidDataException("Truncated precision PSD.");
        if (remaining > PsdMaxFileBytes) throw new InvalidDataException("Precision PSD import supports files up to 64 MiB.");

        try { return ReadFlatPsdPayload(input); }
        catch (EndOfStreamException error) { throw new InvalidDataException("Truncated precision PSD.", error); }
    }

    private static HighDepthPng ReadFlatPsdPayload(Stream input)
    {
        // Header and section offsets follow Adobe's Photoshop File Formats Specification.
        Span<byte> header = stackalloc byte[PsdHeaderSize];
        input.ReadExactly(header);
        if (!header[..4].SequenceEqual("8BPS"u8))
            throw new InvalidDataException("This file does not have a Photoshop PSD signature.");
        if (BinaryPrimitives.ReadUInt16BigEndian(header[4..6]) != 1)
            throw UnsupportedPsd16("PSD versions other than v1 (including PSB)");
        if (header[6..12].IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException("The Photoshop PSD header has nonzero reserved bytes.");

        ushort channels = BinaryPrimitives.ReadUInt16BigEndian(header[12..14]);
        uint heightValue = BinaryPrimitives.ReadUInt32BigEndian(header[14..18]);
        uint widthValue = BinaryPrimitives.ReadUInt32BigEndian(header[18..22]);
        ushort depth = BinaryPrimitives.ReadUInt16BigEndian(header[22..24]);
        ushort mode = BinaryPrimitives.ReadUInt16BigEndian(header[24..26]);
        if (channels != 3 || depth != 16 || mode != 3)
            throw UnsupportedPsd16("anything other than opaque RGB with exactly three 16-bit channels");
        if (widthValue is 0 or > PsdMaxSide || heightValue is 0 or > PsdMaxSide ||
            (long)widthValue * heightValue > MaxPixels)
            throw new InvalidDataException("Precision PSD import is limited to 8,388,608 pixels and 30,000 pixels per side.");
        int width = (int)widthValue, height = (int)heightValue;

        uint colorBytes = ReadPsd16UInt32(input);
        if (colorBytes > input.Length - input.Position - 10)
            throw new InvalidDataException("Invalid precision PSD color-mode section length.");
        if (colorBytes != 0) throw UnsupportedPsd16("RGB color-mode payloads");
        ReadPsd16ImageResources(input);
        uint layerBytes = ReadPsd16UInt32(input);
        if (layerBytes > input.Length - input.Position - 2)
            throw new InvalidDataException("Invalid precision PSD layer and mask section length.");
        if (layerBytes != 0)
            throw UnsupportedPsd16("nonempty layer or mask sections");

        Span<byte> compression = stackalloc byte[2];
        input.ReadExactly(compression);
        int compressionMethod = BinaryPrimitives.ReadUInt16BigEndian(compression);
        if (compressionMethod is not (0 or 1))
            throw UnsupportedPsd16("this image compression; choose raw or PackBits/RLE planar data");
        int scanlines = checked(height * channels);
        byte[]? packedLengths = null;
        if (compressionMethod == 1)
        {
            // PSD v1 stores one big-endian byte count per row, channel by channel.
            // Validate the whole table before allocating/decompressing any image tiles.
            int tableSize = checked(scanlines * 2);
            if (input.Length - input.Position < tableSize)
                throw new InvalidDataException("Truncated precision PSD RLE scanline table.");
            packedLengths = new byte[tableSize];
            input.ReadExactly(packedLengths);
            long packedBytes = 0;
            for (int i = 0; i < packedLengths.Length; i += 2)
            {
                ushort length = BinaryPrimitives.ReadUInt16BigEndian(packedLengths.AsSpan(i, 2));
                if (length == 0) throw new InvalidDataException("Empty precision PSD RLE scanline.");
                packedBytes += length;
            }
            if (packedBytes != input.Length - input.Position)
                throw new InvalidDataException("Precision PSD RLE row sizes do not match the image payload.");
        }
        else
        {
            long pixelBytes = (long)width * scanlines * sizeof(ushort);
            long available = input.Length - input.Position;
            if (available != pixelBytes)
                throw new InvalidDataException(available < pixelBytes
                    ? "Truncated precision PSD image planes."
                    : "Unexpected data after the three precision PSD image planes.");
        }

        var pixels = PrecisionTileRaster.Blank(width, height, channels).Edit();
        byte[] row = new byte[width * sizeof(ushort)];
        for (int channel = 0; channel < channels; channel++)
            for (int y = 0; y < height; y++)
            {
                if (packedLengths is null) input.ReadExactly(row);
                else
                {
                    int index = (channel * height + y) * 2;
                    int encodedLength = BinaryPrimitives.ReadUInt16BigEndian(packedLengths.AsSpan(index, 2));
                    LayeredPsd.ReadPackBitsRow(input, encodedLength, row);
                }
                for (int x = 0; x < width; x++)
                    pixels.Set(x, y, channel, BinaryPrimitives.ReadUInt16BigEndian(row.AsSpan(x * 2, 2)));
            }
        return new HighDepthPng(width, height, 2, 3, pixels.Freeze(), new());
    }

    private static void ReadPsd16ImageResources(Stream input)
    {
        uint length = ReadPsd16UInt32(input);
        if (length > PsdMaxResourceBytes || length > input.Length - input.Position - 6)
            throw new InvalidDataException("Invalid precision PSD image-resource length (maximum 8 MiB).");

        long end = input.Position + length;
        Span<byte> header = stackalloc byte[7]; // 8BIM + identifier + Pascal name byte count
        int count = 0;
        while (input.Position < end)
        {
            if (++count > PsdMaxResources)
                throw new InvalidDataException("The precision PSD contains too many image-resource records.");
            if (end - input.Position < 12)
                throw new InvalidDataException("Truncated precision PSD image resource.");
            input.ReadExactly(header);
            if (!header[..4].SequenceEqual("8BIM"u8))
                throw new InvalidDataException("Invalid precision PSD image-resource signature.");
            ushort kind = BinaryPrimitives.ReadUInt16BigEndian(header[4..6]);
            int nameLength = header[6];
            int skipName = nameLength + ((nameLength + 1) & 1); // name & one-byte length padded to even
            if (skipName > end - input.Position - 4)
                throw new InvalidDataException("Truncated precision PSD image-resource name.");
            input.Position += skipName;
            uint size = ReadPsd16UInt32(input);
            long padded = (long)size + (size & 1);
            if (padded > end - input.Position)
                throw new InvalidDataException("Truncated precision PSD image-resource data.");
            if (kind == 0x040F)
                throw UnsupportedPsd16("embedded ICC profiles");
            if (kind == 0x0411)
            {
                if (size != 1) throw new InvalidDataException("Invalid precision PSD untagged-profile resource.");
                int flag = input.ReadByte();
                if (flag == 1) throw UnsupportedPsd16("the explicitly untagged color-profile flag");
                if (flag != 0) throw new InvalidDataException("Invalid precision PSD untagged-profile flag.");
                input.Position += padded - 1; // only the data padding remains
            }
            else input.Position += padded; // ignore inert metadata without allocating it
        }
    }

    private static uint ReadPsd16UInt32(Stream from)
    {
        Span<byte> data = stackalloc byte[4];
        from.ReadExactly(data);
        return BinaryPrimitives.ReadUInt32BigEndian(data);
    }

    private static NotSupportedException UnsupportedPsd16(string feature) =>
        new($"Precision PSD import does not support {feature}. Keep the original; no layers were silently flattened.");
}
