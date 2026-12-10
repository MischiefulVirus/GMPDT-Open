// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace PaintClone;

// Only three printable strings survive import. Do not retain APP1 bytes, IFD1
// previews, GPS/Interop pointers, serials, user comments, orientation or MakerNotes.
internal sealed class JpegCameraDetails
{
    private const int HeaderBudget = 2 * 1024 * 1024, MaxChars = 96;
    internal string? Make { get; }
    internal string? Model { get; }
    internal string? Lens { get; }
    private JpegCameraDetails(string? make, string? model, string? lens) => (Make, Model, Lens) = (make, model, lens);

    internal static JpegCameraDetails? Read(Stream input)
    {
        if (!input.CanSeek || input.ReadByte() != 255 || input.ReadByte() != 216) return null;
        JpegCameraDetails? details = null;
        bool found = false;
        Span<byte> length = stackalloc byte[2];
        Span<byte> name = stackalloc byte[6];
        for (int n = 0; n < 512 && input.Position < HeaderBudget; ++n)
        {
            if (input.ReadByte() != 255) return null;
            int marker;
            do { marker = input.ReadByte(); } while (marker == 255 && input.Position < HeaderBudget);
            if (marker is 0xda or 0xd9) return details;
            if (marker is < 2 or 255 || marker is >= 0xd0 and <= 0xd8) return null;
            if (input.ReadAtLeast(length, 2, false) != 2) return null;
            int size = BinaryPrimitives.ReadUInt16BigEndian(length) - 2;
            long end = input.Position + size;
            if (size < 0 || end > input.Length || end > HeaderBudget) return null;
            if (marker == 0xe1 && size >= 6)
            {
                input.ReadExactly(name);
                if (name.SequenceEqual("Exif\0\0"u8))
                {
                    if (found) return null; // Do not choose between conflicting EXIF records.
                    found = true;
                    var tiff = new byte[size - 6]; // A JPEG segment is strictly below 64 KiB.
                    input.ReadExactly(tiff);
                    details = Parse(tiff);
                }
            }
            input.Position = end;
        }
        return null;
    }

