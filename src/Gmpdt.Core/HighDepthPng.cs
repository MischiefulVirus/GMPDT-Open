// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PaintClone;

/// <summary>Independent 16-bit PNG pixels. Never routes image data through the editor's 8-bit raster.</summary>
internal sealed partial class HighDepthPng
{
    internal const int MaxPixels = 8_388_608, MaxSide = 32_768;
    private const int MaxFileBytes = 96 * 1024 * 1024;
    private const int MaxChunks = 10_000;
    private const int MaxColorProfileBytes = 4 * 1024 * 1024;

    private static ReadOnlySpan<byte> Signature => new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
    private static readonly uint[] CrcTable = BuildCrcTable();
    private static readonly (int X, int Y, int Dx, int Dy)[] Adam7 =
    {
        (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4),
        (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2),
    };

    private PrecisionTileRaster samples;
    private readonly Dictionary<uint, byte[]> colorChunks;
    private readonly byte colorType;
    private readonly int channels;
    internal int Width { get; private set; }
    internal int Height { get; private set; }
    internal string Channels => colorType switch
    {
        0 => "Grayscale", 2 => "RGB", 4 => "Grayscale + alpha", _ => "RGBA",
    };
    internal bool HasProfile => colorChunks.ContainsKey(0x69434350); // iCCP

    private HighDepthPng(int width, int height, byte colorType, int channels, ushort[] samples,
        Dictionary<uint, byte[]> colorChunks)
        : this(width, height, colorType, channels, PrecisionTileRaster.FromInterleaved(width, height, channels, samples), colorChunks) { }

    private HighDepthPng(int width, int height, byte colorType, int channels, PrecisionTileRaster samples,
        Dictionary<uint, byte[]> colorChunks)
    {
        Width = width;
        Height = height;
        this.colorType = colorType;
        this.channels = channels;
        this.samples = samples;
        this.colorChunks = colorChunks;
    }

