// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    private const uint EmbeddedIcc = 0x69434350;
    private const uint SrgbTag = 0x73524742;
    private const uint GammaTag = 0x67414D41;
    private const uint ChromaticitiesTag = 0x6348524D;
    private const uint SignificantBits = 0x73424954;
    private const uint TransparencyTag = 0x74524E53;
    private const uint BackgroundTag = 0x624B4744;

    /// <summary>Explicitly convert straight RGB (including hidden RGB) from the embedded
    /// SDR matrix/shaper source to sRGB. Do not assign an assumed profile or tone-map HDR.</summary>
    internal HighDepthPng ConvertEmbeddedRgbIccToSrgb(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Rgb16Icc.WithSrgbTransform(ReadEmbeddedRgbIcc(cancellationToken), cancellationToken,
            row => ConvertRgb16RowsToSrgb(row, cancellationToken));
    }

    internal byte[] ReadEmbeddedRgbIcc(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (colorType is not (2 or 6))
            throw new InvalidOperationException("ICC conversion currently requires a 16-bit RGB or RGBA image.");
        if (colorChunks.ContainsKey(0x63494350) || colorChunks.ContainsKey(0x6D444356) ||
            colorChunks.ContainsKey(0x634C4C49))
            throw new InvalidOperationException("ICC conversion does not override cICP or HDR metadata.");
        if (!colorChunks.TryGetValue(EmbeddedIcc, out var packed))
            throw new InvalidOperationException("The image has no embedded RGB ICC profile to convert from.");
        if (colorChunks.ContainsKey(SrgbTag))
            throw new InvalidDataException("The image declares both an ICC profile and sRGB.");

        int separator = Array.IndexOf(packed, (byte)0, 0, Math.Min(80, packed.Length));
        if (separator is < 1 or > 79 || separator + 2 >= packed.Length || packed[separator + 1] != 0)
            throw new InvalidDataException("Invalid embedded PNG ICC profile header.");
        for (int i = 0; i < separator; i++)
            if (packed[i] is < 32 or (> 126 and < 161) ||
                (packed[i] == 32 && (i == 0 || i == separator - 1 || packed[i - 1] == 32)))
                throw new InvalidDataException("Invalid embedded PNG ICC profile name.");

        int start = separator + 2;
        using var compressed = new MemoryStream(packed, start, packed.Length - start, writable: false);
        using var inflate = new ZLibStream(compressed, CompressionMode.Decompress);
        Span<byte> header = stackalloc byte[132];
        try
        {
            inflate.ReadExactly(header);
            uint declared = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (declared < header.Length || declared > MaxColorProfileBytes)
                throw new InvalidDataException("The embedded ICC profile must be at most 4 MiB.");
            var profile = new byte[declared];
            header.CopyTo(profile);
            for (int offset = header.Length; offset < profile.Length;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(profile.Length - offset, 64 * 1024);
                inflate.ReadExactly(profile.AsSpan(offset, count));
                offset += count;
            }
            if (inflate.ReadByte() != -1)
                throw new InvalidDataException("The embedded ICC profile exceeds its declared size.");
            // Some zlib streams may return exact payload bytes despite a missing trailer.
            // PNG iCCP must end with the RFC 1950 Adler-32 over the decompressed ICC payload.
            if (packed.Length - start < 6 ||
                BinaryPrimitives.ReadUInt32BigEndian(packed.AsSpan(packed.Length - 4)) !=
                IccAdler32(profile, cancellationToken))
                throw new InvalidDataException("The embedded ICC profile has a damaged zlib trailer.");
            cancellationToken.ThrowIfCancellationRequested();
            return profile;
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("The embedded ICC profile is truncated.", ex);
        }
    }

    private static uint IccAdler32(ReadOnlySpan<byte> input, CancellationToken cancellationToken)
    {
        const uint modulus = 65_521;
        uint a = 1, b = 0;
        while (!input.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int length = Math.Min(input.Length, 5_552);
            foreach (byte value in input[..length])
            {
                a += value;
                b += a;
            }
            a %= modulus;
            b %= modulus;
            input = input[length..];
        }
        return (b << 16) | a;
    }

    internal HighDepthPng ConvertRgb16RowsToSrgb(Rgb16Icc.TransformRow transform,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool expandTransparency = colorType == 2 && colorChunks.TryGetValue(TransparencyTag, out _);
        int outChannels = expandTransparency ? 4 : channels;
        var edits = (expandTransparency ? PrecisionTileRaster.Blank(Width, Height, outChannels) : samples).Edit();
        var rgb = new ushort[checked(Width * 3)];
        var converted = new ushort[rgb.Length];
        var alpha = expandTransparency ? new ushort[Width] : Array.Empty<ushort>();
        Span<ushort> raw = stackalloc ushort[4];
        ushort transparentR = 0, transparentG = 0, transparentB = 0;
        if (expandTransparency)
        {
            var t = colorChunks[TransparencyTag].AsSpan();
            transparentR = BinaryPrimitives.ReadUInt16BigEndian(t);
            transparentG = BinaryPrimitives.ReadUInt16BigEndian(t[2..]);
            transparentB = BinaryPrimitives.ReadUInt16BigEndian(t[4..]);
        }

        for (int y = 0; y < Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0, p = 0; x < Width; x++, p += 3)
            {
                samples.CopyPixelTo(x, y, raw);
                rgb[p] = raw[0]; rgb[p + 1] = raw[1]; rgb[p + 2] = raw[2];
                if (expandTransparency)
                    alpha[x] = raw[0] == transparentR && raw[1] == transparentG && raw[2] == transparentB
                        ? (ushort)0 : ushort.MaxValue;
            }

            // Alpha stays in the sparse editor basis, or is expanded from the ORIGINAL
            // color key before conversion to avoid color collisions changing opacity.
            transform(rgb, converted);
            for (int x = 0, p = 0; x < Width; x++, p += 3)
            {
                edits.Set(x, y, 0, converted[p]);
                edits.Set(x, y, 1, converted[p + 1]);
                edits.Set(x, y, 2, converted[p + 2]);
                if (expandTransparency) edits.Set(x, y, 3, alpha[x]);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var metadata = CloneMetadata();
        metadata.Remove(EmbeddedIcc);
        metadata.Remove(GammaTag);
        metadata.Remove(ChromaticitiesTag);
        metadata.Remove(SignificantBits);
        metadata.Remove(TransparencyTag);
        metadata[SrgbTag] = new byte[] { 1 }; // relative colorimetric
        if (metadata.TryGetValue(BackgroundTag, out var background))
        {
            Span<ushort> input = stackalloc ushort[3], output = stackalloc ushort[3];
            for (int i = 0; i < 3; i++) input[i] = BinaryPrimitives.ReadUInt16BigEndian(background.AsSpan(i * 2));
            transform(input, output);
            for (int i = 0; i < 3; i++) BinaryPrimitives.WriteUInt16BigEndian(background.AsSpan(i * 2), output[i]);
        }

        var result = new HighDepthPng(Width, Height, outChannels == 4 ? (byte)6 : (byte)2, outChannels,
            edits.Freeze(), metadata);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}

internal sealed partial class HighDepthProject
{
    /// <summary>Convert all layers, including invisible/clipped ones, in a single
    /// atomic result. The caller may store the existing project as one undo snapshot.</summary>
    internal HighDepthProject ConvertEmbeddedRgbIccToSrgb(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Projects enforce one matched RGB-family encoding for every layer. Import validates
        // the same invariant. One transform therefore serves all layers including hidden ones.
        return Rgb16Icc.WithSrgbTransform(layers[0].Image.ReadEmbeddedRgbIcc(cancellationToken),
            cancellationToken, transform =>
            {
                var converted = new Layer[layers.Length];
                for (int i = 0; i < layers.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var layer = layers[i];
                    if (!layers[0].Image.SameColorEncoding(layer.Image))
                        throw new InvalidOperationException("Precision layers do not have a shared ICC color encoding.");
                    converted[i] = layer with { Image = layer.Image.ConvertRgb16RowsToSrgb(transform, cancellationToken) };
                }
                return new HighDepthProject(converted, LinearLight);
            });
    }
}
