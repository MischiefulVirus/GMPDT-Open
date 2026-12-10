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
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void StreamingIdatReconstructsSplitSamplesAndAdam7(bool seekable, bool interlaced)
    {
        using var fixture = Fixture(13, 11, 6, interlaced);
        byte[] png = Rechunk(fixture.ToArray());
        using var input = Input(png, seekable);
        var image = HighDepthPng.Read(input, png.Length); // Includes the signature, every header/CRC and IEND.
        foreach (var (x, y) in new[] { (0, 0), (12, 10), (4, 7) })
            Assert.Equal((Sample(x, y, 0), Sample(x, y, 1), Sample(x, y, 2), Sample(x, y, 3)), image.Pixel(x, y));
        if (input is ForwardOnly forward) Assert.Equal(png.Length, forward.BytesRead);
        else Assert.Equal(input.Length, input.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StreamingIdatRejectsLateCrcTruncationExtraInflationAndNonconsecutiveData(bool seekable)
    {
        using var fixture = Fixture(5, 3, 2, false);
        var png = Rechunk(fixture.ToArray()); // Ends with a valid empty IDAT followed by IEND.
        var late = (byte[])png.Clone();
        late[^13] ^= 1; // Bad CRC on a late IDAT, after every required pixel has already been produced.
        Rejected(late);
        Rejected(png[..^1]); // Truncated IEND CRC.
        Rejected(png[..^12]); // Missing IEND.
        Rejected(png.Concat(new byte[] { 42 }).ToArray());
        using (var order = new MemoryStream())
        {
            order.Write(png.AsSpan(0, png.Length - 12));
            WriteChunk(order, "tEXt", "after pixels"u8);
            WriteChunk(order, "IDAT", Array.Empty<byte>());
            WriteChunk(order, "IEND", Array.Empty<byte>());
            Rejected(order.ToArray());
        }
        using var expanded = Fixture(5, 3, 2, false, tail: 1);
        Rejected(expanded.ToArray());

        void Rejected(byte[] bytes)
        {
            using var source = Input(bytes, seekable);
            Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(source));
        }
    }

    [Fact]
    public void ForwardOnlyImportAccountsForCrcsAndRejectsDeclaredLengthBeforeReadingPayload()
    {
        using var fixture = Fixture(5, 2, 6, false);
        byte[] png = fixture.ToArray();
        using var shortBudget = new ForwardOnly(png, 3);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(shortBudget, png.Length - 1));
        Assert.True(shortBudget.BytesRead <= png.Length - 1);
        using var trailing = new ForwardOnly(png.Concat(new byte[] { 42 }).ToArray(), 2);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(trailing, png.Length));
        Assert.Equal(png.Length + 1, trailing.BytesRead); // the one-byte EOF probe rejects the excess
        var idat = PngChunksForFixture(png).First(record => record.Name == "IDAT");
        byte[] huge = (byte[])png.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(huge.AsSpan(idat.Start), uint.MaxValue);
        using var malicious = new ForwardOnly(huge, 2);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(malicious));
        Assert.Equal(idat.Start + 8, malicious.BytesRead); // not even one byte of purported image data
    }

    [Fact]
    public void LargeSparseStoredIdatDoesNotAllocateASecondCompressedImage()
    {
        using var warm = Fixture(2, 2, 0, false);
        _ = HighDepthPng.Read(warm);
        // Uncompressed deflate blocks yield >1.5 MB of genuine IDAT while zero samples
        // need no output tiles. Measure decoding only, not construction or test streams.
        const int w = 1024, h = 768;
        using var encoded = SparseStoredIdat(w, h);
        Assert.True(encoded.Length > 1_500_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var image = HighDepthPng.Read(encoded);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"Encoded input: {encoded.Length:N0} bytes; decoding managed allocation: {allocated:N0} bytes.");
        Assert.InRange(allocated, 0L, 512L * 1024);
        Assert.Equal(((ushort)0, (ushort)0, (ushort)0, ushort.MaxValue), image.Pixel(w - 1, h - 1));
    }

    private static MemoryStream SparseStoredIdat(int w, int h)
    {
        var encoded = new MemoryStream();
        encoded.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, w); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), h);
        header[8] = 16;
        WriteChunk(encoded, "IHDR", header);
        using (var idat = new MemoryStream())
        {
            using (var z = new ZLibStream(idat, CompressionLevel.NoCompression, true))
            {
                byte[] row = new byte[1 + 2 * w];
                for (int y = 0; y < h; y++) z.Write(row);
            }
            for (int p = 0; p < idat.Length; p += 65536)
                WriteChunk(encoded, "IDAT", idat.GetBuffer().AsSpan(p, Math.Min(65536, (int)idat.Length - p)));
        }
        WriteChunk(encoded, "IEND", Array.Empty<byte>());
        encoded.Position = 0;
        return encoded;
    }

    private static byte[] Rechunk(byte[] png)
    {
        using var output = new MemoryStream();
        output.Write(png.AsSpan(0, 8));
        foreach (var (name, start, count) in PngChunksForFixture(png))
        {
            var body = png.AsSpan(start + 8, count);
            if (name == "IDAT")
            {
                WriteChunk(output, "IDAT", Array.Empty<byte>());
                for (int p = 0; p < count; p += 3) WriteChunk(output, "IDAT", body.Slice(p, Math.Min(3, count - p)));
                WriteChunk(output, "IDAT", Array.Empty<byte>());
            }
            else WriteChunk(output, name, body);
        }
        return output.ToArray();
    }

    private static List<(string Name, int Start, int Count)> PngChunksForFixture(byte[] png)
    {
        var result = new List<(string, int, int)>();
        int i = 8;
        while (i < png.Length)
        {
            int count = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i));
            result.Add((Encoding.ASCII.GetString(png, i + 4, 4), i, count));
            i = checked(i + 12 + count);
        }
        return result;
    }

    private static Stream Input(byte[] data, bool seekable) =>
        seekable ? new MemoryStream(data, writable: false) : new ForwardOnly(data, 2);

    private sealed class ForwardOnly(byte[] bytes, int maxRead) : Stream
    {
        internal int BytesRead { get; private set; }
        public override int Read(Span<byte> buffer)
        {
            int n = Math.Min(bytes.Length - BytesRead, Math.Min(buffer.Length, maxRead));
            bytes.AsSpan(BytesRead, n).CopyTo(buffer);
            BytesRead += n;
            return n;
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long length) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
    }
}