    internal (ushort R, ushort G, ushort B, ushort A) Pixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(x));
        Span<ushort> raw = stackalloc ushort[4];
        samples.CopyPixelTo(x, y, raw);
        ushort r = raw[0], g = r, b = r, a = ushort.MaxValue;
        if (colorType is 2 or 6) { g = raw[1]; b = raw[2]; }
        if (colorType is 4 or 6) a = raw[channels - 1];
        else if (colorChunks.TryGetValue(0x74524E53, out var transparent) // tRNS
            && r == BinaryPrimitives.ReadUInt16BigEndian(transparent)
            && (colorType == 0 || (g == BinaryPrimitives.ReadUInt16BigEndian(transparent.AsSpan(2))
                && b == BinaryPrimitives.ReadUInt16BigEndian(transparent.AsSpan(4)))))
            a = 0;
        return (r, g, b, a);
    }

    // Read only IHDR in the ordinary Open router. The bounded decoder performs
    // the full validation once the file has been selected for precision editing.
    internal static bool LooksLikeSixteenBitPng(Stream input)
    {
        Span<byte> header = stackalloc byte[29];
        return input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
            && header[..8].SequenceEqual(Signature)
            && BinaryPrimitives.ReadUInt32BigEndian(header[8..12]) == 13
            && header[12..16].SequenceEqual("IHDR"u8)
            && header[24] == 16;
    }

    internal static HighDepthPng Load(string path)
    {
        using var input = File.OpenRead(path);
        return Read(input);
    }

    internal static HighDepthPng Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanRead || !input.CanSeek)
            throw new ArgumentException("The PNG input must be a readable, seekable stream.", nameof(input));
        if (input.Length - input.Position > MaxFileBytes)
            throw new InvalidDataException("This tool only opens PNG files up to 96 MiB.");

        Span<byte> signature = stackalloc byte[8];
        input.ReadExactly(signature);
        if (!signature.SequenceEqual(Signature)) throw new InvalidDataException("Choose a valid PNG.");

        int width = 0, height = 0, channels = 0, chunks = 0;
        byte colorType = 0;
        bool interlaced = false, sawData = false, finishedData = false, ended = false;
        var metadata = new Dictionary<uint, byte[]>();
        using var compressed = new MemoryStream();
        var scratch = new byte[64 * 1024];
        Span<byte> header = stackalloc byte[8], checksum = stackalloc byte[4];
        while (input.Position < input.Length)
        {
            if (++chunks > MaxChunks) throw new InvalidDataException("The PNG has too many chunks.");
            input.ReadExactly(header);
            uint rawLength = BinaryPrimitives.ReadUInt32BigEndian(header);
            var typeBytes = header[4..];
            uint type = BinaryPrimitives.ReadUInt32BigEndian(typeBytes);
            if (rawLength > input.Length - input.Position - 4 || rawLength > MaxFileBytes)
                throw new InvalidDataException("The PNG contains an invalid chunk size.");
            foreach (byte value in typeBytes)
                if (!(value is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z'))
                    throw new InvalidDataException("The PNG contains an invalid chunk type.");
            int length = (int)rawLength;
            if (width == 0 && type != 0x49484452) throw new InvalidDataException("The PNG is missing its header.");
            if (sawData && type != 0x49444154) finishedData = true;
            if (type is 0x6163544C or 0x6663544C or 0x66644154)
                throw new InvalidDataException("This tool does not open animated PNGs.");

            uint crc = UpdateCrc(uint.MaxValue, typeBytes);
            switch (type)
            {
                case 0x49484452: // IHDR
                {
                    if (width != 0 || length != 13) throw new InvalidDataException("Invalid PNG header.");
                    var data = scratch.AsSpan(0, 13);
                    input.ReadExactly(data);
                    crc = UpdateCrc(crc, data);
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    colorType = data[9];
                    channels = colorType switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
                    if (data[8] != 16 || channels == 0)
                        throw new InvalidDataException("Choose a 16-bit-per-channel grayscale, RGB, grayscale-alpha, or RGBA PNG.");
                    if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide || (long)width * height > MaxPixels)
                        throw new InvalidDataException("The 16-bit tool is limited to 8,388,608 pixels and 32,768 pixels per side.");
                    if (data[10] != 0 || data[11] != 0 || data[12] > 1)
                        throw new InvalidDataException("The PNG uses an unsupported compression, filter, or interlace method.");
                    interlaced = data[12] == 1;
                    break;
                }
                case 0x49444154: // IDAT
                    if (finishedData) throw new InvalidDataException("PNG image chunks must be consecutive.");
                    sawData = true;
                    crc = Transfer(crc, length, compressed);
                    break;
                case 0x49454E44: // IEND
                    if (length != 0 || !sawData) throw new InvalidDataException("Invalid PNG end chunk.");
                    ended = true;
                    break;
                default:
                    if (KnownMetadata(type))
                    {
                        if ((sawData && type != 0x70485973) || metadata.ContainsKey(type) ||
                            !ValidMetadataSize(type, length, colorType, channels))
                            throw new InvalidDataException("Invalid PNG color or resolution metadata.");
                        var data = new byte[length];
                        input.ReadExactly(data);
                        crc = UpdateCrc(crc, data);
                        metadata.Add(type, data);
                    }
                    else
                    {
                        if (type != 0x504C5445 && (typeBytes[0] & 32) == 0) // suggested PLTE is not used by 16-bit RGB
                            throw new InvalidDataException("The PNG contains an unsupported required chunk.");
                        crc = Transfer(crc, length, null);
                    }
                    break;
            }

            input.ReadExactly(checksum);
            if (BinaryPrimitives.ReadUInt32BigEndian(checksum) != ~crc)
                throw new InvalidDataException("The PNG contains a damaged chunk.");
            if (ended) break;
        }

        if (!ended || input.Position != input.Length || compressed.Length == 0)
            throw new InvalidDataException("The PNG has missing or extra image data.");

        // Header pixel count and all chunk lengths have been validated before decompression.
        var pixels = PrecisionTileRaster.Blank(width, height, channels).Edit();
        compressed.Position = 0;
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        if (interlaced)
        {
            foreach (var pass in Adam7)
                DecodePass(zlib, pixels, width, height, channels, pass.X, pass.Y, pass.Dx, pass.Dy);
        }
        else DecodePass(zlib, pixels, width, height, channels, 0, 0, 1, 1);
        if (zlib.ReadByte() != -1) throw new InvalidDataException("The PNG inflated beyond its declared dimensions.");
        return new HighDepthPng(width, height, colorType, channels, pixels.Freeze(), metadata);

        uint Transfer(uint crc, int remaining, Stream? destination)
        {
            while (remaining > 0)
            {
                var buffer = scratch.AsSpan(0, Math.Min(remaining, scratch.Length));
                input.ReadExactly(buffer);
                crc = UpdateCrc(crc, buffer);
                destination?.Write(buffer);
                remaining -= buffer.Length;
            }
            return crc;
        }
    }

    private static void DecodePass(Stream inflated, PrecisionTileRaster.Editor pixels, int width, int height, int channels,
        int startX, int startY, int deltaX, int deltaY)
    {
        if (width <= startX || height <= startY) return;
        int passWidth = (width - startX + deltaX - 1) / deltaX;
        int bytesPerPixel = channels * 2, stride = passWidth * bytesPerPixel;
        byte[] prior = new byte[stride], row = new byte[stride];

        for (int y = startY; y < height; y += deltaY)
        {
            int filter = inflated.ReadByte();
            if (filter is < 0 or > 4) throw new InvalidDataException("The PNG has a missing or invalid scanline.");
            inflated.ReadExactly(row);
            if (filter != 0)
            {
                for (int j = 0; j < stride; j++)
                {
                    int a = j < bytesPerPixel ? 0 : row[j - bytesPerPixel];
                    int b = prior[j];
                    int c = j < bytesPerPixel ? 0 : prior[j - bytesPerPixel];
                    row[j] = unchecked((byte)(row[j] + (filter switch
                    {
                        1 => a, 2 => b, 3 => (a + b) >> 1, _ => Paeth(a, b, c),
                    })));
                }
            }
            for (int i = 0, x = startX; i < stride; i += bytesPerPixel, x += deltaX)
                for (int k = 0; k < channels; k++)
                    pixels.Set(x, y, k, BinaryPrimitives.ReadUInt16BigEndian(row.AsSpan(i + 2 * k)));
            (prior, row) = (row, prior);
        }
    }

    internal static HighDepthPng Blank(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide || (long)width * height > MaxPixels)
            throw new ArgumentException("The precision canvas dimensions exceed the supported bounds.");
        return new HighDepthPng(width, height, 6, 4, PrecisionTileRaster.Blank(width, height, 4), new());
    }

    internal HighDepthPng BlankLayer()
    {
        var metadata = CloneMetadata();
        metadata.Remove(0x74524E53);
        metadata.Remove(0x73424954);
        return new HighDepthPng(Width, Height, IsGrayscale ? (byte)4 : (byte)6, IsGrayscale ? 2 : 4,
            PrecisionTileRaster.Blank(Width, Height, IsGrayscale ? 2 : 4), metadata);
    }

    internal HighDepthPng Snapshot() => new(Width, Height, colorType, channels,
        samples, CloneMetadata());

    internal long CountNewTileBytes(HashSet<object> seen) => samples.CountNewTileBytes(seen);
    internal int SharedTileCount(HighDepthPng other) => samples.SharedTileCount(other.samples);

    private Dictionary<uint, byte[]> CloneMetadata()
    {
        var copy = new Dictionary<uint, byte[]>(colorChunks.Count);
        foreach (var pair in colorChunks) copy.Add(pair.Key, (byte[])pair.Value.Clone());
        return copy;
    }

    /// <summary>Returns an independent image; remaps unpremultiplied stored samples, not the preview.</summary>
    internal HighDepthPng WithLevels(ushort black, ushort white, double gamma, Func<int, int, ushort>? selection = null)
    {
        if (black >= white || !double.IsFinite(gamma) || gamma < 0.1 || gamma > 10)
            throw new ArgumentException("Levels require black below white and a gamma from 0.1 to 10.");
        if (black == 0 && white == ushort.MaxValue && gamma == 1) return selection == null ? Snapshot() : this;
        var selected = selection == null ? null : CaptureEffectCoverage(selection);
        if (selection != null && selected == null) return this;

        var lookup = new ushort[ushort.MaxValue + 1];
        int span = white - black;
        for (int i = black + 1; i < white; i++)
            lookup[i] = (ushort)Math.Round(ushort.MaxValue * Math.Pow((double)(i - black) / span, 1 / gamma),
                MidpointRounding.AwayFromZero);
        lookup.AsSpan(white).Fill(ushort.MaxValue);
        if (selected != null)
            return ApplyEffectCoverage(selected, (x, y) =>
            {
                var p = Pixel(x, y);
                return (lookup[p.R], lookup[p.G], lookup[p.B], p.A);
            }, blendAlpha: false);

        var metadata = CloneMetadata();
        // Resolve keyed transparency against the original colors. The tone curve can merge
        // previously distinct colors, so retaining or remapping the key would misclassify them.
        bool keyed = metadata.Remove(0x74524E53);
        metadata.Remove(0x73424954); // sBIT does not describe the new samples.
        if (metadata.TryGetValue(0x624B4744, out var background)) // bKGD
            for (int i = 0; i + 1 < background.Length; i += 2)
                BinaryPrimitives.WriteUInt16BigEndian(background.AsSpan(i), lookup[BinaryPrimitives.ReadUInt16BigEndian(background.AsSpan(i))]);

        int colors = colorType is 0 or 4 ? 1 : 3;
        int outputChannels = channels + (keyed ? 1 : 0);
        byte outputType = keyed ? (byte)(colors == 1 ? 4 : 6) : colorType;
        var result = new ushort[Width * Height * outputChannels];
        Span<ushort> raw = stackalloc ushort[4];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int dst = (y * Width + x) * outputChannels;
                samples.CopyPixelTo(x, y, raw);
                for (int k = 0; k < colors; k++) result[dst + k] = lookup[raw[k]];
                if (outputChannels > colors)
                    result[dst + colors] = keyed ? Pixel(x, y).A : raw[colors];
            }
        return new HighDepthPng(Width, Height, outputType, outputChannels, result, metadata);
    }

    internal void Mirror(bool horizontal)
    {
        var edits = samples.Edit();
        Span<ushort> raw = stackalloc ushort[4];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                samples.CopyPixelTo(horizontal ? Width - x - 1 : x, horizontal ? y : Height - y - 1, raw);
                for (int c = 0; c < channels; c++) edits.Set(x, y, c, raw[c]);
            }
        samples = edits.Freeze();
    }

    internal void RotateClockwise()
    {
        var rotated = PrecisionTileRaster.Blank(Height, Width, channels).Edit();
        Span<ushort> raw = stackalloc ushort[4];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                samples.CopyPixelTo(x, y, raw);
                for (int c = 0; c < channels; c++) rotated.Set(Height - y - 1, x, c, raw[c]);
            }
        samples = rotated.Freeze();
        (Width, Height) = (Height, Width);
        if (colorChunks.TryGetValue(0x70485973, out var resolution)) // pHYs
            for (int i = 0; i < 4; i++)
                (resolution[i], resolution[i + 4]) = (resolution[i + 4], resolution[i]);
    }

    internal void SaveNewFile(string path)
    {
        var destination = Path.GetFullPath(path);
        var staged = Path.Combine(Path.GetDirectoryName(destination)!, ".gmpdt-png16-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                Write(output);
            }
            File.Move(staged, destination, overwrite: false);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal void Write(Stream output)
    {
        output.Write(Signature);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], Height);
        header[8] = 16;
        header[9] = colorType;
        WriteChunk(output, "IHDR"u8, header);

        Span<byte> typeBytes = stackalloc byte[4];
        foreach (var pair in colorChunks)
        {
            BinaryPrimitives.WriteUInt32BigEndian(typeBytes, pair.Key);
            WriteChunk(output, typeBytes, pair.Value);
        }

        using (var idat = new IdatOutput(output))
        {
            using (var zlib = new ZLibStream(idat, CompressionLevel.Fastest, leaveOpen: true))
            {
                // The Sub filter retains the exact bytes while compressing smooth gradients well.
                var row = new byte[Width * channels * 2 + 1];
                row[0] = 1;
                Span<ushort> raw = stackalloc ushort[4], left = stackalloc ushort[4];
                for (int y = 0; y < Height; y++)
                {
                    left.Clear();
                    for (int x = 0, b = 1; x < Width; x++)
                    {
                        samples.CopyPixelTo(x, y, raw);
                        for (int k = 0; k < channels; k++, b += 2)
                        {
                            ushort v = raw[k], l = left[k];
                            row[b] = unchecked((byte)((v >> 8) - (l >> 8)));
                            row[b + 1] = unchecked((byte)(v - l));
                            left[k] = v;
                        }
                    }
                    zlib.Write(row);
                }
            }
        }
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private sealed class IdatOutput(Stream destination) : Stream
    {
        private readonly byte[] pending = new byte[64 * 1024];
        private int count;

        public override void Write(byte[] buffer, int offset, int length) => Write(buffer.AsSpan(offset, length));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            while (!buffer.IsEmpty)
            {
                int take = Math.Min(buffer.Length, pending.Length - count);
                buffer[..take].CopyTo(pending.AsSpan(count));
                count += take;
                buffer = buffer[take..];
                if (count == pending.Length) Flush();
            }
        }

        public override void Flush()
        {
            if (count == 0) return;
            WriteChunk(destination, "IDAT"u8, pending.AsSpan(0, count));
            count = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Flush();
            base.Dispose(disposing);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int length) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static bool KnownMetadata(uint type) => type is 0x69434350 or 0x73524742 or 0x67414D41 or 0x6348524D
        or 0x70485973 or 0x73424954 or 0x74524E53 or 0x624B4744 or 0x63494350 or 0x6D444356 or 0x634C4C49;

    private static bool ValidMetadataSize(uint type, int length, byte colorType, int channels) => type switch
    {
        0x69434350 => length is >= 4 and <= MaxColorProfileBytes, // iCCP
        0x73524742 => length == 1,                               // sRGB
        0x67414D41 => length == 4,                               // gAMA
        0x6348524D => length == 32,                              // cHRM
        0x70485973 => length == 9,                               // pHYs
        0x73424954 => length == channels,                        // sBIT
        0x74524E53 => colorType == 0 ? length == 2 : colorType == 2 && length == 6, // tRNS
        0x624B4744 => length == (colorType is 0 or 4 ? 2 : 6),   // bKGD
        0x63494350 => length == 4,                               // cICP
        0x6D444356 => length == 24,                              // mDCV
        0x634C4C49 => length == 8,                               // cLLI
        _ => false,
    };

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int da = Math.Abs(p - a), db = Math.Abs(p - b), dc = Math.Abs(p - c);
        return da <= db && da <= dc ? a : db <= dc ? b : c;
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        output.Write(type);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~UpdateCrc(UpdateCrc(uint.MaxValue, type), data));
        output.Write(word);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes) crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) == 0 ? crc >> 1 : 0xedb88320u ^ (crc >> 1);
            table[i] = crc;
        }
        return table;
    }
}
