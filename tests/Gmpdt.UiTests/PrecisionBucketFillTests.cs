// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionBucketFillTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const ushort Full = ushort.MaxValue;
    private static readonly (ushort R, ushort G, ushort B, ushort A) Seed = (0x1234, 0xABCD, 0x0102, Full);
    private static readonly (ushort R, ushort G, ushort B, ushort A) Ink = (0xFEAB, 0x7F6F, 0x1001, 0xCCDB);

    [Fact]
    public void ExactStraightChannelToleranceAndFourConnectivityDoNotJumpCorners()
    {
        var source = Make(4, 3, (x, y) => (x, y) switch
        {
            (0, 0) or (0, 1) or (1, 2) or (3, 0) => Seed,
            (1, 0) => (0x1235, Seed.G, Seed.B, Seed.A),
            _ => (0x1236, Seed.G, Seed.B, Seed.A),
        });
        var exact = source.FloodFill(0, 0, Ink, cancellationToken: Token);
        Assert.Equal(Ink, exact.Pixel(0, 1));
        Assert.Equal(source.Pixel(1, 0), exact.Pixel(1, 0));

        var tolerant = source.FloodFill(0, 0, Ink, tolerance: 1, cancellationToken: Token);
        Assert.Equal(Ink, tolerant.Pixel(0, 0));
        Assert.Equal(Ink, tolerant.Pixel(0, 1));
        Assert.Equal(Ink, tolerant.Pixel(1, 0));
        Assert.Equal(Seed, tolerant.Pixel(1, 2)); // diagonally touching a matching pixel is not connected
        Assert.Equal(Seed, tolerant.Pixel(3, 0)); // a channel difference of two blocks the path
        Assert.Equal(source.Pixel(2, 0), tolerant.Pixel(2, 0));
        Assert.Equal(Seed, source.Pixel(0, 0));
    }

    [Fact]
    public void SelectionBarrierStopsAnOtherwiseConnectedRegionAndUnchangedTilesAndMasksAreShared()
    {
        var source = Make(130, 1, (_, _) => Seed);
        var left = PrecisionSelection.Rectangle(130, 1, 0, 0, 2.5, 1);
        var right = PrecisionSelection.Rectangle(130, 1, 4, 0, 7, 1);
        var combined = PrecisionSelection.Combine(left, right, SelMode.Add);
        var mask = PrecisionTileRaster.Blank(130, 1, 1).Edit();
        mask.Set(1, 0, 0, 17);
        var original = new HighDepthProject(source, "Base").UpdateMask(0, mask.Freeze());
        var erasePigment = (R: (ushort)0x0011, G: (ushort)0xABCD, B: (ushort)0x1235, A: (ushort)0);
        var edited = source.FloodFill(0, 0, erasePigment, tolerance: Full, selection: combined, cancellationToken: Token);
        var updated = original.ReplaceImage(0, edited);

        Assert.Equal(erasePigment, edited.Pixel(1, 0));
        Assert.Equal((Seed.R, Seed.G, Seed.B, (ushort)0x7FFF), edited.Pixel(2, 0)); // half edge: no transparent pigment fringe
        Assert.Equal(Seed, edited.Pixel(3, 0));
        Assert.Equal(Seed, edited.Pixel(4, 0)); // separately selected, but not reachable from seed
        Assert.Equal(Seed, edited.Pixel(129, 0));
        Assert.Equal(2, edited.SharedTileCount(source));
        Assert.Same(original[0].Mask, updated[0].Mask);
        Assert.Equal(17, updated[0].Mask!.Get(1, 0, 0));
        Assert.Same(source, source.FloodFill(3, 0, Ink, selection: combined, cancellationToken: Token));
    }

    [Fact]
    public void SourceOverUsesSelectedAlphaAndDoesNotLeakHiddenRgbAtAFractionalEdge()
    {
        var hidden = (R: (ushort)0, G: (ushort)0xFEFA, B: (ushort)0, A: (ushort)0);
        var blue = (R: (ushort)0, G: (ushort)0, B: (ushort)0x1235, A: (ushort)0xFEDC);
        var source = Make(3, 1, (_, _) => hidden);
        var selection = PrecisionSelection.Rectangle(3, 1, 0, 0, 1.5, 1);
        var fill = source.FloodFill(0, 0, blue, mode: HighDepthPng.FillMode.SourceOver, selection: selection, cancellationToken: Token);

        ushort partialAlpha = (ushort)(((long)blue.A * selection.GetCoverage(1, 0) + Full / 2) / Full);
        Assert.Equal(blue, fill.Pixel(0, 0));
        Assert.Equal((blue.R, blue.G, blue.B, partialAlpha), fill.Pixel(1, 0));
        Assert.Equal(hidden, fill.Pixel(2, 0));
        Assert.Same(source, source.FloodFill(0, 0, hidden, mode: HighDepthPng.FillMode.SourceOver, cancellationToken: Token));

        var normal = Make(1, 1, (_, _) => Seed);
        var over = normal.FloodFill(0, 0, Ink, mode: HighDepthPng.FillMode.SourceOver, cancellationToken: Token);
        Assert.Equal(Full, over.Pixel(0, 0).A);
        Assert.NotEqual(Ink.R, over.Pixel(0, 0).R);
    }

    [Fact]
    public void ToleranceIncludesHiddenRgbAndAlphaAtTheLeastSignificantWord()
    {
        var hidden = (R: (ushort)0x1234, G: (ushort)0x4567, B: (ushort)0x89AB, A: (ushort)0);
        var paint = (R: (ushort)0x4321, G: (ushort)0xBBCD, B: (ushort)0xEEDD, A: (ushort)0);
        var source = Make(4, 1, (x, _) => x switch
        {
            0 => hidden,
            1 => ((ushort)0x1235, hidden.G, hidden.B, (ushort)0),
            2 => (hidden.R, hidden.G, hidden.B, (ushort)1),
            _ => ((ushort)0x1236, hidden.G, hidden.B, (ushort)0),
        });
        var exact = source.FloodFill(0, 0, paint, tolerance: 0, cancellationToken: Token);
        Assert.Equal(paint, exact.Pixel(0, 0));
        Assert.Equal(source.Pixel(1, 0), exact.Pixel(1, 0));
        var oneUnit = source.FloodFill(0, 0, paint, tolerance: 1, cancellationToken: Token);
        Assert.Equal(paint, oneUnit.Pixel(1, 0));
        Assert.Equal(paint, oneUnit.Pixel(2, 0));
        Assert.Equal(source.Pixel(3, 0), oneUnit.Pixel(3, 0));
    }

    [Fact]
    public void KeyedRgbPromotesToExplicitAlphaWithoutChangingUnselectedHiddenPixels()
    {
        var key = (R: (ushort)0x1234, G: (ushort)0xA0B1, B: (ushort)0xC0D1);
        var source = Make(3, 1, (x, _) => x == 1 ? ((ushort)0x1235, key.G, key.B, Full) : (key.R, key.G, key.B, (ushort)0), key);
        Assert.Equal("RGB", source.Channels);
        Assert.Equal(0, source.Pixel(0, 0).A);
        Assert.Equal(Full, source.Pixel(1, 0).A);
        var result = source.FloodFill(0, 0, Ink, tolerance: 1, cancellationToken: Token);
        Assert.Equal("RGBA", result.Channels);
        Assert.Equal(Ink, result.Pixel(0, 0));
        Assert.Equal(source.Pixel(1, 0), result.Pixel(1, 0)); // alpha mismatch blocks traversal despite RGB tolerance
        Assert.Equal(source.Pixel(2, 0), result.Pixel(2, 0)); // disconnected keyed hidden RGB stays exact

        using var saved = new MemoryStream();
        result.Write(saved);
        saved.Position = 0;
        var reopened = HighDepthPng.Read(saved);
        Assert.Equal(source.Pixel(2, 0), reopened.Pixel(2, 0));
        Assert.Equal("RGB", source.Channels); // source revision is not rewritten
    }

    [Fact]
    public void UnchangedFillReusesTheImageAndInvalidOrCancelledOperationsDoNotChangeIt()
    {
        var source = Make(4, 3, (_, _) => Seed);
        Assert.Same(source, source.FloodFill(0, 0, Seed, cancellationToken: Token));
        Assert.Same(source, source.FloodFill(0, 0, Ink, selection: PrecisionSelection.Empty(4, 3), cancellationToken: Token));
        Assert.Throws<ArgumentException>(() => source.FloodFill(0, 0, Ink, selection: PrecisionSelection.Empty(2, 2), cancellationToken: Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.FloodFill(-1, 0, Ink, cancellationToken: Token));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => source.FloodFill(0, 0, Ink, cancellationToken: cancellation.Token));
        Assert.Equal(Seed, source.Pixel(0, 0));
    }

    [Fact]
    public void BoundedWordQueueMatchesReferenceFourNeighborTraversalAcrossRowsAndWords()
    {
        const int width = 71, height = 47;
        var random = new Random(2026);
        var values = new ushort[width * height];
        for (int i = 0; i < values.Length; i++)
            values[i] = (ushort)(Seed.R + (random.Next(8) < 6 ? random.Next(2) : 2));
        values[0] = Seed.R;
        var source = Make(width, height, (x, y) => (values[y * width + x], Seed.G, Seed.B, Seed.A));
        var output = source.FloodFill(0, 0, Ink, tolerance: 1, cancellationToken: Token);

        var queue = new Queue<(int X, int Y)>();
        var reached = new bool[width * height];
        Reach(0, 0);
        while (queue.TryDequeue(out var p))
        {
            Reach(p.X - 1, p.Y); Reach(p.X + 1, p.Y);
            Reach(p.X, p.Y - 1); Reach(p.X, p.Y + 1);
        }
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                Assert.Equal(reached[y * width + x] ? Ink : source.Pixel(x, y), output.Pixel(x, y));

        void Reach(int x, int y)
        {
            if ((uint)x >= width || (uint)y >= height) return;
            int index = y * width + x;
            if (reached[index] || values[index] > Seed.R + 1) return;
            reached[index] = true;
            queue.Enqueue((x, y));
        }
    }

    // Independent 16-bit PNG fixture: literal filter-0 rows, no editor painting,
    // preserving arbitrary hidden RGB and optionally a true color key.
    private static HighDepthPng Make(int w, int h, Func<int, int, (ushort R, ushort G, ushort B, ushort A)> sample,
        (ushort R, ushort G, ushort B)? key = null)
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            Span<byte> sampleBytes = stackalloc byte[8];
            for (int y = 0; y < h; y++)
            {
                zlib.WriteByte(0);
                for (int x = 0; x < w; x++)
                {
                    var pixel = sample(x, y);
                    BinaryPrimitives.WriteUInt16BigEndian(sampleBytes, pixel.R);
                    BinaryPrimitives.WriteUInt16BigEndian(sampleBytes[2..], pixel.G);
                    BinaryPrimitives.WriteUInt16BigEndian(sampleBytes[4..], pixel.B);
                    BinaryPrimitives.WriteUInt16BigEndian(sampleBytes[6..], pixel.A);
                    zlib.Write(sampleBytes[..(key.HasValue ? 6 : 8)]);
                }
            }
        }

        using var output = new MemoryStream();
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, w);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), h);
        header[8] = 16;
        header[9] = key.HasValue ? (byte)2 : (byte)6;
        Chunk(output, "IHDR"u8, header);
        if (key is { } transparent)
        {
            Span<byte> bytes = stackalloc byte[6];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, transparent.R);
            BinaryPrimitives.WriteUInt16BigEndian(bytes[2..], transparent.G);
            BinaryPrimitives.WriteUInt16BigEndian(bytes[4..], transparent.B);
            Chunk(output, "tRNS"u8, bytes);
        }
        Chunk(output, "IDAT"u8, raw.ToArray());
        Chunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        output.Position = 0;
        return HighDepthPng.Read(output);
    }

    private static void Chunk(Stream stream, ReadOnlySpan<byte> name, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        stream.Write(word);
        stream.Write(name);
        stream.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in name) Append(value);
        foreach (byte value in data) Append(value);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        stream.Write(word);
        void Append(byte value)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
        }
    }
}
