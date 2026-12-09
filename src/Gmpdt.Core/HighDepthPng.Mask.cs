// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal static HighDepthPng FromMaskRaster(PrecisionTileRaster mask)
    {
        if (mask.Channels != 1 || mask.Width > MaxSide || mask.Height > MaxSide ||
            (long)mask.Width * mask.Height > MaxPixels)
            throw new ArgumentException("A precision mask must have one channel and fit the supported canvas bounds.", nameof(mask));
        return new HighDepthPng(mask.Width, mask.Height, 0, 1, mask, new());
    }

    internal static PrecisionTileRaster TransformMaskRaster(PrecisionTileRaster source, Action<HighDepthPng> transform)
    {
        var image = FromMaskRaster(source);
        transform(image);
        return image.samples;
    }

    internal static PrecisionTileRaster ReadMaskRaster(Stream source, int width, int height)
    {
        // Reject mismatched dimensions or pixel format before inflating the mask.
        long origin = source.Position;
        Span<byte> header = stackalloc byte[29];
        if (source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length ||
            !header[..8].SequenceEqual(Signature) || BinaryPrimitives.ReadUInt32BigEndian(header[8..12]) != 13 ||
            !header[12..16].SequenceEqual("IHDR"u8) || BinaryPrimitives.ReadInt32BigEndian(header[16..20]) != width ||
            BinaryPrimitives.ReadInt32BigEndian(header[20..24]) != height || header[24] != 16 || header[25] != 0)
            throw new InvalidDataException("Precision masks must be matching-size 16-bit grayscale PNGs.");
        source.Position = origin;
        var image = Read(source);
        if (image.colorChunks.ContainsKey(0x74524E53))
            throw new InvalidDataException("Precision masks must encode coverage directly, without a PNG transparency key.");
        return image.samples;
    }
}
