// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Buffers.Binary;
using System.IO.Compression;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionSmudgeStrokeTests
{
    private const ushort Full = ushort.MaxValue;
    private static readonly (ushort R, ushort G, ushort B) Ink = (0x1235, 0xABCD, 0x6789);
    private static readonly (ushort R, ushort G, ushort B) HiddenInk = (0xFFFF, 0x0001, 0xF123);

    [Fact]
    public void VisiblePigmentCarriesExactLowBitsAndHasNoNewSwatchColor()
    {
        var source = Stamp(HighDepthPng.Blank(64, 18), Ink, 5, 5);
        source = Stamp(source, (0x1236, Ink.G, Ink.B), 5, 12);
        var top = Drag(source, 5, 5, 40, 5, diameter: 1);
        var bottom = Drag(top.Image, 5, 12, 40, 12, diameter: 1);
        var a = bottom.Image.Pixel(40, 5);
        var b = bottom.Image.Pixel(40, 12);
        Assert.True(top.Changed);
        Assert.True(bottom.Changed);
        Assert.True(a.A > 0);
        Assert.True(b.A > 0);
        Assert.Equal(Ink, (a.R, a.G, a.B));
        Assert.Equal(((ushort)0x1236, Ink.G, Ink.B), (b.R, b.G, b.B));
        Assert.Equal((ushort)0, source.Pixel(40, 5).A);
        Assert.Equal((ushort)0, source.Pixel(40, 12).A);
    }

    [Fact]
    public void TransparentNeighborsCannotTintTheReservoirAndFullyTransparentStrokesDoNothing()
    {
        var source = Stamp(HighDepthPng.Blank(64, 18), HiddenInk, 9, 8);
        var erase = new HighDepthPng.PaintStroke(source, default, Full, 1, erase: true);
        erase.DrawSegment(9.5, 8.5, 9.5, 8.5);
        var hidden = erase.Image;
        Assert.Equal((HiddenInk.R, HiddenInk.G, HiddenInk.B, (ushort)0), hidden.Pixel(9, 8));
        Assert.False(Drag(hidden, 8, 8, 40, 8, diameter: 4).Changed);

        var visible = Stamp(hidden, Ink, 8, 8);
        var stroke = Drag(visible, 8, 8, 40, 8, diameter: 4);
        var far = stroke.Image.Pixel(40, 8);
        Assert.True(stroke.Changed);
        Assert.True(far.A > 0);
        Assert.Equal(Ink, (far.R, far.G, far.B));
    }

    [Fact]
    public void SelectionClipsBothPickupAndDestinationAtTrueOneStepCoverage()
    {
        var source = Stamp(HighDepthPng.Blank(64, 18), Ink, 7, 8);
        var selection = PrecisionSelection.Rectangle(64, 18, 4, 0, 24 + 1 / 65535d, 18);
        Assert.Equal((ushort)1, selection.GetCoverage(24, 8));
        var stroke = Drag(source, 7, 8, 45, 8, diameter: 1, selection: selection);
        Assert.Equal((Ink.R, Ink.G, Ink.B, (ushort)1), stroke.Image.Pixel(24, 8));
        Assert.Equal((ushort)0, stroke.Image.Pixel(25, 8).A);
        Assert.Equal((ushort)0, stroke.Image.Pixel(45, 8).A);

        var outside = PrecisionSelection.Rectangle(64, 18, 15, 0, 46, 18);
        Assert.False(Drag(source, 7, 8, 45, 8, diameter: 1, selection: outside).Changed);
        Assert.Throws<ArgumentException>(() => new HighDepthPng.SmudgeStroke(source, Full, 1, selection: PrecisionSelection.Empty(8, 4)));
    }

    [Fact]
    public void ClickOrDisabledToolDoesNothingAndPublishedTilesStayImmutableAcrossTheGesture()
    {
        var solid = new HighDepthPng.PaintStroke(HighDepthPng.Blank(192, 96), (0x0141, 0x0720, 0x097A), Full, 256, erase: false);
        solid.DrawSegment(65.5, 48.5, 150.5, 48.5);
        var source = Stamp(solid.Image, (0xEB14, 0xF123, 0xFF24), 8, 20);
        var click = new HighDepthPng.SmudgeStroke(source, Full, 1);
        click.AddSample(8.5, 20.5);
        click.Finish();
        Assert.False(click.Changed);
        Assert.False(Drag(source, 8, 20, 52, 20, 1, strength: 0).Changed);
        Assert.False(Drag(source, 8, 20, 52, 20, 1, pickup: 0).Changed);
        Assert.Throws<ArgumentOutOfRangeException>(() => new HighDepthPng.SmudgeStroke(source, Full, double.NaN));

        var stroke = new HighDepthPng.SmudgeStroke(source, Full, 1, pickup: 1);
        stroke.AddSample(8.5, 20.5);
        stroke.AddSample(22.5, 20.5);
        var preview = stroke.Image;
        stroke.AddSample(52.5, 20.5);
        stroke.Finish();
        var result = stroke.Image;
        Assert.True(stroke.Changed);
        Assert.Equal(source.Pixel(46, 20), preview.Pixel(46, 20));
        Assert.NotEqual(source.Pixel(46, 20), result.Pixel(46, 20));
        Assert.Equal(preview.Pixel(16, 20), result.Pixel(16, 20));
        Assert.True(source.SharedTileCount(result) >= 5);
        Assert.Equal(source.Pixel(184, 87), result.Pixel(184, 87));
        stroke.AddSample(88.5, 20.5);
        Assert.Same(result, stroke.Image);
    }

    [Fact]
    public void TransparencyKeyIsPromotedOnlyAfterChangingAStillSixteenBitGrayLayer()
    {
        using var bytes = GrayKeyPng(24, 65535, opaqueAt: 3, opaqueGray: 0x1235);
        var source = HighDepthPng.Read(bytes);
        Assert.Equal("Grayscale", source.Channels);
        Assert.Equal((Full, Full, Full, (ushort)0), source.Pixel(8, 0));
        var click = new HighDepthPng.SmudgeStroke(source, Full, 1);
        click.AddSample(3.5, .5);
        click.Finish();
        Assert.False(click.Changed);
        Assert.Equal("Grayscale", click.Image.Channels);

        var stroke = Drag(source, 3, 0, 18, 0, diameter: 1, strength: 45000);
        var p = stroke.Image.Pixel(18, 0);
        Assert.True(stroke.Changed);
        Assert.Equal("Grayscale + alpha", stroke.Image.Channels);
        Assert.Equal((ushort)0x1235, p.R);
        Assert.Equal(p.R, p.G);
        Assert.Equal(p.R, p.B);
        Assert.InRange((int)p.A, 1, 45000);
        Assert.Equal(source.Pixel(23, 0), stroke.Image.Pixel(23, 0));
        Assert.Equal((Full, Full, Full, (ushort)0), source.Pixel(18, 0));
    }

    private static HighDepthPng Stamp(HighDepthPng source, (ushort R, ushort G, ushort B) color, int x, int y)
    {
        var brush = new HighDepthPng.PaintStroke(source, color, Full, 1, erase: false);
        brush.DrawSegment(x + .5, y + .5, x + .5, y + .5);
        return brush.Image;
    }

    private static HighDepthPng.SmudgeStroke Drag(HighDepthPng source, int ax, int ay, int bx, int by,
        double diameter, ushort strength = Full, ushort pickup = Full, PrecisionSelection? selection = null)
    {
        var stroke = new HighDepthPng.SmudgeStroke(source, strength, diameter, pickup, selection);
        stroke.AddSample(ax + .5, ay + .5);
        stroke.AddSample(bx + .5, by + .5);
        stroke.Finish();
        return stroke;
    }

    private static MemoryStream GrayKeyPng(int w, ushort key, int opaqueAt, ushort opaqueGray)
    {
        var result = new MemoryStream();
        result.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, w);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 1);
        header[8] = 16;
        Chunk("IHDR"u8, header);
        Span<byte> transparent = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(transparent, key);
        Chunk("tRNS"u8, transparent);
        using var compressed = new MemoryStream();
        using (var stream = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] pixels = new byte[1 + 2 * w];
            for (int x = 0; x < w; x++)
                BinaryPrimitives.WriteUInt16BigEndian(pixels.AsSpan(1 + 2 * x), x == opaqueAt ? opaqueGray : key);
            stream.Write(pixels);
        }
        Chunk("IDAT"u8, compressed.ToArray());
        Chunk("IEND"u8, ReadOnlySpan<byte>.Empty);
        result.Position = 0;
        return result;

        void Chunk(ReadOnlySpan<byte> tag, ReadOnlySpan<byte> data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            result.Write(number);
            result.Write(tag);
            result.Write(data);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in tag) crc = Accumulate(crc, b);
            foreach (byte b in data) crc = Accumulate(crc, b);
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            result.Write(number);
        }

        static uint Accumulate(uint state, byte value)
        {
            state ^= value;
            for (int bit = 0; bit < 8; bit++) state = (state & 1) != 0 ? 0xEDB88320 ^ (state >>> 1) : state >>> 1;
            return state;
        }
    }
}