    private static JpegCameraDetails? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8) return null;
        bool le = data[..2].SequenceEqual("II"u8);
        if ((!le && !data[..2].SequenceEqual("MM"u8)) || U16(data[2..], le) != 42) return null;
        uint first = U32(data[4..], le), exif = 0;
        string? make = null, model = null, lens = null;
        if (!ReadDirectory(data, first, le, false, ref make, ref model, ref lens, ref exif)) return null;
        if (exif != 0 && (exif == first || !ReadDirectory(data, exif, le, true, ref make, ref model, ref lens, ref exif))) return null;
        return make == null && model == null && lens == null ? null : new(make, model, lens);
    }

    private static bool ReadDirectory(ReadOnlySpan<byte> data, uint start, bool le, bool camera,
        ref string? make, ref string? model, ref string? lens, ref uint exif)
    {
        if (start < 8 || start > data.Length - 2) return false;
        int pos = (int)start, count = U16(data[pos..], le);
        if (count > 256 || data.Length - pos < 2 + 12 * count + 4) return false;
        int seen = 0;
        for (int i = 0; i < count; i++)
        {
            var entry = data.Slice(pos + 2 + i * 12, 12);
            int tag = U16(entry, le);
            int field = camera ? (tag == 0xa434 ? 4 : 0) :
                tag switch { 0x010f => 1, 0x0110 => 2, 0x8769 => 8, _ => 0 };
            if (field == 0) continue;
            if ((seen & field) != 0) return false;
            seen |= field;
            uint length = U32(entry[4..], le);
            if (field == 8)
            {
                if (U16(entry[2..], le) != 4 || length != 1) return false;
                exif = U32(entry[8..], le);
                continue;
            }
            if (U16(entry[2..], le) != 2 || length is < 2 or > MaxChars + 1) continue;
            uint offset = length > 4 ? U32(entry[8..], le) : 0;
            if (length > 4 && (offset < 8 || offset > data.Length - (long)length)) continue;
            var text = length <= 4 ? entry.Slice(8, (int)length) : data.Slice((int)offset, (int)length);
            int end = text.IndexOf((byte)0);
            if (end <= 0 || text[end..].IndexOfAnyExcept((byte)0) >= 0) continue;
            text = text[..end];
            bool printable = true;
            foreach (byte b in text) if (b is < 32 or > 126) { printable = false; break; }
            if (!printable) continue;
            string value = Encoding.ASCII.GetString(text).Trim();
            if (value.Length == 0) continue;
            if (field == 1) make = value; else if (field == 2) model = value; else lens = value;
        }
        return true; // Never follow the next IFD, GPS, MakerNote or arbitrary offsets.
    }

    private static ushort U16(ReadOnlySpan<byte> b, bool le) =>
        le ? BinaryPrimitives.ReadUInt16LittleEndian(b) : BinaryPrimitives.ReadUInt16BigEndian(b);
    private static uint U32(ReadOnlySpan<byte> b, bool le) =>
        le ? BinaryPrimitives.ReadUInt32LittleEndian(b) : BinaryPrimitives.ReadUInt32BigEndian(b);

    private byte[] BuildApp1()
    {
        byte[] tiff = new byte[512]; // At most 3 x 97 bytes of values plus two IFDs.
        tiff[0] = tiff[1] = (byte)'I';
        void W16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at), (ushort)v);
        void W32(int at, int v) => BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at), (uint)v);
        W16(2, 42); W32(4, 8);
        int count0 = (Make != null ? 1 : 0) + (Model != null ? 1 : 0) + (Lens != null ? 1 : 0);
        W16(8, count0);
        int entry = 10, child = entry + 12 * count0 + 4, data = child + (Lens != null ? 18 : 0);
        void TextEntry(int tag, string s)
        {
            W16(entry, tag); W16(entry + 2, 2); W32(entry + 4, s.Length + 1);
            int dest = entry + 8;
            if (s.Length + 1 > 4)
            {
                dest = data; W32(entry + 8, dest);
                data += (s.Length + 2) & ~1; // TIFF value offsets are word aligned.
            }
            Encoding.ASCII.GetBytes(s, tiff.AsSpan(dest));
            entry += 12;
        }
        if (Make != null) TextEntry(0x010f, Make);
        if (Model != null) TextEntry(0x0110, Model);
        if (Lens != null)
        {
            W16(entry, 0x8769); W16(entry + 2, 4); W32(entry + 4, 1); W32(entry + 8, child);
            W16(child, 1); entry = child + 2; TextEntry(0xa434, Lens);
        }
        byte[] segment = new byte[10 + data];
        segment[0] = 255; segment[1] = 225;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(segment.Length - 2));
        "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
        tiff.AsSpan(0, data).CopyTo(segment.AsSpan(10));
        return segment;
    }

    // The encoder already flattened/encoded fresh pixels. Operate only inside
    // AtomicDocumentWrite's private staging file, in bounded memory, no second encode.
    internal void AddToNewJpeg(string temporary)
    {
        using var f = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (f.ReadByte() != 255 || f.ReadByte() != 216)
            throw new InvalidDataException("The JPEG encoder did not produce a JPEG.");
        long insert = 2;
        bool reachedScan = false;
        Span<byte> sizeBytes = stackalloc byte[2];
        for (int n = 0; n < 512 && f.Position < HeaderBudget; n++)
        {
            if (f.ReadByte() != 255) break;
            int marker;
            do { marker = f.ReadByte(); } while (marker == 255 && f.Position < HeaderBudget);
            if (marker == 0xda) { reachedScan = true; break; }
            if (marker is < 2 or 0xd9 or 255 || marker is >= 0xd0 and <= 0xd8) break;
            if (marker == 0xe1) throw new InvalidDataException("The JPEG encoder supplied unexpected APP1 metadata.");
            f.ReadExactly(sizeBytes);
            int size = BinaryPrimitives.ReadUInt16BigEndian(sizeBytes) - 2;
            if (size < 0 || size > f.Length - f.Position) break;
            f.Position += size;
            if (n == 0 && marker == 0xe0) insert = f.Position; // Keep JFIF first.
        }
        if (!reachedScan) throw new InvalidDataException("Unexpected header in the encoded JPEG.");
        byte[] metadata = BuildApp1(), buffer = new byte[64 * 1024];
        long end = f.Length;
        f.SetLength(checked(end + metadata.Length));
        while (end > insert)
        {
            int count = (int)Math.Min(buffer.Length, end - insert);
            long start = end - count;
            f.Position = start; f.ReadExactly(buffer.AsSpan(0, count));
            f.Position = start + metadata.Length; f.Write(buffer, 0, count);
            end = start;
        }
        f.Position = insert; f.Write(metadata);
    }
}
