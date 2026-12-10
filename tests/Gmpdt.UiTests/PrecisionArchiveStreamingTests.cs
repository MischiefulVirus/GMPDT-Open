// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed partial class HighDepthPngTests
{
    [Theory]
    [InlineData(CompressionLevel.NoCompression)]
    [InlineData(CompressionLevel.Optimal)]
    public void PrecisionArchiveOpensStoredAndDeflatedLayersAndMasksFromEditorPath(CompressionLevel compression)
    {
        using var image = Fixture(5, 3, 6, true);
        using var mask = Fixture(5, 3, 0, true);
        using var archive = PrecisionZip(image.ToArray(), mask.ToArray(), compression);
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-archive-{Guid.NewGuid():N}.gmp16");
        try
        {
            File.WriteAllBytes(path, archive.ToArray());
            var project = HighDepthPngPane.ReadProjectPath(path);
            var layer = project[0];
            Assert.Equal("Camera", layer.Name);
            Assert.False(layer.MaskEnabled);
            Assert.Equal((ushort)32513, layer.Opacity);
            Assert.Equal((Sample(4, 2, 0), Sample(4, 2, 1), Sample(4, 2, 2), Sample(4, 2, 3)), layer.Image.Pixel(4, 2));
            Assert.Equal(Sample(1, 1, 0), layer.Mask!.Get(1, 1, 0));
            using var output = new MemoryStream();
            layer.Image.Write(output);
            foreach (string tag in new[] { "gAMA", "pHYs" })
                Assert.Equal(Chunk(image.ToArray(), tag), Chunk(output.ToArray(), tag));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("layer-0.png", 1)]
    [InlineData("layer-0.png", -1)]
    [InlineData("mask-0.png", 1)]
    [InlineData("mask-0.png", -1)]
    public void PrecisionArchiveRejectsWrongDeclaredUncompressedLength(string name, int change)
    {
        using var image = Fixture(2, 2, 0, false);
        using var archive = PrecisionZip(image.ToArray(), image.ToArray(), CompressionLevel.NoCompression);
        byte[] bytes = archive.ToArray();
        int record = CentralEntry(bytes, name);
        var size = bytes.AsSpan(record + 24, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(BinaryPrimitives.ReadUInt32LittleEndian(size) + change));
        using var input = new MemoryStream(bytes, writable: false);
        Assert.Throws<InvalidDataException>(() => HighDepthProject.Read(input));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PrecisionArchiveRejectsPngCrcOrTrailingBytesInsideLayerOrMask(bool damageMask, bool trailingBytes)
    {
        using var image = Fixture(2, 2, 0, false);
        byte[] good = image.ToArray(), bad = (byte[])good.Clone();
        if (trailingBytes) Array.Resize(ref bad, bad.Length + 1);
        else
        {
            var idat = PngChunksForFixture(bad).First(chunk => chunk.Name == "IDAT");
            bad[idat.Start + 8 + idat.Count] ^= 1; // Only the PNG CRC, not the ZIP checksum.
        }
        using var archive = PrecisionZip(damageMask ? good : bad, damageMask ? bad : good, CompressionLevel.Optimal);
        Assert.Throws<InvalidDataException>(() => HighDepthProject.Read(archive));
    }

    [Theory]
    [InlineData(3, 0, 16)]
    [InlineData(2, 6, 16)]
    [InlineData(2, 0, 8)]
    public void PrecisionArchiveRejectsMismatchedMaskAtHeaderBeforeIdat(int width, int colorType, int depth)
    {
        using var fixture = Fixture(width, 2, colorType, false, bitDepth: depth);
        byte[] bytes = fixture.ToArray();
        using var source = new ForwardOnly(bytes, 2);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadMaskRaster(source, 2, 2, bytes.Length));
        Assert.Equal(29, source.BytesRead); // Through IHDR data only; no compressed sample was read.
    }

    [Fact]
    public void PrecisionArchiveStillRejectsMaskTransparencyKeysBeforeIdat()
    {
        using var fixture = Fixture(2, 2, 0, false, keyed: true);
        byte[] bytes = fixture.ToArray();
        using var source = new ForwardOnly(bytes, 2);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.ReadMaskRaster(source, 2, 2, bytes.Length));
        Assert.True(source.BytesRead < PngChunksForFixture(bytes).First(chunk => chunk.Name == "IDAT").Start);
    }

    [Fact]
    public void PrecisionArchiveDoesNotAllocateASecondEncodedLayerOrMask()
    {
        using var small = Fixture(2, 2, 0, false);
        using var warm = PrecisionZip(small.ToArray(), small.ToArray(), CompressionLevel.NoCompression);
        _ = HighDepthProject.Read(warm);
        using var png = SparseStoredIdat(1024, 768);
        Assert.True(png.Length > 1_500_000);
        var bytes = png.GetBuffer().AsSpan(0, (int)png.Length);
        using var archive = PrecisionZip(bytes, bytes, CompressionLevel.NoCompression);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var project = HighDepthProject.Read(archive);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"Two PNG entries: {png.Length * 2:N0} bytes; archive reopen managed allocation: {allocated:N0} bytes.");
        Assert.InRange(allocated, 0L, 1024L * 1024);
        Assert.Equal(1024, project.Width);
        Assert.Equal((ushort)0, project[0].Mask!.Get(1023, 767, 0));
    }

    private static MemoryStream PrecisionZip(ReadOnlySpan<byte> layer, ReadOnlySpan<byte> mask, CompressionLevel compression)
    {
        var result = new MemoryStream();
        using (var archive = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var entry = archive.CreateEntry("gmpdt-precision.json").Open())
            {
                entry.Write(Encoding.UTF8.GetPreamble()); // Stream-based manifest parsing accepts UTF-8 BOM.
                entry.Write("""{"Version":2,"Layers":[{"Name":"Camera","Visible":true,"Opacity":32513,"HasMask":true,"MaskDisabled":true}]}"""u8);
            }
            using (var entry = archive.CreateEntry("layer-0.png", compression).Open()) entry.Write(layer);
            using (var entry = archive.CreateEntry("mask-0.png", compression).Open()) entry.Write(mask);
        }
        result.Position = 0;
        return result;
    }

    private static int CentralEntry(byte[] archive, string name)
    {
        // Fixtures have one ordinary EOCD, with no archive comment or Zip64 records.
        int start = BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(archive.Length - 22 + 16, 4));
        while (start + 46 <= archive.Length && BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(start)) == 0x02014B50)
        {
            int n = BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(start + 28));
            if (Encoding.UTF8.GetString(archive, start + 46, n) == name) return start;
            int extra = BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(start + 30));
            int comment = BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(start + 32));
            start += 46 + n + extra + comment;
        }
        throw new InvalidDataException($"Missing fixture central directory entry {name}.");
    }
}
