// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;

namespace PaintClone;

// DocumentIo.Open flattens a raster to its first frame. An animated GIF/APNG
// opened that way must never become the save target for its own path: saving
// the flattened frame over it would silently destroy every remaining frame.
// Mirrors JpegSourceProtection/LegacySourceProtection: track the original,
// force Save As / a differently named export, and leave animation editing to
// the timeline importers (ImportGif / ImportApng), which are explicit.
internal static class AnimatedSourceProtection
{
    internal const string CopyWarning =
        "This file contains multiple animation frames; the editor opened one flattened frame. " +
        "Keep the original animation and save or export the flattened frame to a different file.";
    private sealed record Source(string Path, string Resolved);
    private static readonly ConditionalWeakTable<Document, Source> sources = new();

    internal static bool Applies(Document document) =>
        document != null && sources.TryGetValue(document, out _);

    internal static bool Track(Document document, string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".gif" or ".apng" or ".png")) return false;
        bool animated;
        try
        {
            using var input = File.OpenRead(path);
            animated = extension == ".gif"
                ? IsAnimatedGif(input)
                : IsAnimatedPng(input, protectWhenMalformed: extension == ".apng");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The image itself already decoded; an unreadable/unusual envelope
            // is treated conservatively for the formats that declare animation.
            animated = extension is ".gif" or ".apng";
        }
        if (!animated) return false;
        string full = Path.GetFullPath(path);
        sources.Add(document, new Source(full, LayeredPsd.ResolveKnownLinks(full)));
        return true;
    }

    internal static void RequireDifferentPath(Document document, string path)
    {
        if (document == null || !sources.TryGetValue(document, out var source)) return;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string full = Path.GetFullPath(path);
        string resolved = LayeredPsd.ResolveKnownLinks(full);
        if (full.Equals(source.Path, comparison) || resolved.Equals(source.Resolved, comparison) ||
            resolved.Equals(LayeredPsd.ResolveKnownLinks(source.Path), comparison))
            throw new InvalidOperationException(CopyWarning);
    }

    // GIF block scan: header, logical screen descriptor (+ global color table),
    // then image descriptors (0x2C), extensions (0x21) and the trailer (0x3B).
    // More than one image descriptor means the file is animated. A malformed
    // structure is protected rather than assumed single-frame.
    internal static bool IsAnimatedGif(Stream input)
    {
        Span<byte> header = stackalloc byte[6];
        if (!ReadExact(input, header) ||
            !(header.SequenceEqual("GIF87a"u8) || header.SequenceEqual("GIF89a"u8)))
            return true;
        Span<byte> logical = stackalloc byte[7];
        if (!ReadExact(input, logical)) return true;
        if ((logical[4] & 0x80) != 0 && !Skip(input, 3L * (1 << ((logical[4] & 0x07) + 1)))) return true;
        int frames = 0;
        while (true)
        {
            int marker = input.ReadByte();
            switch (marker)
            {
                case 0x3B: // trailer
                    return frames > 1;
                case 0x21: // extension: label byte + sub-blocks
                    if (input.ReadByte() < 0 || !SkipSubBlocks(input)) return true;
                    break;
                case 0x2C: // image descriptor
                    frames++;
                    if (frames > 1) return true;
                    Span<byte> descriptor = stackalloc byte[9];
                    if (!ReadExact(input, descriptor)) return true;
                    if ((descriptor[8] & 0x80) != 0 &&
                        !Skip(input, 3L * (1 << ((descriptor[8] & 0x07) + 1)))) return true;
                    if (input.ReadByte() < 0 || !SkipSubBlocks(input)) return true;
                    break;
                default: // EOF (-1) or unknown block
                    return true;
            }
        }
    }

    private static bool SkipSubBlocks(Stream input)
    {
        while (true)
        {
            int length = input.ReadByte();
            if (length < 0) return false;
            if (length == 0) return true;
            if (!Skip(input, length)) return false;
        }
    }

    // APNG is a PNG container: an acTL chunk whose num_frames exceeds 1 marks
    // an animated file (whatever the .png/.apng extension). Static PNGs reach
    // IEND with no acTL and stay unprotected.
    internal static bool IsAnimatedPng(Stream input, bool protectWhenMalformed)
    {
        Span<byte> signature = stackalloc byte[8];
        if (!ReadExact(input, signature) ||
            !signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return protectWhenMalformed;
        Span<byte> lengthBytes = stackalloc byte[4];
        Span<byte> type = stackalloc byte[4];
        while (true)
        {
            if (!ReadExact(input, lengthBytes) || !ReadExact(input, type)) return protectWhenMalformed;
            uint length = BinaryPrimitives.ReadUInt32BigEndian(lengthBytes);
            if (length > int.MaxValue) return protectWhenMalformed;
            if (type.SequenceEqual("acTL"u8))
            {
                if (length < 8 || !ReadExact(input, lengthBytes)) return true;
                uint frames = BinaryPrimitives.ReadUInt32BigEndian(lengthBytes);
                if (frames > 1) return true;
                if (!Skip(input, length - 4 + 4)) return protectWhenMalformed; // rest of acTL + CRC
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                return false;
            }
            else if (!Skip(input, length + 4L))
            {
                return protectWhenMalformed;
            }
        }
    }

    private static bool ReadExact(Stream input, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            int read = input.Read(buffer);
            if (read <= 0) return false;
            buffer = buffer[read..];
        }
        return true;
    }

    private static bool Skip(Stream input, long count)
    {
        if (count < 0) return false;
        if (input.CanSeek)
        {
            if (input.Position + count > input.Length) return false;
            input.Seek(count, SeekOrigin.Current);
            return true;
        }
        var buffer = new byte[Math.Min(count, 8192)];
        long remaining = count;
        while (remaining > 0)
        {
            int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read <= 0) return false;
            remaining -= read;
        }
        return true;
    }
}
