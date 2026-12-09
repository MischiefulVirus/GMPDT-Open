// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace PaintClone
{
    /// <summary>Immutable authoritative coverage for one monochrome ink layer.</summary>
    internal sealed class CompactInkRaster
    {
        private const int HeaderSize = 20;
        private readonly byte[] coverage;
        internal int Width { get; }
        internal int Height { get; }
        internal int Depth { get; }
        internal int InkRgb { get; }
        internal object StorageIdentity => coverage; // reference identity only, used for history memory accounting
        internal int ByteCount => coverage.Length;

        private CompactInkRaster(int width, int height, int depth, int inkRgb, byte[] coverage)
        {
            Width = width; Height = height; Depth = depth; InkRgb = inkRgb & 0xFFFFFF;
            this.coverage = coverage;
        }

        internal CompactInkRaster Recolor(int rgb) =>
            (rgb & 0xFFFFFF) == InkRgb ? this : new CompactInkRaster(Width, Height, Depth, rgb, coverage);

        internal static CompactInkRaster FromProjection(Bitmap pixels, int depth, int inkRgb,
            bool darkness = false, CompactInkRaster reuse = null, bool lightness = false)
        {
            int w = pixels.Width, h = pixels.Height;
            int length = ComputeLength(w, h, depth);
            var packed = new byte[length];
            ReadCoverage(pixels, depth, packed, darkness, lightness);
            if (reuse != null && w == reuse.Width && h == reuse.Height && depth == reuse.Depth &&
                packed.AsSpan().SequenceEqual(reuse.coverage))
                return reuse.Recolor(inkRgb);
            return new CompactInkRaster(w, h, depth, inkRgb, packed);
        }

        internal bool Fits(Bitmap bmp) => bmp.Width == Width && bmp.Height == Height;

        internal int CoverageAt(int index) => Depth == 8 ? coverage[index] :
            (coverage[index >> 3] & (0x80 >> (index & 7))) != 0 ? 255 : 0;

        internal int PixelAt(int index)
        {
            int alpha = CoverageAt(index);
            return alpha == 0 ? 0 : (alpha << 24) | InkRgb;
        }

        internal Bitmap Project()
        {
            var bitmap = Px.Make(Width, Height);
            try { ProjectOnto(bitmap); return bitmap; }
            catch { bitmap.Dispose(); throw; }
        }

        internal unsafe bool ProjectOnto(Bitmap bitmap)
        {
            if (!Fits(bitmap)) throw new ArgumentException("Ink and canvas sizes do not match.");
            var rectangle = new Rectangle(0, 0, Width, Height);
            var bits = bitmap.LockBits(rectangle, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            bool changed = false;
            try
            {
                for (int y = 0, i = 0; y < Height; y++)
                {
                    var row = (int*)((byte*)bits.Scan0 + y * (long)bits.Stride);
                    for (int x = 0; x < Width; x++, i++)
                    {
                        int pixel = PixelAt(i);
                        if (row[x] == pixel) continue;
                        row[x] = pixel;
                        changed = true;
                    }
                }
            }
            finally { bitmap.UnlockBits(bits); }
            return changed;
        }

        // White edit projections round-trip exact alpha; black has no control coverage.
        internal static int LightCoverage(int pixel) =>
            ((pixel >>> 24) * Luma(pixel) + 127) / 255;

        private static int Luma(int pixel) => (((pixel >> 16) & 255) * 299 + ((pixel >> 8) & 255) * 587
            + (pixel & 255) * 114 + 500) / 1000;

        private static unsafe void ReadCoverage(Bitmap bitmap, int depth, byte[] target, bool darkness, bool lightness)
        {
            var rectangle = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var bits = bitmap.LockBits(rectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0, i = 0; y < bits.Height; y++)
                {
                    var row = (int*)((byte*)bits.Scan0 + y * (long)bits.Stride);
                    for (int x = 0; x < bits.Width; x++, i++)
                    {
                        int pixel = row[x], value = pixel >>> 24;
                        if (darkness && value > 0)
                        {
                            value = (value * (255 - Luma(pixel)) + 127) / 255;
                        }
                        else if (lightness && value > 0) value = LightCoverage(pixel);
                        if (depth == 8) target[i] = (byte)value;
                        else if (value >= 128) target[i >> 3] |= (byte)(0x80 >> (i & 7));
                    }
                }
            }
            finally { bitmap.UnlockBits(bits); }
        }

        private static int ComputeLength(int w, int h, int depth)
        {
            long pixels = (long)w * h;
            if (w < 1 || h < 1 || pixels > int.MaxValue || (depth != 1 && depth != 8))
                throw new InvalidDataException("Invalid compact ink dimensions or depth.");
            int bytes = checked((int)(depth == 8 ? pixels : (pixels + 7) / 8));
            if (bytes > Array.MaxLength) throw new InvalidDataException("The compact ink layer is too large.");
            return bytes;
        }

        internal void Write(Stream output)
        {
            Span<byte> head = stackalloc byte[HeaderSize];
            head.Clear();
            "INK1"u8.CopyTo(head);
            BinaryPrimitives.WriteInt32LittleEndian(head[4..], Width);
            BinaryPrimitives.WriteInt32LittleEndian(head[8..], Height);
            BinaryPrimitives.WriteInt32LittleEndian(head[12..], InkRgb);
            head[16] = (byte)Depth;
            output.Write(head);
            output.Write(coverage);
        }

        internal static CompactInkRaster Read(Stream input, long size, int expectedWidth, int expectedHeight)
        {
            Span<byte> head = stackalloc byte[HeaderSize];
            input.ReadExactly(head);
            int w = BinaryPrimitives.ReadInt32LittleEndian(head[4..]);
            int h = BinaryPrimitives.ReadInt32LittleEndian(head[8..]);
            int ink = BinaryPrimitives.ReadInt32LittleEndian(head[12..]);
            int depth = head[16];
            if (!head[..4].SequenceEqual("INK1"u8) || w != expectedWidth || h != expectedHeight ||
                (ink >>> 24) != 0 || head[17] != 0 || head[18] != 0 || head[19] != 0)
                throw new InvalidDataException("Invalid compact ink header.");
            int bytes = ComputeLength(w, h, depth);
            if (size != HeaderSize + (long)bytes)
                throw new InvalidDataException("The compact ink payload has an invalid length.");
            var packed = new byte[bytes];
            input.ReadExactly(packed);
            if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected bytes after compact ink.");
            int used = (int)(((long)w * h) & 7);
            if (depth == 1 && used > 0 && (packed[^1] & (0xFF >> used)) != 0)
                throw new InvalidDataException("Unused compact ink bits must be zero.");
            return new CompactInkRaster(w, h, depth, ink, packed);
        }
    }
}
