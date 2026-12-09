// SPDX-License-Identifier: GPL-3.0-or-later
#if PORTABLE_AVALONIA_CODECS
using System;
using System.Collections.Generic;
using System.IO;
using SkiaSharp;

namespace System.Drawing
{
    /// <summary>Writes one GIF89a frame for the portable release and the animation frame muxer.</summary>
    internal static class PortableGifEncoder
    {
        public static unsafe void Write(Stream output, SKBitmap bitmap)
        {
            if (bitmap.Width is < 1 or > ushort.MaxValue || bitmap.Height is < 1 or > ushort.MaxValue ||
                bitmap.ColorType != SKColorType.Bgra8888)
                throw new ArgumentException("GIF requires a BGRA bitmap with dimensions between 1 and 65535.");

            var pixels = new ReadOnlySpan<byte>((void*)bitmap.GetPixels(), checked(bitmap.Height * bitmap.RowBytes));
            var palette = new byte[256 * 3];
            // Use exact colors while they fit, reserving index 0 for binary transparency.
            var exact = new Dictionary<int, byte>(255);
            bool quantize = false;
            for (int y = 0; y < bitmap.Height && !quantize; y++)
            {
                var row = pixels.Slice(y * bitmap.RowBytes, bitmap.Width * 4);
                for (int x = 0; x < row.Length; x += 4)
                {
                    int rgb = ColorAt(row, x);
                    if (rgb < 0 || exact.ContainsKey(rgb)) continue;
                    if (exact.Count == 255)
                    {
                        quantize = true;
                        break;
                    }
                    byte index = (byte)(exact.Count + 1);
                    exact.Add(rgb, index);
                    SetColor(palette, index, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                }
            }
            if (quantize)
            {
                // Deterministic 6 x 7 x 6 RGB cube, with one distinct transparent index.
                for (int r = 0; r < 6; r++)
                    for (int g = 0; g < 7; g++)
                        for (int b = 0; b < 6; b++)
                            SetColor(palette, 1 + (r * 7 + g) * 6 + b,
                                (byte)((r * 255 + 2) / 5), (byte)((g * 255 + 3) / 6),
                                (byte)((b * 255 + 2) / 5));
            }

            output.Write("GIF89a"u8);
            using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write((ushort)bitmap.Width);
            writer.Write((ushort)bitmap.Height);
            writer.Write(new byte[] { 0xF7, 0, 0 }); // 256-entry global color table.
            writer.Write(palette);
            writer.Write(new byte[] { 0x21, 0xF9, 4, 1, 0, 0, 0, 0 }); // Transparent index 0.
            writer.Write((byte)0x2C);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)bitmap.Width);
            writer.Write((ushort)bitmap.Height);
            writer.Write((byte)0); // Noninterlaced; global table.
            writer.Write((byte)8); // LZW minimum code size.

            var block = new byte[255];
            int blockLength = 0, buffered = 0, literals = 0;
            uint pending = 0;
            void Byte(byte value)
            {
                block[blockLength++] = value;
                if (blockLength != block.Length) return;
                writer.Write((byte)block.Length);
                writer.Write(block);
                blockLength = 0;
            }

            // Literal-only encoding with periodic dictionary resets stays at 9-bit codes.
            // This trades compression for a small, deterministic implementation.
            void Code(int code)
            {
                pending |= (uint)code << buffered;
                buffered += 9;
                while (buffered >= 8)
                {
                    Byte((byte)pending);
                    pending >>= 8;
                    buffered -= 8;
                }
            }

            Code(256);
            for (int y = 0; y < bitmap.Height; y++)
            {
                var row = pixels.Slice(y * bitmap.RowBytes, bitmap.Width * 4);
                for (int x = 0; x < row.Length; x += 4)
                {
                    if (literals == 250)
                    {
                        Code(256);
                        literals = 0;
                    }
                    int rgb = ColorAt(row, x);
                    Code(rgb < 0 ? 0 : quantize ? QuantizedIndex(rgb) : exact[rgb]);
                    literals++;
                }
            }

            Code(257);
            if (buffered != 0) Byte((byte)pending);
            if (blockLength != 0)
            {
                writer.Write((byte)blockLength);
                writer.Write(block, 0, blockLength);
            }
            writer.Write((byte)0);
            writer.Write((byte)0x3B);
        }

        private static int ColorAt(ReadOnlySpan<byte> row, int x) =>
            row[x + 3] < 128 ? -1 : (row[x + 2] << 16) | (row[x + 1] << 8) | row[x];

        private static int QuantizedIndex(int rgb)
        {
            int r = ((rgb >> 16) * 5 + 127) / 255;
            int g = (((rgb >> 8) & 255) * 6 + 127) / 255;
            int b = ((rgb & 255) * 5 + 127) / 255;
            return 1 + (r * 7 + g) * 6 + b;
        }

        private static void SetColor(byte[] palette, int index, byte red, byte green, byte blue)
        {
            int offset = index * 3;
            palette[offset] = red;
            palette[offset + 1] = green;
            palette[offset + 2] = blue;
        }
    }
}
#endif
