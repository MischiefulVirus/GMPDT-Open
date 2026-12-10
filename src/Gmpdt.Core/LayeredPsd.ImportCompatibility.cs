// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace PaintClone;

internal static partial class LayeredPsd
{
    private const int IccResourceId = 1039;
    private const int MaxIccBytes = 1024 * 1024;
    private const int MaxImageResources = 4096;

    internal sealed class ImportReport(ImmutableArray<string> notes, byte[] verifiedSrgb, string lossySourcePath, bool compositeOnly)
    {
        internal ImmutableArray<string> Notes { get; } = notes;
        internal bool CompositeOnly { get; } = compositeOnly;
        internal string LossySourcePath { get; } = lossySourcePath;
        internal string LossyResolvedPath { get; } = lossySourcePath == null ? null : ResolveKnownLinks(lossySourcePath);
        internal ReadOnlySpan<byte> VerifiedSrgb => verifiedSrgb;
    }

    private static readonly ConditionalWeakTable<Document, ImportReport> importReports = new();

    internal static ImportReport GetImportReport(Document document) =>
        document != null && importReports.TryGetValue(document, out var report) ? report : null;

    private sealed class ImportNotes
    {
        private readonly SortedSet<string> notes = new(StringComparer.Ordinal);
        private readonly SortedSet<int> unknownResources = new();
        internal byte[] Srgb;
        internal bool HasRealMerged = true;
        internal bool CompositeOnly;

        internal void Add(string note) => notes.Add(note);

        internal void Attach(Document document, string sourcePath)
        {
            bool hasPsdLoss = notes.Count != 0 || unknownResources.Count != 0;
            if (Srgb != null)
                Add("The verified sRGB profile is carried into a new PSD saved from this tab. OpenRaster uses the same sRGB values but does not store this original ICC resource.");
            if (unknownResources.Count != 0)
            {
                string ids = string.Join(", ", unknownResources.Take(8));
                string rest = unknownResources.Count > 8 ? $" and {unknownResources.Count - 8} more" : "";
                Add($"Other Photoshop image resources were not copied (IDs {ids}{rest}).");
            }
            if (CompositeOnly)
                Add("The PSD contains no usable editable layers. GMPDT opened its saved composite as one editable Background layer.");
            if (notes.Count != 0) importReports.Add(document, new(notes.ToImmutableArray(), Srgb,
                hasPsdLoss ? Path.GetFullPath(sourcePath) : null, CompositeOnly));
        }

        internal void UnknownResource(int id) => unknownResources.Add(id);
    }

    private static void ReadImageResources(Reader section, ImportNotes notes)
    {
        int count = 0;
        while (section.Remaining != 0)
        {
            if (++count > MaxImageResources) throw Unsupported("more than 4,096 image resources");
            if (section.Key() != "8BIM") throw new InvalidDataException("Invalid Photoshop image resource signature.");
            int id = section.U16();
            int nameLength = section.Byte();
            section.Skip(nameLength + ((nameLength + 1) & 1));
            uint size = section.U32();
            var data = section.Take(size);
            switch (id)
            {
                case IccResourceId:
                    if (notes.Srgb != null) throw new InvalidDataException("PSD contains multiple embedded ICC profiles.");
                    notes.Srgb = ReadVerifiedSrgb(data);
                    break;
                case 1001: case 1002: case 1005: case 1009: case 1011: case 1013:
                case 1016: case 1019: case 1062: case 1071: case 1082:
                case 1083: case 1084: case 1085: case 10000:
                    if (size != 0) notes.Add("Document resolution and Photoshop print settings were not copied. Recheck print scale and output settings before printing.");
                    break;
                case 1008: case 1028: case 1034: case 1035: case 1051: case 1054:
                case 1058: case 1059: case 1060: case 1061:
                    if (size != 0) notes.Add("File metadata such as captions, copyright, EXIF, IPTC, or XMP was not copied. Keep the original if you need this information.");
                    break;
                case 1025: case 1032: case 1088: case >= 2000 and <= 2997: case 3000:
                    if (size != 0) notes.Add("Photoshop guides, grids, or saved paths were not copied. Recreate the ones you need in GMPDT.");
                    break;
                case 1041:
                    if (size != 1) throw new InvalidDataException("Invalid Photoshop untagged-profile resource.");
                    if (data.Byte() != 0) notes.Add("The source is intentionally untagged. GMPDT uses its sRGB workspace; check colors against the source.");
                    break;
                case 1043: case 1067:
                    if (size != 0) throw Unsupported("spot color channels or their custom rendering");
                    break;
                case 2999:
                    if (size != 0) throw Unsupported("a named output clipping path");
                    break;
                case 1057:
                    if (data.U32() != 1) throw Unsupported("an unknown Photoshop merged-preview descriptor version");
                    byte hasMerged = data.Byte();
                    if (hasMerged > 1) throw new InvalidDataException("Invalid Photoshop merged-preview flag.");
                    notes.HasRealMerged = hasMerged == 1;
                    break;
                case 1064:
                    uint version = data.U32();
                    double aspect = BitConverter.Int64BitsToDouble(unchecked((long)(((ulong)data.U32() << 32) | data.U32())));
                    if (version is not (1 or 2) || !double.IsFinite(aspect) || aspect <= 0)
                        throw new InvalidDataException("Invalid Photoshop pixel aspect ratio.");
                    if (aspect != 1.0) throw Unsupported("non-square pixels");
                    break;
                case 1065:
                    if (size != 0) notes.Add("Photoshop layer comps were not copied. The layers open in their saved current state.");
                    break;
                case 1075: case 1078:
                    if (size != 0) notes.Add("Photoshop timeline or onion-skin settings were not copied.");
                    break;
                case 1033: case 1036: // Regenerated document previews.
                case 1044: // Photoshop's internal ID counter, not an imported layer's ID.
                    break;
                default:
                    if (size != 0) notes.UnknownResource(id);
                    break;
            }
            data.Finish();
            if ((size & 1) != 0) section.Skip(1);
        }
    }

