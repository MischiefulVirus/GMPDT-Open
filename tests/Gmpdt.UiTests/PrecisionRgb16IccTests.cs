// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionRgb16IccTests
{
    private static readonly byte[] Profile = Convert.FromBase64String(
        // Original synthetic linear-light relative RGB v4 matrix profile.
        // Created with the Little CMS public API: D65/sRGB primaries and gamma 1.
        "AAACOGxjbXMEQAAAbW50clJHQiBYWVogB+oADAAJAAUAAAAOYWNzcEFQUEwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAPbWAAEA" +
        "AAAA0y1sY21zAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAALZGVzYwAAAQgAAAA0Y3BydAAA" +
        "ATwAAABMd3RwdAAAAYgAAAAUY2hhZAAAAZwAAAAsclhZWgAAAcgAAAAUYlhZWgAAAdwAAAAUZ1hZWgAAAfAAAAAUclRSQwAAAgQA" +
        "AAAQZ1RSQwAAAgQAAAAQYlRSQwAAAgQAAAAQY2hybQAAAhQAAAAkbWx1YwAAAAAAAAABAAAADGVuVVMAAAAYAAAAHABSAEcAQgAg" +
        "AGIAdQBpAGwAdAAtAGkAbm1sdWMAAAAAAAAAAQAAAAxlblVTAAAAMAAAABwATgBvACAAYwBvAHAAeQByAGkAZwBoAHQALAAgAHUA" +
        "cwBlACAAZgByAGUAZQBsAHlYWVogAAAAAAAA9tYAAQAAAADTLXNmMzIAAAAAAAEMQgAABd7///MlAAAHkwAA/ZD///uh///9ogAA" +
        "A9wAAMBuWFlaIAAAAAAAAG+gAAA49QAAA5BYWVogAAAAAAAAJJ8AAA+EAAC2w1hZWiAAAAAAAABilwAAt4cAABjZcGFyYQAAAAAA" +
        "AAAAAAEAAGNocm0AAAAAAAMAAAAAo9cAAFR7AABMzQAAmZoAACZmAAAPXA==");
    private static readonly ushort[] Rgb = { 16400,17001,17009, 16401,17001,17009, 24578,49261,538, 1,2,5 };
    private static readonly ushort[] A = { 0, 65535, 45816, 1 };
    internal static void RequireLittleCms()
    {
        string? name = OperatingSystem.IsWindows() ? "lcms2.dll"
            : OperatingSystem.IsLinux() ? "liblcms2.so.2" : null;
        IntPtr handle = IntPtr.Zero;
        bool available = name != null && NativeLibrary.TryLoad(name, typeof(Rgb16Icc).Assembly,
            DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories, out handle);
        if (available)
        {
            NativeLibrary.Free(handle);
            return;
        }
        const string message = "Native RGB16 ICC verification requires Little CMS 2.";
        Assert.False(Environment.GetEnvironmentVariable("GMPDT_REQUIRE_NATIVE_RGB16_ICC") == "1", message);
        Assert.Skip(message);
    }

    [Fact]
    public void ColorAndAlpha()
    {
        RequireLittleCms();
        var image = Source();
        var result = image.ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken);
        Equal(16400, image.Pixel(0,0).R);
        True(image.HasProfile && !image.SupportsLinearSrgb && !result.HasProfile && result.SupportsLinearSrgb);
        for (int i = 0; i < A.Length; i++)
        {
            var p = result.Pixel(i,0);
            NearSrgb(Rgb[i*3], p.R); NearSrgb(Rgb[i*3+1], p.G); NearSrgb(Rgb[i*3+2], p.B);
            Equal(A[i], p.A);
        }
        True(result.Pixel(0,0).R != result.Pixel(1,0).R && result.Pixel(0,0).R % 257 != 0);
        // Output gets sRGB, removes iCCP, gAMA, cHRM and sBIT; physical metadata remains.
        using var data = new MemoryStream();
        result.Write(data);
        var tags = data.ToArray();
        True(Contains(tags, "sRGB"u8) && Contains(tags, "pHYs"u8) && Contains(tags, "bKGD"u8));
        True(!Contains(tags, "iCCP"u8) && !Contains(tags, "gAMA"u8) && !Contains(tags, "cHRM"u8) && !Contains(tags, "sBIT"u8));
        data.Position = 0;
        var loaded = HighDepthPng.Read(data);
        True(result.Pixel(0,0) == loaded.Pixel(0,0));
        var background = Chunk(tags, "bKGD"u8);
        NearSrgb(Rgb[0], BinaryPrimitives.ReadUInt16BigEndian(background));
        NearSrgb(Rgb[1], BinaryPrimitives.ReadUInt16BigEndian(background.AsSpan(2)));
        NearSrgb(Rgb[2], BinaryPrimitives.ReadUInt16BigEndian(background.AsSpan(4)));
    }

    [Fact]
    public void ColorKey()
    {
        RequireLittleCms();
        var result = Source(rgba:false, key:true).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken);
        True(result.Channels == "RGBA");
        Equal(0, result.Pixel(0,0).A);
        Equal(65535, result.Pixel(1,0).A);
        NearSrgb(Rgb[0], result.Pixel(0,0).R);
        var opaque = Source(rgba:false).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken);
        True(opaque.Channels == "RGB" && opaque.Pixel(0,0).A == ushort.MaxValue);
    }

    [Fact]
    public void LayeredRoundTrip()
    {
        RequireLittleCms();
        var first = Source();
        var second = Source(rgba:false, key:true);
        var document = new HighDepthProject(first, "Base").Add(second, "Hidden").SetClipping(1, true);
        var layer = document[1];
        document = document.Update(1, layer with { Visible = false, Opacity = 34567, Mode = HighDepthProject.Blend.Screen });
        var edits = PrecisionTileRaster.Blank(4, 1, 1).Edit();
        edits.Set(1, 0, 0, 32817);
        document = document.UpdateMask(1, edits.Freeze(), enabled:false);
        var result = document.ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken);
        True(document[1].Image.HasProfile && !result[1].Image.HasProfile && result.CanUseLinearLight && !result.LinearLight);
        True(ReferenceEquals(document[1].Mask, result[1].Mask));
        using var stream = new MemoryStream();
        result.Write(stream);
        stream.Position = 0;
        var copy = HighDepthProject.Read(stream);
        True(copy.Count == 2 && copy[1].Name == "Hidden" && copy[1].Clipped && !copy[1].Visible &&
            !copy[1].MaskEnabled && copy[1].Mode == HighDepthProject.Blend.Screen);
        Equal(34567, copy[1].Opacity);
        Equal(32817, copy[1].Mask!.Get(1, 0, 0));
        True(result[1].Image.Pixel(0,0) == copy[1].Image.Pixel(0,0));
    }

    [Fact]
    public void Unsupported()
    {
        Throws<InvalidOperationException>(() => HighDepthPng.Blank(4, 4).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        Throws<InvalidOperationException>(() => Source(gray:true).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        Throws<InvalidOperationException>(() => Source(extra:("cICP", new byte[] {9,16,0,1})).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        Throws<InvalidOperationException>(() => Source(extra:("cLLI", new byte[8])).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        Throws<InvalidDataException>(() => Source(extra:("sRGB", new byte[] {0})).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Malformed()
    {
        byte[] mutated = (byte[])Profile.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(mutated, 4 * 1024 * 1024 + 1);
        Throws<InvalidDataException>(() => Source(profile:mutated).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        "CMYK"u8.CopyTo(mutated.AsSpan(16));
        BinaryPrimitives.WriteUInt32BigEndian(mutated, (uint)mutated.Length);
        Throws<InvalidDataException>(() => Source(profile:mutated).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        mutated = (byte[])Profile.Clone();
        "link"u8.CopyTo(mutated.AsSpan(12));
        Throws<InvalidDataException>(() => Source(profile:mutated).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        mutated = (byte[])Profile.Clone();
        "cicp"u8.CopyTo(mutated.AsSpan(132));
        Throws<InvalidDataException>(() => Source(profile:mutated).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        mutated = (byte[])Profile.Clone();
        int redCurve = TagOffset(mutated, "rTRC"u8);
        "curv"u8.CopyTo(mutated.AsSpan(redCurve));
        BinaryPrimitives.WriteUInt32BigEndian(mutated.AsSpan(redCurve + 8), 65537);
        Throws<InvalidDataException>(() => Source(profile:mutated).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        mutated = (byte[])Profile.Clone();
        int matrixOffset = TagOffset(mutated, "rXYZ"u8);
        "text"u8.CopyTo(mutated.AsSpan(matrixOffset));
        Throws<InvalidDataException>(() => Source(profile:mutated).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        Throws<InvalidDataException>(() => Source(truncate:2).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
        Throws<InvalidDataException>(() => Source(profile:Profile.Append((byte)1).ToArray()).ConvertEmbeddedRgbIccToSrgb(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Cancel()
    {
        var original = Source();
        CancellationTokenSource cts = new();
        cts.Cancel();
        Throws<OperationCanceledException>(() => original.ConvertEmbeddedRgbIccToSrgb(cts.Token));
        using var mid = new CancellationTokenSource();
        Throws<OperationCanceledException>(() => original.ConvertRgb16RowsToSrgb((source, destination) =>
        { source.CopyTo(destination); mid.Cancel(); }, mid.Token));
        True(original.HasProfile && original.Pixel(0,0).R == 16400);
    }

    private static int TagOffset(ReadOnlySpan<byte> profile, ReadOnlySpan<byte> signature)
    {
        int count = BinaryPrimitives.ReadInt32BigEndian(profile[128..]);
        for (int i = 0; i < count; i++)
        {
            var entry = profile[(132 + i * 12)..];
            if (entry[..4].SequenceEqual(signature)) return BinaryPrimitives.ReadInt32BigEndian(entry[4..]);
        }
        throw new InvalidOperationException("ICC tag not found in test fixture.");
    }

    internal static HighDepthPng Source(bool rgba = true, bool key = false, bool gray = false, byte[]? profile = null,
        int truncate = 0, (string Type, byte[] Data)? extra = null)
    {
        using var stream = new MemoryStream();
        stream.Write(new byte[] {137,80,78,71,13,10,26,10});
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, 4);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 1);
        header[8] = 16;
        header[9] = gray ? (byte)0 : rgba ? (byte)6 : (byte)2;
        WriteChunk(stream, "IHDR"u8, header);
        var profileData = Compress(profile ?? Profile);
        using var packed = new MemoryStream();
        packed.Write("GMPDT linear RGB"u8);
        packed.WriteByte(0); packed.WriteByte(0);
        packed.Write(profileData.AsSpan(0, profileData.Length - truncate));
        WriteChunk(stream, "iCCP"u8, packed.ToArray());
        var gamma = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(gamma, 100000);
        WriteChunk(stream, "gAMA"u8, gamma);
        WriteChunk(stream, "cHRM"u8, new byte[32]);
        WriteChunk(stream, "pHYs"u8, new byte[9]);
        int channels = gray ? 1 : rgba ? 4 : 3;
        WriteChunk(stream, "sBIT"u8, Enumerable.Repeat((byte)16, channels).ToArray());
        var bkg = new byte[gray ? 2 : 6];
        for (int i = 0; i < bkg.Length / 2; i++) BinaryPrimitives.WriteUInt16BigEndian(bkg.AsSpan(i*2), Rgb[i]);
        WriteChunk(stream, "bKGD"u8, bkg);
        if (key) WriteChunk(stream, "tRNS"u8, bkg);
        if (extra is { } add) WriteChunk(stream, System.Text.Encoding.ASCII.GetBytes(add.Type), add.Data);
        var samples = new byte[4 * channels * 2 + 1];
        for (int x = 0; x < 4; x++)
        for (int c = 0; c < channels; c++)
            BinaryPrimitives.WriteUInt16BigEndian(samples.AsSpan(1 + 2 * (x * channels + c)), c == 3 ? A[x] : Rgb[x * 3 + c]);
        WriteChunk(stream, "IDAT"u8, Compress(samples));
        WriteChunk(stream, "IEND"u8, ReadOnlySpan<byte>.Empty);
        stream.Position = 0;
        return HighDepthPng.Read(stream);
    }

    private static byte[] Compress(ReadOnlySpan<byte> bytes)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen:true))
            zip.Write(bytes);
        return stream.ToArray();
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        stream.Write(length);
        stream.Write(type); stream.Write(data);
        uint crc = 0xffffffff;
        foreach (byte value in type) Accumulate(value);
        foreach (byte value in data) Accumulate(value);
        BinaryPrimitives.WriteUInt32BigEndian(length, ~crc);
        stream.Write(length);
        void Accumulate(byte value)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
    }

    private static byte[] Chunk(ReadOnlySpan<byte> file, ReadOnlySpan<byte> type)
    {
        for (int offset = 8; offset < file.Length;)
        {
            int n = BinaryPrimitives.ReadInt32BigEndian(file[offset..]);
            if (file.Slice(offset+4,4).SequenceEqual(type)) return file.Slice(offset+8,n).ToArray();
            offset += n + 12;
        }
        throw new InvalidOperationException("Chunk not found.");
    }

    private static bool Contains(ReadOnlySpan<byte> file, ReadOnlySpan<byte> type)
    {
        try { _ = Chunk(file,type); return true; } catch (InvalidOperationException) { return false; }
    }
    private static void NearSrgb(ushort source, ushort actual)
    {
        double v = source / 65535d;
        int expected = (int)Math.Round(65535 * (v <= .0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - .055));
        if (Math.Abs(actual - expected) > 5) throw new Exception($"sRGB: expected {expected}, observed {actual}");
    }
    private static void Equal(int expected, int value)
    {
        Assert.Equal(expected, value);
    }
    private static void True(bool value)
    {
        Assert.True(value);
    }
    private static void Throws<T>(Action action) where T : Exception
    {
        Assert.Throws<T>(action);
    }
}
