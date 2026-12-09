// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using PaintClone;
using Xunit;
using Stop = PaintClone.HighDepthPng.GradientStop;

namespace Gmpdt.UiTests;

public sealed class PrecisionGradientTests
{
    [Fact]
    public void Linear_Geometry_Preserves_Adjacent_Low_Codes_And_Clamps_Endpoints()
    {
        var source = HighDepthPng.Blank(7, 2);
        var image = source.WithLinearGradient(new Stop(10001, 20009, 33341), new Stop(10005, 20017, 33345), 1.5, .5, 5.5, .5);
        ushort[] red = { 10001, 10001, 10002, 10003, 10004, 10005, 10005 };
        for (int x = 0; x < red.Length; x++) Assert.Equal(red[x], image.Pixel(x, 1).R);
        Assert.Equal(((ushort)10003, (ushort)20013, (ushort)33343, (ushort)65535), image.Pixel(3, 0));
        Assert.Equal(((ushort)0, (ushort)0, (ushort)0, (ushort)0), source.Pixel(3, 0));

        using var output = new MemoryStream();
        image.Write(output);
        Assert.Equal(16, output.GetBuffer()[24]);
        output.Position = 0;
        var decoded = HighDepthPng.Read(output);
        for (int x = 0; x < red.Length; x++) Assert.Equal(image.Pixel(x, 0), decoded.Pixel(x, 0));
    }

    [Fact]
    public void Transparent_Stop_Cannot_Bleed_And_Compositing_Uses_Premultiplied_Alpha()
    {
        ushort[] data =
        {
            45001, 50005, 60133, 0,
            32017, 1057, 8775, 20001,
            13, 4107, 15, 0,
        };
        using var file = Fixture(3, 1, 6, data);
        var source = HighDepthPng.Read(file);
        var image = source.WithLinearGradient(new Stop(65000, 1200, 31700, 0), new Stop(0, 0, 53001), .5, .5, 2.5, .5);
        Assert.Equal(source.Pixel(0, 0), image.Pixel(0, 0)); // preserve hidden RGB without drawing
        long priorWeight = 20001L * (65535 - 32768), paintWeight = 32768L * 65535;
        long total = priorWeight + paintWeight;
        Assert.Equal((Channel(32017, 0), Channel(1057, 0), Channel(8775, 53001),
            (ushort)((total + 32767) / 65535)), image.Pixel(1, 0));
        Assert.Equal(((ushort)0, (ushort)0, (ushort)53001, (ushort)65535), image.Pixel(2, 0));

        ushort Channel(ushort old, ushort color) => (ushort)((old * priorWeight + color * paintWeight + total / 2) / total);
    }

    [Fact]
    public void Partial_Selection_Uses_Exact_Coverage_And_Leaves_Mask_And_Unedited_Tiles_Shared()
    {
        var blank = HighDepthPng.Blank(130, 2);
        var original = new Stop(137, 30066, 47001);
        var source = blank.WithLinearGradient(original, original, .5, .5, 1.5, .5);
        var masks = PrecisionTileRaster.Blank(130, 2, 1).Edit();
        masks.Set(3, 0, 0, ushort.MaxValue); // inverted, fully concealed
        var mask = masks.Freeze();
        var project = new HighDepthProject(source, "Gradient target").UpdateMask(0, mask);
        var selection = PrecisionSelection.Rectangle(130, 2, 2, 0, 3.5, 1);
        var replacement = new Stop(617, 30070, 47005);
        var painted = source.WithLinearGradient(replacement, replacement, .5, .5, 1.5, .5, selection);
        Assert.Equal((ushort)32768, selection.GetCoverage(3, 0));
        Assert.Equal((ushort)617, painted.Pixel(2, 0).R);
        Assert.Equal((ushort)377, painted.Pixel(3, 0).R);
        Assert.Equal(source.Pixel(4, 0), painted.Pixel(4, 0));
        Assert.Equal(source.Pixel(3, 1), painted.Pixel(3, 1));
        Assert.Equal(2, source.SharedTileCount(painted));

        var updated = project.ReplaceImage(0, painted);
        Assert.Same(mask, updated[0].Mask);
        Assert.True(updated[0].MaskEnabled);
        Assert.Equal((ushort)0, HighDepthPng.CompositeAt(new[] { updated[0] }, 3, 0).A);
        Assert.Equal((ushort)377, updated[0].Image.Pixel(3, 0).R);
    }

