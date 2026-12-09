// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionBrushStyleTests
{
    [Fact]
    public void Texture_Tiles_Exact_Low_Alpha_Bytes_Without_Losing_Pigment()
    {
        using var file = TextureFixture(new ushort[] { 1, 258, 513, 65535 });
        var texture = HighDepthPng.PaintTexture.ReadPng(file);
        var source = HighDepthPng.Blank(16, 5);
        var pigment = ((ushort)0x1234, (ushort)0x9A15, (ushort)0xFEDC);
        var style = new HighDepthPng.PaintStrokeStyle(65535, texture);
        var stroke = new HighDepthPng.PaintStroke(source, pigment, 65535, 3, erase: false, style: style);
        stroke.DrawSegment(1.5, 2.5, 14.5, 2.5);
        foreach (var (x, alpha) in new[] { (4, (ushort)1), (5, (ushort)258), (6, (ushort)513),
                     (7, (ushort)65535), (8, (ushort)1) })
            Assert.Equal((pigment.Item1, pigment.Item2, pigment.Item3, alpha), stroke.Image.Pixel(x, 2));
        using var saved = new MemoryStream();
        stroke.Image.Write(saved);
        saved.Position = 0;
        var reopened = HighDepthPng.Read(saved);
        Assert.Equal(stroke.Image.Pixel(6, 2), reopened.Pixel(6, 2));
        Assert.Equal((0, 0, 0, 0), ((int)source.Pixel(6, 2).R, (int)source.Pixel(6, 2).G,
            (int)source.Pixel(6, 2).B, (int)source.Pixel(6, 2).A));
    }

    [Fact]
    public void Soft_Brush_Has_Exact_Alpha_On_Blank_And_Exact_Color_On_Opaque_Paint()
    {
        var white = ((ushort)65535, (ushort)65535, (ushort)65535);
        var style = new HighDepthPng.PaintStrokeStyle(0, null);
        var blank = HighDepthPng.Blank(9, 9);
        var stroke = new HighDepthPng.PaintStroke(blank, white, 65535, 8, erase: false, style: style);
        stroke.DrawSegment(4.5, 4.5, 4.5, 4.5);
        Assert.Equal((ushort)65535, stroke.Image.Pixel(4, 4).A);
        var exact = (ushort)Math.Round(65535d * (4.5 - 2) / 4.5);
        Assert.Equal(exact, stroke.Image.Pixel(4, 2).A);
        Assert.NotEqual(0, exact % 257);

        var basePigment = ((ushort)0x0182, (ushort)0x1617, (ushort)0x5601);
        var paint = new HighDepthPng.PaintStroke(blank, basePigment, 65535, 9, erase: false);
        paint.DrawSegment(4.5, 4.5, 4.5, 4.5);
        var tinted = new HighDepthPng.PaintStroke(paint.Image, white, 65535, 8, erase: false, style: style);
        tinted.DrawSegment(4.5, 4.5, 4.5, 4.5);
        Assert.Equal((Expected(basePigment.Item1), Expected(basePigment.Item2), Expected(basePigment.Item3), (ushort)65535),
            tinted.Image.Pixel(4, 2));

        ushort Expected(ushort original) => (ushort)(((long)original * (65535 - exact) + (long)65535 * exact + 32767) / 65535);
    }

    [Fact]
    public void Transparent_Texture_Gray_And_Alpha_Multiply_Without_A_Color_Conversion()
    {
        using var file = TextureFixture(new ushort[] { 60001, 129, 413, 65535, 127, 0 }, grayAlpha: true);
        var texture = HighDepthPng.PaintTexture.ReadPng(file);
        Assert.Equal((ushort)118, texture.Sample(0, 0));
        Assert.Equal((ushort)413, texture.Sample(1, 0));
        Assert.Equal((ushort)0, texture.Sample(2, 0));
    }

    [Fact]
    public void Texture_Coverage_And_Selection_Clip_Compose_At_Sixteen_Bit_Precision()
    {
        using var file = TextureFixture(new ushort[] { 513 });
        var texture = HighDepthPng.PaintTexture.ReadPng(file);
        var style = new HighDepthPng.PaintStrokeStyle(65535, texture);
        var source = HighDepthPng.Blank(12, 5);
        var selection = PrecisionSelection.Rectangle(12, 5, 4, 2, 4.5, 3);
        Assert.Equal((ushort)32768, selection.GetCoverage(4, 2));
        var color = ((ushort)0xA179, (ushort)0x0237, (ushort)0xFED3);
        var stroke = new HighDepthPng.PaintStroke(source, color, 65535, 3,
            erase: false, selection: selection, style: style);
        stroke.DrawSegment(1.5, 2.5, 9.5, 2.5);
        Assert.Equal((color.Item1, color.Item2, color.Item3, (ushort)257), stroke.Image.Pixel(4, 2));
        Assert.Equal((ushort)0, stroke.Image.Pixel(5, 2).A);
    }

    [Fact]
    public void Full_Hardness_Without_Texture_Matches_Unstyled_Stroke_Exactly()
    {
        var source = HighDepthPng.Blank(11, 8);
        var color = ((ushort)612, (ushort)32001, (ushort)55542);
        var before = new HighDepthPng.PaintStroke(source, color, 24753, 4.25, erase: false);
        var after = new HighDepthPng.PaintStroke(source, color, 24753, 4.25, erase: false,
            style: new HighDepthPng.PaintStrokeStyle(65535, null));
        before.DrawSegment(.6, .3, 10.12, 6.8);
        after.DrawSegment(.6, .3, 10.12, 6.8);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 11; x++)
                Assert.Equal(before.Image.Pixel(x, y), after.Image.Pixel(x, y));
    }

    [Fact]
    public void Oversized_Texture_Header_Is_Rejected_Before_Decoding()
    {
        using var file = TextureFixture(new ushort[257]);
        var error = Assert.Throws<InvalidDataException>(() => HighDepthPng.PaintTexture.ReadPng(file));
        Assert.Contains("256 × 256", error.Message);
    }

    private static MemoryStream TextureFixture(ushort[] data, bool grayAlpha = false)
    {
        int channels = grayAlpha ? 2 : 1;
        var bytes = new MemoryStream();
        bytes.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header[..4], data.Length / channels);
        BinaryPrimitives.WriteInt32BigEndian(header[4..8], 1);
        header[8] = 16;
        header[9] = grayAlpha ? (byte)4 : (byte)0;
        Chunk("IHDR"u8, header);
        using var compressed = new MemoryStream();
        using (var stream = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var pixels = new byte[1 + data.Length * 2];
            for (int i = 0; i < data.Length; i++)
                BinaryPrimitives.WriteUInt16BigEndian(pixels.AsSpan(1 + i * 2, 2), data[i]);
            stream.Write(pixels);
        }
        Chunk("IDAT"u8, compressed.ToArray());
        Chunk("IEND"u8, ReadOnlySpan<byte>.Empty);
        bytes.Position = 0;
        return bytes;

        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> content)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, content.Length);
            bytes.Write(number);
            bytes.Write(type);
            bytes.Write(content);
            uint crc = uint.MaxValue;
            Update(type);
            Update(content);
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            bytes.Write(number);

            void Update(ReadOnlySpan<byte> data)
            {
                foreach (byte value in data)
                {
                    crc ^= value;
                    for (int i = 0; i < 8; i++)
                        crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xEDB88320u);
                }
            }
        }
    }
}
