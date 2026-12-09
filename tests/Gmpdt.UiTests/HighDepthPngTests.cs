// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class HighDepthPngTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentPngFixtureKeepsLowBytesAlphaAcrossFiltersAndInterlace(bool interlaced)
    {
        using var fixture = Fixture(11, 9, 6, interlaced);
        var png = HighDepthPng.Read(fixture);
        for (int y = 0; y < 9; y++)
            for (int x = 0; x < 11; x++)
                Assert.Equal((Sample(x, y, 0), Sample(x, y, 1), Sample(x, y, 2), Sample(x, y, 3)), png.Pixel(x, y));

        using var saved = new MemoryStream();
        png.Write(saved);
        byte[] bytes = saved.ToArray();
        Assert.Equal(16, bytes[24]); // IHDR bit-depth byte
        Assert.Equal(6, bytes[25]); // original RGBA PNG type
        saved.Position = 0;
        var reopened = HighDepthPng.Read(saved);
        Assert.Equal(png.Pixel(10, 8), reopened.Pixel(10, 8));
        // Verify every emitted sample independently; the writer emits one Sub-filtered pass.
        byte[] inflated = InflateIdat(bytes);
        const int stride = 11 * 8 + 1;
        Assert.Equal(9 * stride, inflated.Length);
        for (int y = 0; y < 9; y++)
        {
            int offset = y * stride;
            Assert.Equal(1, inflated[offset]);
            for (int b = 8; b < stride - 1; b++)
                inflated[offset + 1 + b] = unchecked((byte)(inflated[offset + 1 + b] + inflated[offset + 1 + b - 8]));
            for (int x = 0; x < 11; x++)
                for (int k = 0; k < 4; k++)
                    Assert.Equal(Sample(x, y, k), BinaryPrimitives.ReadUInt16BigEndian(inflated.AsSpan(offset + 1 + x * 8 + k * 2)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void GeometryIsLosslessAndRetainsChannelLayoutAndResolution(int colorType)
    {
        using var fixture = Fixture(5, 3, colorType, false);
        var png = HighDepthPng.Read(fixture);
        var keep = png.Pixel(1, 2);
        Assert.NotEqual((ushort)0, keep.R);
        if (colorType is 0 or 4) { Assert.Equal(keep.R, keep.G); Assert.Equal(keep.R, keep.B); }
        if (colorType is 0 or 2) Assert.Equal(ushort.MaxValue, keep.A);

        png.Mirror(horizontal: true);
        Assert.Equal(keep, png.Pixel(3, 2));
        png.Mirror(horizontal: false);
        Assert.Equal(keep, png.Pixel(3, 0));
        png.RotateClockwise();
        Assert.Equal((3, 5), (png.Width, png.Height));
        Assert.Equal(keep, png.Pixel(2, 3));

        using var saved = new MemoryStream();
        png.Write(saved);
        byte[] bytes = saved.ToArray();
        Assert.Equal(colorType, bytes[25]);
        var resolution = Chunk(bytes, "pHYs");
        Assert.Equal(4000, BinaryPrimitives.ReadInt32BigEndian(resolution));
        Assert.Equal(3000, BinaryPrimitives.ReadInt32BigEndian(resolution.AsSpan(4)));
        Assert.Equal(45455, BinaryPrimitives.ReadInt32BigEndian(Chunk(bytes, "gAMA")));
        saved.Position = 0;
        var reopened = HighDepthPng.Read(saved);
        Assert.Equal(keep, reopened.Pixel(2, 3));
    }

    [Fact]
    public void RejectsEightBitOversizedDimensionsCorruptionAndExcessInflation()
    {
        using var lowDepth = Fixture(2, 2, 6, false, bitDepth: 8);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(lowDepth));
        using var oversized = Fixture(2, 2, 6, false, declaredWidth: 32_769);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(oversized));
        using var pixelLimit = Fixture(2, 2, 6, false, declaredWidth: 30_000, declaredHeight: 500);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(pixelLimit));
        using var overflow = Fixture(2, 2, 6, false, tail: 1);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(overflow));
        using var normal = Fixture(2, 2, 6, false);
        var damaged = normal.ToArray();
        damaged[^1] ^= 1;
        using var corrupt = new MemoryStream(damaged);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(corrupt));
    }

    [Fact]
    public void SavingCopyNeverReplacesAnExistingFile()
    {
        using var fixture = Fixture(2, 2, 6, false);
        var image = HighDepthPng.Read(fixture);
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-high-depth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string destination = Path.Combine(directory, "copy.png");
            image.SaveNewFile(destination);
            Assert.Equal(image.Pixel(1, 1), HighDepthPng.Load(destination).Pixel(1, 1));
            byte[] original = File.ReadAllBytes(destination);
            image.Mirror(horizontal: false);
            Assert.Throws<IOException>(() => image.SaveNewFile(destination));
            Assert.Equal(original, File.ReadAllBytes(destination));
            Assert.Single(Directory.EnumerateFiles(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [AvaloniaFact]
    public void FileMenuOpensAnIndependentPixelInspector()
    {
        using var fixture = Fixture(3, 2, 6, true);
        var main = new MainWindow();
        main.Show();
        try
        {
            var menu = main.GetLogicalDescendants().OfType<MenuItem>()
                .Single(item => AutomationProperties.GetName(item) == "16-bit PNG Tool");
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var tool = Assert.IsType<HighDepthPngWindow>(Assert.Single(main.OwnedWindows));
            tool.SetImage(HighDepthPng.Read(fixture), "Precision.png");
            tool.InspectPixel(2, 1);
            Assert.Equal($"(2, 1)    R {Sample(2, 1, 0)}    G {Sample(2, 1, 1)}    B {Sample(2, 1, 2)}    A {Sample(2, 1, 3)}",
                tool.InspectedValues);
            tool.Close();
        }
        finally
        {
            foreach (var owned in main.OwnedWindows.ToArray()) owned.Close();
            main.Close();
        }
    }

    private static ushort Sample(int x, int y, int channel) =>
        (ushort)(35 + (x * 4627 + y * 6143 + channel * 1871) % 65490);

    private static MemoryStream Fixture(int width, int height, int colorType, bool interlaced,
        int bitDepth = 16, int declaredWidth = 0, int declaredHeight = 0, int tail = 0)
    {
        var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13], pHYs = new byte[9], gamma = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, declaredWidth == 0 ? width : declaredWidth);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), declaredHeight == 0 ? height : declaredHeight);
        header[8] = (byte)bitDepth;
        header[9] = (byte)colorType;
        header[12] = interlaced ? (byte)1 : (byte)0;
        WriteChunk(png, "IHDR", header);
        BinaryPrimitives.WriteInt32BigEndian(gamma, 45455);
        WriteChunk(png, "gAMA", gamma);
        BinaryPrimitives.WriteInt32BigEndian(pHYs, 3000);
        BinaryPrimitives.WriteInt32BigEndian(pHYs.AsSpan(4), 4000);
        pHYs[8] = 1;
        WriteChunk(png, "pHYs", pHYs);
        using var deflated = new MemoryStream();
        using (var compressed = new ZLibStream(deflated, CompressionLevel.Fastest, leaveOpen: true))
        {
            if (interlaced)
            {
                // Standard Adam7 pass order, independently assembled by the fixture.
                WritePass(0, 0, 8, 8); WritePass(4, 0, 8, 8); WritePass(0, 4, 4, 8);
                WritePass(2, 0, 4, 4); WritePass(0, 2, 2, 4); WritePass(1, 0, 2, 2);
                WritePass(0, 1, 1, 2);
            }
            else WritePass(0, 0, 1, 1);
            while (tail-- > 0) compressed.WriteByte(0);

            void WritePass(int startX, int startY, int dx, int dy)
            {
                if (width <= startX || height <= startY) return;
                int channels = colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };
                int bpp = channels * 2;
                byte[] previous = new byte[((width - startX + dx - 1) / dx) * bpp];
                int rowNumber = 0;
                for (int y = startY; y < height; y += dy)
                {
                    var row = new byte[previous.Length];
                    for (int x = startX, p = 0; x < width; x += dx)
                        for (int k = 0; k < channels; k++, p += 2)
                            BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(p), Sample(x, y, k));
                    int filter = rowNumber++ % 5;
                    compressed.WriteByte((byte)filter);
                    for (int i = 0; i < row.Length; i++)
                    {
                        int left = i >= bpp ? row[i - bpp] : 0;
                        int top = previous[i];
                        int diagonal = i >= bpp ? previous[i - bpp] : 0;
                        int prediction = filter switch
                        {
                            1 => left, 2 => top, 3 => (left + top) / 2,
                            4 => new[] { left, top, diagonal }.OrderBy(value => Math.Abs(value - (left + top - diagonal))).First(),
                            _ => 0,
                        };
                        compressed.WriteByte(unchecked((byte)(row[i] - prediction)));
                    }
                    previous = row;
                }
            }
        }
        byte[] packed = deflated.ToArray();
        WriteChunk(png, "IDAT", packed.AsSpan(0, packed.Length / 2));
        WriteChunk(png, "IDAT", packed.AsSpan(packed.Length / 2));
        WriteChunk(png, "IEND", ReadOnlySpan<byte>.Empty);
        png.Position = 0;
        return png;
    }

    private static void WriteChunk(Stream output, string name, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        var type = Encoding.ASCII.GetBytes(name);
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        output.Write(type);
        output.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in type.Concat(data.ToArray()))
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        output.Write(word);
    }

    private static byte[] InflateIdat(byte[] png)
    {
        using var packed = new MemoryStream();
        for (int p = 8; p < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(p));
            if (png.AsSpan(p + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(png.AsSpan(p + 8, length));
            p += length + 12;
        }
        packed.Position = 0;
        using var output = new MemoryStream();
        using var decompressed = new ZLibStream(packed, CompressionMode.Decompress);
        decompressed.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] Chunk(byte[] png, string name)
    {
        var type = Encoding.ASCII.GetBytes(name);
        for (int p = 8; p < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(p));
            if (png.AsSpan(p + 4, 4).SequenceEqual(type)) return png.AsSpan(p + 8, length).ToArray();
            p += length + 12;
        }
        throw new InvalidDataException("Missing fixture chunk: " + name);
    }
}
