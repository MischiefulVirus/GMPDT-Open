// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PaintClone;

// Original, read-only sampled-tip decoder. ABR descriptors describe Photoshop-specific
// brushes, not necessarily one preset per mask. Never present these masks as whole presets.
internal static class AbrBrushImport
{
    internal sealed record Pack(List<BrushPreset> Tips, int SkippedLegacyRecords);
    internal const int MaxFileBytes = 64 * 1024 * 1024;
    private const int MaxSampleSide = 4096, MaxDecodedPixels = 32 * 1024 * 1024;
    private static readonly UnicodeEncoding BigEndianText = new(true, false, true);

    internal static Pack Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("Choose an ABR file stored on this computer.");
        using var stream = File.OpenRead(path);
        if (stream.Length is < 4 or > MaxFileBytes)
            throw new InvalidDataException("ABR files must be between 4 bytes and 64 MiB.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() >= 0) throw new InvalidDataException("The ABR file changed during import.");
        return Decode(bytes, Path.GetFileNameWithoutExtension(path));
    }

    internal static Pack Decode(ReadOnlySpan<byte> bytes, string stem)
    {
        if (bytes.Length > MaxFileBytes) throw new InvalidDataException("ABR file exceeds 64 MiB.");
        var data = new Slice(bytes);
        int version = data.U16(), variant = data.U16(), budget = MaxDecodedPixels;
        var pack = new Pack(new List<BrushPreset>(), 0);
        string basename = ValidName(stem, "Brush", 64);
        if (version is 1 or 2)
        {
            if (variant > 1024) throw new InvalidDataException("Too many ABR brush records.");
            int skipped = 0;
            for (int i = 0; i < variant; i++)
            {
                int type = data.U16();
                var record = new Slice(data.Block());
                if (type != 2) { skipped++; continue; }
                record.Take(4);
                int spacing = record.U16();
                string fallback = $"{basename} tip {i + 1}";
                string name = fallback;
                if (version == 2)
                {
                    int chars = record.Length();
                    if (chars > 4096) throw new InvalidDataException("ABR brush name is too long.");
                    name = ValidName(BigEndianText.GetString(record.Take(chars * 2)).TrimEnd('\0'), fallback);
                }
                record.Take(9); // anti-alias flag and legacy short bounds
                ReadMask(ref record, name, spacing, pack.Tips, ref budget);
            }
            pack = pack with { SkippedLegacyRecords = skipped };
        }
        else if (version is 6 or 10 && variant is 1 or 2)
        {
            int sections = 0;
            while (data.Remaining != 0)
            {
                if (++sections > 4096 || !data.Take(4).SequenceEqual("8BIM"u8))
                    throw new InvalidDataException("Invalid ABR resource section.");
                bool samples = data.Take(4).SequenceEqual("samp"u8);
                var body = data.Block();
                if (samples)
                {
                    var section = new Slice(body);
                    while (section.Remaining != 0)
                    {
                        var payload = section.Block();
                        var entry = new Slice(payload);
                        int idBytes = entry.U8();
                        entry.Take(idBytes + (variant == 1 ? 10 : 264));
                        ReadMask(ref entry, $"{basename} tip {pack.Tips.Count + 1}", 0, pack.Tips, ref budget);
                        section.Padding(payload.Length);
                    }
                }
                data.Padding(body.Length);
            }
        }
        else throw new InvalidDataException($"Unsupported ABR version {version}.{variant}. Use sampled tips from ABR 1, 2, 6.1/6.2 or 10.1/10.2.");
        if (pack.Tips.Count == 0)
            throw new InvalidDataException("This ABR contains no sampled bitmap tips. Computed and descriptor-only Photoshop brushes aren't imported.");
        return pack;
    }