    private static void ReadGlobalMask(Reader mask, ImportNotes notes)
    {
        if (mask.Remaining == 0) return;
        mask.Skip(10); // Overlay color space and four components.
        ushort opacity = mask.U16();
        byte kind = mask.Byte();
        if (opacity > 100) throw new InvalidDataException("Invalid Photoshop global mask opacity.");
        if (kind != 128) throw Unsupported("global Photoshop mask rendering outside the per-layer mask mode");
        // The mask interpretation is per-layer. GMPDT does not reproduce Photoshop's
        // overlay display preferences, but its imported raster mask pixels are retained.
        notes.Add("The Photoshop global mask overlay display settings were not copied. Per-layer raster masks remain editable.");
        mask.Finish();
    }

    private static byte[] ReadVerifiedSrgb(Reader data)
    {
        if (data.Remaining is < 132 or > MaxIccBytes)
            throw new InvalidDataException("The embedded PSD ICC profile is truncated or exceeds 1 MiB.");
        var bytes = data.Allocate((int)data.Remaining);
        if (BinaryPrimitives.ReadUInt32BigEndian(bytes) != bytes.Length ||
            !bytes.AsSpan(36, 4).SequenceEqual("acsp"u8) ||
            !bytes.AsSpan(16, 4).SequenceEqual("RGB "u8))
            throw new InvalidDataException("The embedded PSD ICC profile is not a supported RGB profile.");
        using var space = SKColorSpace.CreateIcc(bytes);
        if (space?.IsSrgb != true)
            throw new NotSupportedException("The embedded PSD ICC profile is not verified sRGB. GMPDT did not open it or convert its colors. In a color-managed editor, convert a copy to sRGB and save that copy, or export a flattened sRGB PNG. Keep the original PSD and its profile.");
        return bytes;
    }

    // A normal Save already prompts for a filename after PSD import. The codec
    // also guards explicit Save As and MCP calls naming that original file.
    private static string CheckImportSaveDestination(Document doc, string path)
    {
        string destination = Path.GetFullPath(path);
        var report = GetImportReport(doc);
        if (report?.LossySourcePath is not { } source) return destination;

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string resolved = ResolveKnownLinks(destination);
        if (destination.Equals(source, comparison) ||
            resolved.Equals(ResolveKnownLinks(source), comparison) || resolved.Equals(report.LossyResolvedPath, comparison))
            throw new InvalidOperationException("This PSD has Photoshop data that was not imported. Use Save As with a new filename, or save an OpenRaster copy, to keep the original PSD intact.");
        return destination;
    }

    internal static string ResolveKnownLinks(string path)
    {
        // Normalize existing symlinked parent directories, not just a file alias.
        // This also recognizes the original when a folder is reached via a junction.
        FileSystemInfo direct = new FileInfo(path);
        if (direct.Exists && (direct.Attributes & FileAttributes.ReparsePoint) != 0 &&
            direct.ResolveLinkTarget(returnFinalTarget: true) is { } file)
            path = file.FullName;
        var directory = new FileInfo(path).Directory;
        var suffix = new Stack<string>();
        suffix.Push(Path.GetFileName(path));
        while (directory != null)
        {
            if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0 &&
                directory.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo target)
                return Path.Combine(new[] { target.FullName }.Concat(suffix).ToArray());
            suffix.Push(directory.Name);
            directory = directory.Parent;
        }
        return path;
    }

    private static void WriteImageResources(Writer writer, Document doc)
    {
        var report = GetImportReport(doc);
        var srgb = report == null ? ReadOnlySpan<byte>.Empty : report.VerifiedSrgb;
        if (srgb.IsEmpty) { writer.U32(0); return; }
        int padding = srgb.Length & 1;
        writer.U32((uint)(12 + srgb.Length + padding));
        writer.Key("8BIM");
        writer.U16(IccResourceId);
        writer.U16(0); // Empty Pascal name and its pad byte.
        writer.U32((uint)srgb.Length);
        writer.Bytes(srgb);
        if (padding != 0) writer.Byte(0);
    }

    private static string DescribeLayerBlock(string key) => key switch
    {
        "TySh" or "tySh" => "editable Photoshop text",
        "SoLd" or "SoLE" or "PlLd" or "lnkD" or "lnk2" => "Photoshop Smart Objects or linked assets",
        "lfx2" or "lrFX" or "lmfx" or "lfxs" => "live Photoshop layer styles, such as shadows, strokes, or glows",
        "vmsk" or "vsms" or "vscg" or "vogk" => "Photoshop vector shapes or masks",
        "brit" or "levl" or "curv" or "expA" or "vibA" or "hue2" or "hue " or "blnc" or "blwh" or
        "phfl" or "mixr" or "clrL" or "nvrt" or "post" or "thrs" or "grdm" or "selc" => "editable Photoshop adjustment layers",
        _ => $"the unrecognized layer block '{string.Concat(key.Select(c => char.IsAsciiLetterOrDigit(c) || c == ' ' ? c : '?'))}'",
    };
}
