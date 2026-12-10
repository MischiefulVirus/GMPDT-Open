// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;

namespace PaintClone;

// The raster document stores pixels, not the JPEG envelope. Protect the original
// rather than copying potentially private tags or stale orientation/thumbnail data.
internal static class JpegSourceProtection
{
    internal const string CopyWarning = "JPEG photo metadata is not copied. Keep the original and save the edited image to a different file.";
    private const int MaxInspectBytes = 8 * 1024 * 1024;
    private sealed record Source(string Path, string Resolved, JpegCameraDetails? Camera);
    internal static JpegCameraDetails? CameraDetails(Document document) =>
        document != null && sources.TryGetValue(document, out var source) ? source.Camera : null;
    private static readonly ConditionalWeakTable<Document, Source> sources = new();

    internal static bool Applies(Document document) => document != null && sources.TryGetValue(document, out _);

    internal static bool Track(Document document, string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".jfif"))
            return false;
        using var input = File.OpenRead(path);
        // Unknown is copy-only too; scanning arbitrarily large camera originals
        // to prove absence of metadata would slow every Open.
        if (input.Length is >= 4 and <= MaxInspectBytes)
        {
            int length = (int)input.Length;
            byte[] bytes = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                input.ReadExactly(bytes.AsSpan(0, length));
                if (!MayLoseData(bytes.AsSpan(0, length))) return false;
            }
            finally { ArrayPool<byte>.Shared.Return(bytes); }
        }
        string full = Path.GetFullPath(path);
        input.Position = 0;
        sources.Add(document, new Source(full, LayeredPsd.ResolveKnownLinks(full), JpegCameraDetails.Read(input)));
        return true;
    }

    internal static void RequireDifferentPath(Document document, string path)
    {
        if (!sources.TryGetValue(document, out var source)) return;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string full = Path.GetFullPath(path);
        string resolved = LayeredPsd.ResolveKnownLinks(full);
        if (full.Equals(source.Path, comparison) || resolved.Equals(source.Resolved, comparison) ||
            resolved.Equals(LayeredPsd.ResolveKnownLinks(source.Path), comparison))
            throw new InvalidOperationException(CopyWarning);
    }

    // Inspect marker types only, never parse or display EXIF/GPS. Scan across
    // stuffed FF bytes and progressive scans; late metadata must not be missed.
    internal static bool MayLoseData(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xff || jpeg[1] != 0xd8) return true;
        int at = 2;
        bool inScan = false;
        while (at < jpeg.Length)
        {
            if (inScan)
            {
                int next = jpeg[at..].IndexOf((byte)0xff);
                if (next < 0) return true;
                at += next;
            }
            if (jpeg[at++] != 0xff) return true;
            while (at < jpeg.Length && jpeg[at] == 0xff) at++;
            if (at >= jpeg.Length) return true;
            byte marker = jpeg[at++];
            if (inScan && (marker == 0 || marker is >= 0xd0 and <= 0xd7)) continue;
            inScan = false;
            if (marker == 0xd9) return at != jpeg.Length; // A trailer may contain e.g. another image.
            if (marker is 0 or 0xd8 || marker is >= 0xd0 and <= 0xd7) return true;
            if (marker == 1) continue; // TEM is a standalone marker.
            if (jpeg.Length - at < 2) return true;
            int count = BinaryPrimitives.ReadUInt16BigEndian(jpeg[at..]);
            if (count < 2 || count > jpeg.Length - at) return true;
            var payload = jpeg.Slice(at + 2, count - 2);
            if (marker is >= 0xe1 and <= 0xef || marker == 0xfe) return true; // EXIF, ICC, XMP, IPTC, comments, etc.
            if (marker == 0xe0 && !PlainJfif(payload)) return true;
            at += count;
            inScan = marker == 0xda;
        }
        return true; // No complete end marker.
    }

    // The ordinary unitless, square-pixel JFIF envelope has no authored density
    // or thumbnail. Other APP0 variants are treated conservatively.
    private static bool PlainJfif(ReadOnlySpan<byte> p) => p.Length == 14 &&
        p[..5].SequenceEqual("JFIF\0"u8) && p[7] == 0 &&
        BinaryPrimitives.ReadUInt16BigEndian(p[8..]) == 1 &&
        BinaryPrimitives.ReadUInt16BigEndian(p[10..]) == 1 && p[12] == 0 && p[13] == 0;
}