    private static string ValidName(string value, string fallback, int max = CustomBrushLibrary.MaxNameLength)
    {
        string clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length == 0) clean = fallback;
        if (clean.Length <= max) return clean;
        int cut = char.IsHighSurrogate(clean[max - 1]) ? max - 1 : max;
        return clean[..cut];
    }

    private static void ReadMask(ref Slice record, string name, int spacing, List<BrushPreset> tips, ref int budget)
    {
        if (tips.Count >= BrushCatalog.MaximumPresets) throw new InvalidDataException("An ABR import can contain up to 128 sampled tips.");
        int top = record.I32(), left = record.I32();
        long height = (long)record.I32() - top, width = (long)record.I32() - left;
        if (width is < 1 or > MaxSampleSide || height is < 1 or > MaxSampleSide || width * height > budget)
            throw new InvalidDataException("ABR tip exceeds 4096 px per side or the 32-megapixel limit for this import.");
        int w = (int)width, h = (int)height;
        budget -= w * h;
        int depth = record.U16(), mode = record.U8();
        if (depth is not (8 or 16) || mode is not (0 or 1))
            throw new InvalidDataException("Only 8- or 16-bit grayscale ABR tips with raw or PackBits rows are supported.");

        int max = Math.Max(w, h), side = Math.Min(CustomBrushLibrary.MaxTipSide, max);
        int dw = Math.Max(1, (w * side + max / 2) / max), dh = Math.Max(1, (h * side + max / 2) / max);
        int ox = (side - dw) / 2, oy = (side - dh) / 2;
        int rowBytes = w * (depth / 8), peak = 0;
        var sums = new long[side * side];
        var counts = new int[sums.Length];
        var lengths = mode == 1 ? record.Take(2 * h) : default;
        var line = mode == 1 ? new byte[rowBytes] : null;
        for (int y = 0; y < h; y++)
        {
            ReadOnlySpan<byte> row;
            if (mode == 0) row = record.Take(rowBytes);
            else
            {
                int encoded = BinaryPrimitives.ReadUInt16BigEndian(lengths.Slice(y * 2, 2));
                UnpackRow(record.Take(encoded), line);
                row = line;
            }
            int start = (oy + y * dh / h) * side + ox;
            for (int x = 0; x < w; x++)
            {
                int sample = depth == 8 ? row[x] : BinaryPrimitives.ReadUInt16BigEndian(row.Slice(x * 2, 2));
                int dest = start + x * dw / w;
                sums[dest] += sample;
                counts[dest]++;
                peak = Math.Max(peak, sample);
            }
        }
        // Sixteen-bit Photoshop masks may use either the 0..32768 or full 0..65535 range.
        int range = depth == 8 ? 255 : peak <= 32768 ? 32768 : 65535;
        var tip = new byte[sums.Length];
        for (int i = 0; i < tip.Length; i++)
        {
            if (counts[i] == 0) continue;
            long divisor = (long)counts[i] * range;
            tip[i] = (byte)((sums[i] * 255 + divisor / 2) / divisor);
        }
        // The engine maps the tip rectangle onto a square. Pad, rather than stretching,
        // a non-square source. Large masks are averaged to the native 256-pixel grid.
        tips.Add(new BrushPreset(name, TipWidth: side, TipHeight: side, Tip: tip,
            DefaultSize: Math.Min(max, 500), DefaultHardness: 100, DefaultSpacing: Math.Min(400, spacing)));
    }

    private static void UnpackRow(ReadOnlySpan<byte> encoded, Span<byte> output)
    {
        int src = 0, dst = 0;
        while (src < encoded.Length)
        {
            int control = unchecked((sbyte)encoded[src++]);
            if (control == -128) continue;
            int count = control < 0 ? 1 - control : control + 1;
            if (count > output.Length - dst || (control < 0 ? 1 : count) > encoded.Length - src)
                throw new InvalidDataException("Invalid ABR PackBits row.");
            if (control < 0) output.Slice(dst, count).Fill(encoded[src++]);
            else { encoded.Slice(src, count).CopyTo(output[dst..]); src += count; }
            dst += count;
        }
        if (dst != output.Length) throw new InvalidDataException("Incomplete ABR PackBits row.");
    }

    private ref struct Slice
    {
        private ReadOnlySpan<byte> bytes;
        internal Slice(ReadOnlySpan<byte> value) { bytes = value; }
        internal int Remaining => bytes.Length;
        internal ReadOnlySpan<byte> Take(int n)
        {
            if ((uint)n > (uint)bytes.Length) throw new InvalidDataException("Truncated or invalid ABR data.");
            var value = bytes[..n]; bytes = bytes[n..]; return value;
        }
        internal int U8() => Take(1)[0];
        internal int U16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        internal int I32() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
        internal int Length()
        {
            int n = I32();
            if (n < 0) throw new InvalidDataException("ABR record is too large.");
            return n;
        }
        internal ReadOnlySpan<byte> Block() { int n = Length(); return Take(n); }
        internal void Padding(int length) { if (Remaining != 0) Take((-length) & 3); }
    }
}
