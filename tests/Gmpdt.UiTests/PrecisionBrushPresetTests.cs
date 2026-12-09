// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionBrushPresetTests
{
    [Fact]
    public void EmbeddedCoverageKeepsAdjacentLowBitsAndPaintsThemAfterRoundTrip()
    {
        ushort[] samples = { 0x1234, 0x1235, 0x0001, 0xFFFF };
        var preset = new PrecisionBrushPreset(9.375, 0xFFFE, 0xFFFD,
            HighDepthPng.PaintTexture.FromExactCoverage(4, 1, samples));
        samples[0] = 0; // The preset texture owns an immutable copy.
        byte[] encoded = Save(preset);
        using var input = new FragmentedStream(encoded);
        var result = PrecisionBrushPreset.Load(input);
        Assert.Equal(preset.Diameter, result.Diameter);
        Assert.Equal((ushort)0xFFFE, result.Opacity);
        Assert.Equal((ushort)0xFFFD, result.Hardness);
        var texture = Assert.IsType<HighDepthPng.PaintTexture>(result.Texture);
        Assert.Equal(4, texture.Width);
        Assert.Equal(1, texture.Height);
        Assert.Equal((ushort)0x1234, texture.Sample(0, 0));
        Assert.Equal((ushort)0x1235, texture.Sample(1, 0));
        Assert.Equal((ushort)1, texture.Sample(2, 0));
        Assert.Equal((ushort)65535, texture.Sample(3, 0));
        Assert.Equal(encoded, Save(result));

        var canvas = HighDepthPng.Blank(8, 2);
        var stroke = new HighDepthPng.PaintStroke(canvas, (0xA113, 0xB225, 0xC337), result.Opacity,
            result.Diameter, erase: false, style: result.CreateStyle());
        stroke.DrawSegment(.5, .5, 7.5, .5);
        Assert.Equal(((ushort)0xA113, (ushort)0xB225, (ushort)0xC337, (ushort)0x1234), stroke.Image.Pixel(0, 0));
        Assert.Equal((ushort)0x1235, stroke.Image.Pixel(1, 0).A);
        Assert.Equal((ushort)1, stroke.Image.Pixel(2, 0).A);
        Assert.Equal((ushort)0xFFFE, stroke.Image.Pixel(3, 0).A);
        Assert.Equal((ushort)0, canvas.Pixel(1, 0).A);
    }

    [Fact]
    public void DefaultPresetResolvesToTheExistingUntexturedBrushAndMaximumTextureFitsTheBudget()
    {
        var decoded = Load(Save(PrecisionBrushPreset.Default));
        Assert.Equal(12, decoded.Diameter);
        Assert.Equal(ushort.MaxValue, decoded.Opacity);
        Assert.Equal(ushort.MaxValue, decoded.Hardness);
        Assert.Null(decoded.Texture);
        Assert.Null(decoded.CreateStyle());
        var opacityOnly = Load(Save(new PrecisionBrushPreset(6, 32767, ushort.MaxValue)));
        Assert.Equal((ushort)32767, opacityOnly.Opacity);
        Assert.Null(opacityOnly.CreateStyle());

        ushort[] max = new ushort[256 * 256];
        for (int i = 0; i < max.Length; i++) max[i] = (ushort)(i ^ 5);
        var maximum = new PrecisionBrushPreset(256, 1, 0, HighDepthPng.PaintTexture.FromExactCoverage(256, 256, max));
        byte[] bytes = Save(maximum);
        Assert.Equal(PrecisionBrushPreset.MaximumEncodedBytes, bytes.Length);
        Assert.Equal(max[^1], Load(bytes).Texture!.Sample(255, 255));
    }

    [Fact]
    public void CorruptTruncatedAndTrailingDataAreRejected()
    {
        var localTexture = HighDepthPng.PaintTexture.FromExactCoverage(1, 1, new ushort[] { 0xABCD });
        byte[] original = Save(new PrecisionBrushPreset(12, 12345, 45678, localTexture));
        for (int len = 0; len < original.Length; len++)
            Assert.Throws<InvalidDataException>(() => Load(original[..len]));

        byte[] corrupted = (byte[])original.Clone();
        corrupted[28] ^= 1;
        Assert.Contains("integrity", Assert.Throws<InvalidDataException>(() => Load(corrupted)).Message);
        Assert.Throws<InvalidDataException>(() => Load(original.Concat(Encoding.UTF8.GetBytes("../texture.png")).ToArray()));

        Assert.Throws<ArgumentOutOfRangeException>(() => new PrecisionBrushPreset(double.NaN, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PrecisionBrushPreset(256.1, 1, 1));
        Assert.Throws<ArgumentException>(() => HighDepthPng.PaintTexture.FromExactCoverage(2, 1, new ushort[] { 42 }));
    }

    [Fact]
    public void AValidDigestDoesNotAuthorizeAnUnknownVersionOrOutOfBoundsHeader()
    {
        byte[] valid = Save(PrecisionBrushPreset.Default);
        var magic = Mark(data => data[0] = (byte)'X');
        var unknownVersion = Mark(data => data[8] = 17);
        var unknownFlags = Mark(data => data[9] = 0x80);
        var nonzeroReserved = Mark(data => data[10] = 1);
        var oversizedTexture = Mark(data => { data[9] = 1; WriteU16(data, 24, 257); WriteU16(data, 26, 1); });
        var zeroTexture = Mark(data => data[9] = 1);
        var dimensionWithoutFlag = Mark(data => WriteU16(data, 26, 1));
        var nonFiniteSize = Mark(data => BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(12),
            BitConverter.DoubleToInt64Bits(double.PositiveInfinity)));
        foreach (byte[] rejected in new[] { magic, unknownVersion, unknownFlags, nonzeroReserved,
                     oversizedTexture, zeroTexture, dimensionWithoutFlag, nonFiniteSize })
            Assert.Throws<InvalidDataException>(() => Load(rejected));

        byte[] Mark(Action<byte[]> mutate)
        {
            byte[] changed = (byte[])valid.Clone();
            mutate(changed);
            var hash = SHA256.HashData(changed.AsSpan(0, changed.Length - 32));
            hash.AsSpan().CopyTo(changed.AsSpan(changed.Length - 32));
            return changed;
        }
    }

    private static void WriteU16(byte[] data, int i, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i), value);

    private static byte[] Save(PrecisionBrushPreset preset)
    {
        using var output = new MemoryStream();
        preset.Save(output);
        return output.ToArray();
    }

    private static PrecisionBrushPreset Load(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false);
        return PrecisionBrushPreset.Load(input);
    }

    private sealed class FragmentedStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream input = new(bytes, writable: false);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, Math.Min(count, 3));
        public override int Read(Span<byte> buffer) => input.Read(buffer[..Math.Min(buffer.Length, 3)]);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) input.Dispose();
            base.Dispose(disposing);
        }
    }
}
