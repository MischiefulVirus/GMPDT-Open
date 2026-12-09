// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    /// <summary>Original 16-bit opacity texture samples, tiled in document coordinates.</summary>
    internal sealed class PaintTexture
    {
        private const int MaxTextureBytes = 2 * 1024 * 1024;
        internal const int MaxTextureSide = 256;
        private readonly ushort[] values;

        internal int Width { get; }
        internal int Height { get; }

        private PaintTexture(int width, int height, ushort[] values) =>
            (Width, Height, this.values) = (width, height, values);

        internal ushort Sample(int x, int y) => values[(y % Height) * Width + x % Width];

        // The portable preset stores the exact coverage already decoded from
        // its original grayscale texture. Never convert through RGBA display pixels.
        internal static PaintTexture FromExactCoverage(int width, int height, ReadOnlySpan<ushort> coverage)
        {
            if (width is < 1 or > MaxTextureSide || height is < 1 or > MaxTextureSide ||
                coverage.Length != width * height)
                throw new ArgumentException("Invalid exact brush texture coverage.", nameof(coverage));
            return new PaintTexture(width, height, coverage.ToArray());
        }

        internal static PaintTexture ReadPng(Stream input)
        {
            ArgumentNullException.ThrowIfNull(input);
            if (!input.CanRead) throw new ArgumentException("The brush texture must be readable.", nameof(input));

            // Check format and dimensions before invoking the decoder, even for
            // non-seekable sandboxed file-picker streams.
            Span<byte> header = stackalloc byte[29];
            if (input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length ||
                !header[..8].SequenceEqual(Signature) || BinaryPrimitives.ReadUInt32BigEndian(header[8..12]) != 13 ||
                !header[12..16].SequenceEqual("IHDR"u8) || header[24] != 16 || header[25] is not (0 or 4))
                throw new InvalidDataException("Choose a 16-bit grayscale PNG, with or without alpha.");
            int width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
            int height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
            if (width is < 1 or > MaxTextureSide || height is < 1 or > MaxTextureSide)
                throw new InvalidDataException($"Brush textures must fit within {MaxTextureSide} × {MaxTextureSide} pixels.");

            using var bounded = new MemoryStream();
            bounded.Write(header);
            Span<byte> buffer = stackalloc byte[4096];
            while (true)
            {
                int read = input.Read(buffer);
                if (read == 0) break;
                if (bounded.Length + read > MaxTextureBytes)
                    throw new InvalidDataException("Brush texture PNGs must fit within 2 MiB.");
                bounded.Write(buffer[..read]);
            }
            bounded.Position = 0;
            var decoded = Read(bounded);
            var coverage = new ushort[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var sample = decoded.Pixel(x, y);
                    coverage[y * width + x] = (ushort)(((long)sample.R * sample.A + ushort.MaxValue / 2) / ushort.MaxValue);
                }
            return new PaintTexture(width, height, coverage);
        }
    }

    /// <summary>Per-stroke hardness and optional high-precision paper stencil.</summary>
    internal sealed class PaintStrokeStyle(ushort hardness, PaintTexture? texture)
    {
        private const int Full = ushort.MaxValue;

        internal double CoverageFactor(int x, int y, double radius, double distance)
        {
            double edge = radius + .5;
            // Full hardness keeps the original 1 px antialias falloff exactly.
            // At zero hardness, the center is still opaque at every valid radius.
            double fade = 1 + Math.Max(0, edge - 1) * (Full - hardness) / Full;
            double shape = Math.Clamp((edge - distance) / fade, 0, 1);
            if (texture == null || shape == 0) return shape;
            return shape * texture.Sample(x, y) / Full;
        }
    }
}
