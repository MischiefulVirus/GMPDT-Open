// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionEffectSelectionTests
{
    [Fact]
    public void RegionalLevelsAtZeroOneHalfAndFullCoveragePreservesExactAlphaAndGlobalBackground()
    {
        ushort[] pixel = [0xF001, 16383, 4567, 32769];
        ushort[] hidden = [4567, 8901, 43210, 0];
        byte[] background = Words(45000, 11000, 60001);
        var source = Fixture(5, 1, 6, [pixel, pixel, pixel, pixel, hidden],
            new() { ["bKGD"] = background, ["sBIT"] = [16, 16, 16, 16] });
        var whole = source.WithLevels(64000, 65000, 1);
        var selected = source.WithLevels(64000, 65000, 1, (x, _) => x switch
        {
            1 => 1, 2 => 32768, 3 => 65535, _ => 0,
        });
        Assert.Same(source, source.WithLevels(64000, 65000, 1, (_, _) => 0));
        Assert.Equal(source.Pixel(0, 0), selected.Pixel(0, 0));
        Assert.Equal(((ushort)61440, (ushort)16383, (ushort)4567, (ushort)32769), selected.Pixel(1, 0));
        Assert.Equal(((ushort)30720, (ushort)8191, (ushort)2283, (ushort)32769), selected.Pixel(2, 0));
        Assert.Equal(whole.Pixel(3, 0), selected.Pixel(3, 0));
        Assert.Equal(source.Pixel(4, 0), selected.Pixel(4, 0));
        Assert.Equal(((ushort)0, (ushort)0, (ushort)0, (ushort)0), whole.Pixel(4, 0));
        Assert.Equal(background, Chunks(Encode(selected))["bKGD"]);
        Assert.Equal(Words(0, 0, 0), Chunks(Encode(whole))["bKGD"]);
        Assert.DoesNotContain("sBIT", Chunks(Encode(selected)).Keys);
        Assert.Contains("sBIT", Chunks(Encode(source)).Keys);
    }

    [Theory]
    [InlineData(false, 7499, 2255, 44011, 43500, 10201, 5404)]
    [InlineData(true, 20096, 2285, 47061, 47827, 21206, 12130)]
    public void FeatheredBlurUsesPremultipliedEndpointsAndOrdinaryKernelReferences(bool linear,
        int halfR, int halfG, int halfB, int fullR, int fullG, int fullB)
    {
        // Width-four row, Gaussian radius one (tap weights e^-2, 1, e^-2).
        // x0 is hidden colored source, x3 is an opaque-ish unselected green neighbor.
        var source = Fixture(4, 1, 6,
            [[61234, 54213, 5443, 0], [1000, 2000, 50000, 20000], [52000, 4000, 3000, 49001], [3000, 54003, 5014, 55001]]);
        var whole = source.WithGaussianBlur(1, linear);
        int calls = 0;
        var bounded = source.WithGaussianBlur(1, linear, (x, _) =>
        {
            calls++;
            return x switch { 1 => 32768, 2 => 65535, _ => 0 };
        });
        // Values independently computed from the specified kernel, endpoint premultiplication,
        // the sRGB transfer curve when enabled, and 16-bit round-to-nearest quantization.
        Assert.Equal(((ushort)halfR, (ushort)halfG, (ushort)halfB, (ushort)20480), bounded.Pixel(1, 0));
        Assert.Equal(((ushort)fullR, (ushort)fullG, (ushort)fullB, (ushort)46551), bounded.Pixel(2, 0));
        Assert.Equal(whole.Pixel(2, 0), bounded.Pixel(2, 0));
        Assert.Equal(4, calls);
        Assert.Equal(source.Pixel(0, 0), bounded.Pixel(0, 0)); // Including original hidden RGB.
        Assert.Equal(source.Pixel(3, 0), bounded.Pixel(3, 0));
        Assert.NotEqual(source.Pixel(3, 0), whole.Pixel(3, 0));
    }

    [Fact]
    public void SparseClippedBlurMatchesUnrestrictedKernelAtInteriorAndCanvasEdges()
    {
        const int width = 71, height = 69;
        var input = Enumerable.Range(0, width * height).Select(i => new ushort[]
        {
            (ushort)(i * 29), (ushort)(i * 41 + 1), (ushort)(i * 53 + 2), (ushort)(1000 + i * 27),
        }).ToArray();
        var original = Fixture(width, height, 6, input);
        var whole = original.WithGaussianBlur(3, false);

        // Isolate each patch to also verify scratch offsets and vertical halo bounds.
        foreach (var region in new[] { (X: 0, Y: 0), (X: 35, Y: 31), (X: width - 2, Y: height - 2) })
        {
            bool Inside(int x, int y) => x >= region.X && x < region.X + 2 && y >= region.Y && y < region.Y + 2;
            var selected = original.WithGaussianBlur(3, false, (x, y) => Inside(x, y) ? ushort.MaxValue : (ushort)0);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    Assert.Equal(Inside(x, y) ? whole.Pixel(x, y) : original.Pixel(x, y), selected.Pixel(x, y));
            Assert.True(original.SharedTileCount(selected) >= 3);
        }
    }

    [Fact]
    public void SelectionNoOpReturnsOriginalAndFullSelectionMatchesOrdinaryBlur()
    {
        var source = Fixture(3, 2, 6,
            [[4551, 4552, 4553, 65535], [139, 30001, 61623, 12345], [60001, 700, 800, 0],
             [10001, 20001, 40001, 65535], [4551, 4567, 8911, 3234], [5555, 3333, 999, 0]]);
        Assert.Same(source, source.WithGaussianBlur(3, true, (_, _) => 0));
        Assert.Same(source, source.WithLevels(0, 65535, 1, (_, _) => 65535));
        var ordinary = source.WithGaussianBlur(2, true);
        var explicitFullCoverage = source.WithGaussianBlur(2, true, (_, _) => 65535);
        Assert.Equal(Encode(ordinary), Encode(explicitFullCoverage));
    }

    [Fact]
    public void PerPixelAlphaExpandsFromOriginalTransparencyKeyAndPreservesOtherChunks()
    {
        byte[] gamma = [0, 0, 177, 143];
        byte[] physics = [0, 0, 46, 35, 0, 0, 46, 35, 1];
        var source = Fixture(3, 1, 2, [[0, 0, 0], [1101, 2001, 3001], [39001, 21012, 19013]], new()
        {
            ["tRNS"] = Words(0, 0, 0), ["gAMA"] = gamma, ["pHYs"] = physics, ["sBIT"] = [16, 16, 16],
        });
        var levels = source.WithLevels(4000, 65535, 1, (x, _) => x == 1 ? ushort.MaxValue : (ushort)0);
        Assert.Equal(((ushort)0, (ushort)0, (ushort)0, ushort.MaxValue), levels.Pixel(1, 0));
        var blur = source.WithGaussianBlur(1, false, (x, _) => x == 1 ? ushort.MaxValue : (ushort)0);
        Assert.InRange(blur.Pixel(1, 0).A, 1, 65534);

        foreach (var adjusted in new[] { levels, blur })
        {
            Assert.Equal(source.Pixel(0, 0), adjusted.Pixel(0, 0));
            Assert.Equal(source.Pixel(2, 0), adjusted.Pixel(2, 0));
            var bytes = Encode(adjusted);
            Assert.Equal(16, bytes[24]);
            Assert.Equal(6, bytes[25]);
            var chunks = Chunks(bytes);
            Assert.DoesNotContain("tRNS", chunks.Keys);
            Assert.DoesNotContain("sBIT", chunks.Keys);
            Assert.Equal(gamma, chunks["gAMA"]);
            Assert.Equal(physics, chunks["pHYs"]);
            using var reopen = new MemoryStream(bytes);
            Assert.Equal(adjusted.Pixel(1, 0), HighDepthPng.Read(reopen).Pixel(1, 0));
        }
    }

    private static byte[] Encode(HighDepthPng image)
    {
        using var stream = new MemoryStream();
        image.Write(stream);
        return stream.ToArray();
    }

    private static Dictionary<string, byte[]> Chunks(byte[] bytes)
    {
        var values = new Dictionary<string, byte[]>();
        for (int offset = 8; offset < bytes.Length;)
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset));
            values[Encoding.ASCII.GetString(bytes, offset + 4, 4)] = bytes.AsSpan(offset + 8, size).ToArray();
            offset += size + 12;
        }
        return values;
    }

    private static HighDepthPng Fixture(int width, int height, byte type, ushort[][] pixels,
        Dictionary<string, byte[]>? metadata = null)
    {
        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 16;
        header[9] = type;
        Add(png, "IHDR", header);
        if (metadata != null) foreach (var item in metadata) Add(png, item.Key, item.Value);
        using var zip = new MemoryStream();
        using (var zlib = new ZLibStream(zip, CompressionLevel.Fastest, true))
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                for (int x = 0; x < width; x++) zlib.Write(Words(pixels[y * width + x]));
            }
        Add(png, "IDAT", zip.ToArray());
        Add(png, "IEND", []);
        png.Position = 0;
        return HighDepthPng.Read(png);
    }

    private static byte[] Words(params ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), values[i]);
        return bytes;
    }

    private static void Add(Stream stream, string kind, byte[] data)
    {
        Span<byte> cell = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(cell, data.Length);
        stream.Write(cell);
        byte[] type = Encoding.ASCII.GetBytes(kind);
        stream.Write(type);
        stream.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in type.Concat(data))
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(cell, ~crc);
        stream.Write(cell);
    }
}