    [Fact]
    public void Linear_Srgb_Uses_The_Transfer_Function_Without_Changing_Alpha_Or_Assuming_Other_Profiles()
    {
        var canvas = HighDepthPng.Blank(3, 1);
        var first = new Stop(0, 0, 0);
        var last = new Stop(65535, 65535, 65535);
        var encoded = canvas.WithLinearGradient(first, last, .5, .5, 2.5, .5);
        var linear = canvas.WithLinearGradient(first, last, .5, .5, 2.5, .5, linearSrgb: true);
        Assert.Equal(((ushort)32768, (ushort)32768, (ushort)32768, (ushort)65535), encoded.Pixel(1, 0));
        Assert.Equal(((ushort)48192, (ushort)48192, (ushort)48192, (ushort)65535), linear.Pixel(1, 0));

        using var other = Fixture(1, 1, 0, new ushort[] { 40001 }, gamma: 100000);
        var profile = HighDepthPng.Read(other);
        Assert.Throws<ArgumentException>(() => profile.WithLinearGradient(first, last, .5, .5, 2.5, .5, linearSrgb: true));
        Assert.Equal((ushort)0, profile.WithLinearGradient(first, last, .5, .5, 2.5, .5).Pixel(0, 0).R);
    }

    [Fact]
    public void Keyed_Grayscale_Is_Resolved_Before_A_Gradient_Paints_The_Old_Key_Color()
    {
        const ushort key = 4660;
        using var file = Fixture(3, 1, 0, new ushort[] { key, 9001, 45601 }, key);
        var source = HighDepthPng.Read(file);
        var gradient = new Stop(key, key, key);
        var selected = PrecisionSelection.Rectangle(3, 1, 1, 0, 2, 1);
        var painted = source.WithLinearGradient(gradient, gradient, .5, .5, 2.5, .5, selected);
        Assert.Equal("Grayscale + alpha", painted.Channels);
        Assert.Equal(source.Pixel(0, 0), painted.Pixel(0, 0));
        Assert.Equal((key, key, key, (ushort)65535), painted.Pixel(1, 0));
        Assert.Equal(source.Pixel(2, 0), painted.Pixel(2, 0));
        Assert.Throws<ArgumentException>(() => source.WithLinearGradient(new Stop(1, 2, 3), gradient, .5, .5, 2.5, .5));
    }

    [Fact]
    public void Invalid_Inputs_Reject_And_No_Op_Does_Not_Create_New_Image()
    {
        var source = HighDepthPng.Blank(12, 12);
        var opaque = new Stop(555, 20001, 60000);
        var clear = new Stop(1, 2, 3, 0);
        Assert.Same(source, source.WithLinearGradient(opaque, opaque, .5, .5, .5, .5));
        Assert.Same(source, source.WithLinearGradient(clear, clear, .5, .5, 10.5, .5));
        Assert.Same(source, source.WithLinearGradient(opaque, opaque, .5, .5, 10.5, .5, PrecisionSelection.Empty(12, 12)));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.WithLinearGradient(opaque, opaque, double.NaN, 0, 10.5, .5));
        Assert.Throws<ArgumentException>(() => source.WithLinearGradient(opaque, opaque, .5, .5, 10.5, .5, PrecisionSelection.Empty(12, 11)));
    }

    private static MemoryStream Fixture(int width, int height, byte kind, ushort[] data, ushort? key = null, int? gamma = null)
    {
        int channels = kind == 0 ? 1 : 4;
        using var compressed = new MemoryStream();
        using (var stream = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] row = new byte[1 + width * channels * 2];
            for (int y = 0; y < height; y++)
            {
                for (int i = 0; i < width * channels; i++)
                    BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(1 + i * 2, 2), data[y * width * channels + i]);
                stream.Write(row);
            }
        }
        var bytes = new MemoryStream();
        bytes.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..8], height);
        header[8] = 16;
        header[9] = kind;
        Chunk("IHDR"u8, header);
        if (gamma.HasValue)
        {
            BinaryPrimitives.WriteInt32BigEndian(header[..4], gamma.Value);
            Chunk("gAMA"u8, header[..4]);
        }
        if (key.HasValue)
        {
            BinaryPrimitives.WriteUInt16BigEndian(header[..2], key.Value);
            Chunk("tRNS"u8, header[..2]);
        }
        Chunk("IDAT"u8, compressed.ToArray());
        Chunk("IEND"u8, ReadOnlySpan<byte>.Empty);
        bytes.Position = 0;
        return bytes;

        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, payload.Length);
            bytes.Write(number);
            bytes.Write(type);
            bytes.Write(payload);
            uint crc = uint.MaxValue;
            Accumulate(type);
            Accumulate(payload);
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            bytes.Write(number);

            void Accumulate(ReadOnlySpan<byte> input)
            {
                foreach (byte value in input)
                {
                    crc ^= value;
                    for (int i = 0; i < 8; i++)
                        crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xEDB88320u);
                }
            }
        }
    }
}
