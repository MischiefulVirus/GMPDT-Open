// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;

namespace PaintClone;

internal static partial class LegacyRasterEncoder
{
    internal static bool PreservesAlpha(string id) => id is "avs" or "sgi";

    internal static string IdForExport(string path)
    {
        var id = ImageCodecRegistry.ReaderFor(path);
        // These SGI import aliases carry channel-layout expectations. Only offer the
        // general .sgi extension for the RGB/RGBA writer, never fake a .bw conversion.
        return id == "sgi" && !string.Equals(Path.GetExtension(path), ".sgi", StringComparison.OrdinalIgnoreCase) ? null : id;
    }

    internal static string Conversion(string id) => id switch
    {
        "sgi" or "avs" => "8-bit RGB + alpha; transparency is preserved.",
        "wbmp" => "Type 0 monochrome: white matte, then a fixed Rec. 709 luminance threshold (128), no dithering.",
        "hrz" => "256 × 240 only, 6 bits per RGB channel. Transparency is composited onto white; no resizing.",
        "dcx" => "One 24-bit RGB page. Transparency is composited onto white.",
        "sun" or "xwd" or "mtv" => "24-bit RGB. Transparency is composited onto white.",
        _ => throw new NotSupportedException("Unknown codec pack writer."),
    };

    // Note the deliberate separation from ordinary Save. Export always writes a
    // flattened copy and never associates the document with the exported path.
    internal static void WriteFile(string path, string id, Bitmap source)
    {
        Validate(id, source.Width, source.Height);
        var pixels = Px.Get(source); // private copy; never change the document's image or undo state.
        if (!PreservesAlpha(id))
            for (int i = 0; i < pixels.Length; i++) pixels[i] = OnWhite(pixels[i]);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var bounded = new CappedOutput(file);
        switch (id)
        {
            case "sgi": EncodeSgi(bounded, source.Width, source.Height, pixels); break;
            case "sun": EncodeSun(bounded, source.Width, source.Height, pixels); break;
            case "xwd": EncodeXwd(bounded, source.Width, source.Height, pixels); break;
            case "wbmp": EncodeWbmp(bounded, source.Width, source.Height, pixels); break;
            case "dcx": EncodeDcx(bounded, source.Width, source.Height, pixels); break;
            case "avs": EncodeAvs(bounded, source.Width, source.Height, pixels); break;
            case "mtv": EncodeMtv(bounded, source.Width, source.Height, pixels); break;
            case "hrz": EncodeHrz(bounded, source.Width, source.Height, pixels); break;
        }
    }
    internal static void Validate(string id, int width, int height)
    {
        _ = Conversion(id); // never accept arbitrary coders.
        LegacyRasterDecoder.PixelCount(width, height);
        if (id == "hrz" && (width != 256 || height != 240))
            throw new InvalidDataException("HRZ requires a 256 × 240 image. Resize a copy first; GMPDT will not resize your document.");
    }
    internal static int OnWhite(int argb)
    {
        int alpha = (int)((uint)argb >> 24);
        if (alpha == 255) return argb;
        if (alpha == 0) return -1;
        int bias = 255 * (255 - alpha) + 127;
        int r = (((argb >> 16) & 255) * alpha + bias) / 255;
        int g = (((argb >> 8) & 255) * alpha + bias) / 255;
        int b = ((argb & 255) * alpha + bias) / 255;
        return unchecked((int)0xff000000) | r << 16 | g << 8 | b;
    }
    // Bound actual bytes as well as encoder-specific size preflights (e.g. DCX RLE).
    private sealed class CappedOutput(Stream target) : Stream
    {
        private int used;
        private void Reserve(int count)
        {
            if (count < 0 || count > LegacyRasterDecoder.MaxBytes - used)
                throw new InvalidDataException("Encoded image exceeds the 32 MiB codec pack limit.");
            used += count;
        }
        public override void Write(ReadOnlySpan<byte> buffer) { Reserve(buffer.Length); target.Write(buffer); }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void WriteByte(byte value) { Reserve(1); target.WriteByte(value); }
        public override void Flush() => target.Flush();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => used;
        public override long Position { get => used; set => throw new NotSupportedException(); }
        public override int Read(byte[] b, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

// A multipage file, palette, metadata, higher precision or original encoding cannot
// in general round-trip. Even an explicit export must name a different file.
internal static class LegacySourceProtection
{
    private sealed record Source(string Full, string Resolved);
    private static readonly ConditionalWeakTable<Document, Source> Originals = new();
    internal static bool Track(Document doc, string path)
    {
        if (ImageCodecRegistry.ReaderFor(path) == null) return false;
        string full = Path.GetFullPath(path);
        Originals.Add(doc, new Source(full, LayeredPsd.ResolveKnownLinks(full)));
        return true;
    }
    internal static void RequireDifferentPath(Document doc, string path)
    {
        if (doc == null || !Originals.TryGetValue(doc, out var source)) return;
        string full = Path.GetFullPath(path), resolved = LayeredPsd.ResolveKnownLinks(full);
        var mode = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (full.Equals(source.Full, mode) || resolved.Equals(source.Resolved, mode) ||
            resolved.Equals(LayeredPsd.ResolveKnownLinks(source.Full), mode))
            throw new InvalidOperationException("Choose a new filename for the export. The imported original may contain other pages, metadata or color information.");
    }
}
