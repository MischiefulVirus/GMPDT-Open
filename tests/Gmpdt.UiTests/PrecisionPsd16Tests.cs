// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionPsd16Tests
{
    [Fact]
    public void Raw_Planar_Rgb16_Channels_Keep_Adjacent_One_Code_Values_And_Row_Order()
    {
        byte[] resource = Resource(0x040C, "A?"u8, new byte[] { 7, 3, 8 }); // odd data plus even padding
        using var raw = Fixture(resources: resource);
        Assert.True(HighDepthPng.LooksLikeSixteenBitPsd(raw));
        raw.Position = 0;
        var image = HighDepthPng.ReadFlattenedRgb16Psd(raw);
        Assert.Equal((3, 2), (image.Width, image.Height));
        Assert.Equal("RGB", image.Channels);
        Assert.False(image.HasProfile);
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
                Assert.Equal((Value(0, x, y), Value(1, x, y), Value(2, x, y), (ushort)65535), image.Pixel(x, y));

        using var output = new MemoryStream();
        image.Write(output);
        Assert.Equal(16, output.GetBuffer()[24]);
        Assert.Equal(2, output.GetBuffer()[25]);
        output.Position = 0;
        var reopened = HighDepthPng.Read(output);
        Assert.Equal(image.Pixel(1, 0), reopened.Pixel(1, 0));
        Assert.Equal(image.Pixel(2, 1), reopened.Pixel(2, 1));
    }

    [Theory]
    [InlineData(4, 16, 3, 1)] // alpha or spot channel
    [InlineData(3, 16, 4, 1)] // CMYK
    [InlineData(3, 8, 3, 1)]
    [InlineData(3, 32, 3, 1)]
    [InlineData(3, 16, 3, 2)] // PSB
    public void Reader_Rejects_Unsupported_Document_Profiles(int channels, int depth, int mode, int version)
    {
        using var source = Fixture(channels: channels, depth: depth, mode: mode, version: version);
        Assert.Equal(depth == 16, HighDepthPng.LooksLikeSixteenBitPsd(source));
        source.Position = 0;
        Assert.Throws<NotSupportedException>(() => HighDepthPng.ReadFlattenedRgb16Psd(source));
    }

    [Fact]
    public void Layers_Masks_And_Unsatisfied_Color_Profiles_Are_Never_Silently_Flattened_Or_Stripped()
    {
        var layerHeader = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 }; // nonempty even if nested lengths report zero
        using var layers = Fixture(layers: layerHeader);
        Assert.Contains("layer or mask", Assert.Throws<NotSupportedException>(() => HighDepthPng.ReadFlattenedRgb16Psd(layers)).Message);
        using var icc = Fixture(resources: Resource(0x040F, ReadOnlySpan<byte>.Empty, new byte[132]));
        Assert.Contains("ICC", Assert.Throws<NotSupportedException>(() => HighDepthPng.ReadFlattenedRgb16Psd(icc)).Message);
        using var untagged = Fixture(resources: Resource(0x0411, ReadOnlySpan<byte>.Empty, new byte[] { 1 }));
        Assert.Contains("untagged", Assert.Throws<NotSupportedException>(() => HighDepthPng.ReadFlattenedRgb16Psd(untagged)).Message);
        using var neutralTag = Fixture(resources: Resource(0x0411, ReadOnlySpan<byte>.Empty, new byte[] { 0 }));
        Assert.Equal(Value(0, 0, 0), HighDepthPng.ReadFlattenedRgb16Psd(neutralTag).Pixel(0, 0).R);
    }

    [Fact]
    public void PackBits_Decodes_Bytes_Per_Row_And_Never_Quantizes_Rgb16_Samples()
    {
        using var packed = RleFixture(
            new byte[] { 128, 5, 0x12, 0x34, 0x12, 0x35, 0x12, 0x36, 128 }, // literal, legal no-ops
            new byte[] { 251, 0x55 },                                      // six identical bytes
            new byte[] { 253, 0x2a, 1, 0x2a, 0x2b },                    // four repeated, two literal
            new byte[] { 251, 0x66 },
            new byte[] { 251, 0x33 },
            new byte[] { 251, 0x77 });
        var image = HighDepthPng.ReadFlattenedRgb16Psd(packed);
        Assert.Equal(((ushort)0x1234, (ushort)0x2a2a, (ushort)0x3333, ushort.MaxValue), image.Pixel(0, 0));
        Assert.Equal(((ushort)0x1235, (ushort)0x2a2a, (ushort)0x3333, ushort.MaxValue), image.Pixel(1, 0));
        Assert.Equal(((ushort)0x1236, (ushort)0x2a2b, (ushort)0x3333, ushort.MaxValue), image.Pixel(2, 0));
        Assert.Equal(((ushort)0x5555, (ushort)0x6666, (ushort)0x7777, ushort.MaxValue), image.Pixel(2, 1));
    }

    [Fact]
    public void PackBits_Rejects_Wrong_Table_Length_And_Packets_That_Do_Not_Fill_Exactly_One_Row()
    {
        byte[] good = { 251, 0x33 }; // Each row decodes to six bytes.
        foreach (byte[] bad in new byte[][] { new byte[] { 250, 1 }, new byte[] { 252, 1 },
                     new byte[] { 5, 1 }, new byte[] { 251 }, new byte[] { 128 }, Array.Empty<byte>() })
        {
            using var packet = RleFixture(bad, good, good, good, good, good);
            Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(packet));
        }

        using var ok = RleFixture(good, good, good, good, good, good);
        byte[] bytes = ok.ToArray();
        using var wrongPayload = new MemoryStream(bytes[..^1]);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(wrongPayload));
        using var missingTable = new MemoryStream(bytes[..44]); // Only two of six row lengths.
        Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(missingTable));
    }

    private static MemoryStream RleFixture(params byte[][] rows)
    {
        var output = Fixture(compression: 1, includePlanes: false);
        output.Position = output.Length;
        foreach (var row in rows) Write16(output, checked((ushort)row.Length));
        foreach (var row in rows) output.Write(row);
        output.Position = 0;
        return output;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Compression_Variants_Are_Rejected_Rather_Than_Interpreted_As_Raw(int compression)
    {
        using var source = Fixture(compression: compression);
        Assert.Contains("compression", Assert.Throws<NotSupportedException>(() => HighDepthPng.ReadFlattenedRgb16Psd(source)).Message);
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(30001, 1)]
    [InlineData(4096, 4096)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void Dimension_Limits_Are_Checked_Before_Allocating_Or_Reading_Planes(int width, int height)
    {
        using var source = Fixture(width: width, height: height, includePlanes: false);
        Assert.Contains("limited", Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(source)).Message);
    }

    [Fact]
    public void Truncation_Trailing_Data_And_Resource_Length_Errors_Are_Not_Tolerated()
    {
        using var valid = Fixture();
        byte[] bytes = valid.ToArray();
        using var header = new MemoryStream(bytes[..18]);
        Assert.False(HighDepthPng.LooksLikeSixteenBitPsd(header));
        header.Position = 0;
        Assert.Contains("Truncated", Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(header)).Message);
        using var trunc = new MemoryStream(bytes[..^1]);
        Assert.Contains("planes", Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(trunc)).Message);
        using var excess = new MemoryStream();
        excess.Write(bytes);
        excess.WriteByte(0);
        excess.Position = 0;
        Assert.Contains("after", Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(excess)).Message);

        byte[] resource = Resource(0x040C, "X"u8, new byte[] { 9 });
        BinaryPrimitives.WriteUInt32BigEndian(resource.AsSpan(8, 4), uint.MaxValue);
        using var corrupt = Fixture(resources: resource);
        Assert.Contains("image-resource data", Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(corrupt)).Message);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(30, 4), 8 * 1024 * 1024 + 1);
        using var overBudget = new MemoryStream(bytes);
        Assert.Contains("maximum 8 MiB", Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(overBudget)).Message);
    }

    [Fact]
    public void Readers_Do_Not_Walk_An_Unbounded_Count_Of_Small_Resources()
    {
        using var many = new MemoryStream();
        byte[] resource = Resource(0x040C, ReadOnlySpan<byte>.Empty, Array.Empty<byte>());
        for (int i = 0; i <= 4096; i++) many.Write(resource);
        using var source = Fixture(resources: many.ToArray());
        Assert.Contains("too many", Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadFlattenedRgb16Psd(source)).Message);
    }

    private static ushort Value(int plane, int x, int y) => (ushort)((plane + 1) * 8000 + y * 300 + x + 1);

    private static MemoryStream Fixture(int width = 3, int height = 2, int channels = 3, int depth = 16, int mode = 3,
        int version = 1, byte[]? resources = null, byte[]? layers = null, int compression = 0, bool includePlanes = true)
    {
        var output = new MemoryStream();
        output.Write("8BPS"u8);
        Write16(output, (ushort)version);
        output.Write(new byte[6]);
        Write16(output, (ushort)channels);
        Write32(output, (uint)height);
        Write32(output, (uint)width);
        Write16(output, (ushort)depth);
        Write16(output, (ushort)mode);
        Write32(output, 0); // RGB has no color-mode payload
        Write32(output, (uint)(resources?.Length ?? 0));
        if (resources != null) output.Write(resources);
        Write32(output, (uint)(layers?.Length ?? 0));
        if (layers != null) output.Write(layers);
        Write16(output, (ushort)compression);
        if (includePlanes)
            for (int plane = 0; plane < channels; plane++)
                for (int row = 0; row < height; row++)
                    for (int x = 0; x < width; x++)
                        Write16(output, Value(plane, x, row));
        output.Position = 0;
        return output;
    }

    private static byte[] Resource(ushort type, ReadOnlySpan<byte> name, byte[] data)
    {
        using var output = new MemoryStream();
        output.Write("8BIM"u8);
        Write16(output, type);
        output.WriteByte((byte)name.Length);
        output.Write(name);
        if ((name.Length & 1) == 0) output.WriteByte(0);
        Write32(output, (uint)data.Length);
        output.Write(data);
        if ((data.Length & 1) == 1) output.WriteByte(0);
        return output.ToArray();
    }

    private static void Write16(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void Write32(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
