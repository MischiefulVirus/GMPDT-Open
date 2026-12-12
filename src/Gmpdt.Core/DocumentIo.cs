// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.IO;
using System.Linq;

namespace PaintClone
{
    /// <summary>Public document loading/saving surface for the unified desktop editor.</summary>
    public static class DocumentIo
    {
#if PORTABLE_AVALONIA_CODECS
        public const string OpenPatterns = "*.ora;*.psd;*.png;*.apng;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.webp";
        public const string SavePatterns = "*.ora;*.psd;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp";
#else
        public const string OpenPatterns =
            "*.ora;*.psd;*.png;*.apng;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.ico;*.cur;*.avif;*.heic;*.heif;*.jxl;*.jp2;*.qoi;*.dds;*.tga;*.exr;*.hdr;*.pbm;*.pgm;*.ppm;*.pnm;*.pcx";

        public const string SavePatterns =
            "*.ora;*.psd;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.ico;*.avif;*.jxl;*.qoi;*.tga;*.jp2;*.dds";
#endif

        internal static string OpenPatternsWithCodecs => string.Join(";", new[] { OpenPatterns }.Concat(CodecPluginRegistry.Default.Patterns()));

        public static bool IsLayeredFormat(string pathOrExtension) =>
            pathOrExtension.EndsWith(".ora", StringComparison.OrdinalIgnoreCase) ||
            pathOrExtension.EndsWith(".psd", StringComparison.OrdinalIgnoreCase);

        public static bool CanOpen(string path) => CanOpen(path, CodecPluginRegistry.Default);
        internal static bool CanOpen(string path, CodecPluginRegistry codecs) =>
            IsLayeredFormat(path) || ImageCodecs.CanOpen(path) || codecs.Enabled(codecs.ReaderFor(path)) || codecs.CodecForExtension(path)?.Descriptor.CanDecode == true;

        // Download/URL intake intentionally keeps its separate, narrower allowlist.
        internal static Bitmap OpenLocalRaster(string path) => OpenLocalRaster(path, CodecPluginRegistry.Default);
        private static Bitmap OpenLocalRaster(string path, CodecPluginRegistry codecs)
        {
            var id = codecs.ReaderFor(path);
            if (id == null) return ImageCodecs.Load(path);
            if (!codecs.Enabled(id)) throw new NotSupportedException("Install an image codec package for this format in Settings → Plugins → Image Codec Packs.");
            var image = codecs.Decode(id, ReadBoundedFile(path, CodecPackageIO.Limits.MaxBytes));
            return CodecBitmapBridge.ToBitmap(image);
        }

        internal static byte[] ReadBoundedFile(string path, int limit)
        {
            long size = new FileInfo(path).Length;
            if (size < 1 || size > limit) throw new InvalidDataException($"File must be between 1 and {limit:N0} bytes.");
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!file.CanSeek || file.Length != size) throw new InvalidDataException("Choose an unchanged, regular local file.");
            var bytes = new byte[(int)size];
            file.ReadExactly(bytes);
            if (file.ReadByte() != -1) throw new InvalidDataException("File changed while being read.");
            return bytes;
        }

        public static bool CanSave(string extension) =>
            IsLayeredFormat(extension) || ImageCodecs.CanSave(extension);

        internal static bool IsPrecisionPath(string path)
        {
            var extension = Path.GetExtension(path);
            if (string.Equals(extension, ".gmp16", StringComparison.OrdinalIgnoreCase)) return true;
            bool psd = string.Equals(extension, ".psd", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".psb", StringComparison.OrdinalIgnoreCase);
            if (!psd && !string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".apng", StringComparison.OrdinalIgnoreCase)) return false;
            using var stream = File.OpenRead(path);
            // Recognize the precision PSD header even if the strict reader will refuse
            // its layers, channels, compression, or embedded color profile.
            return psd ? HighDepthPng.LooksLikeSixteenBitPsd(stream) : HighDepthPng.LooksLikeSixteenBitPng(stream);
        }

        public static Document Open(string path) => Open(path, CodecPluginRegistry.Default);

        internal static Document Open(string path, CodecPluginRegistry codecs)
        {
            if (IsPrecisionPath(path))
                throw new NotSupportedException("Use File → Open in GMPDT to edit this file at 16-bit precision. The ordinary 8-bit document API will not convert it implicitly.");
            if (path.EndsWith(".psd", StringComparison.OrdinalIgnoreCase))
            {
                var imported = LayeredPsd.Load(path);
                imported.Name = Path.GetFileName(path);
                // PSD is an interchange format. The first save asks for a destination
                // so an imported original cannot lose unrepresented metadata by accident.
                return imported;
            }
            if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
            {
                var layered = Ora.Load(path);
                layered.FilePath = path;
                layered.Name = Path.GetFileName(path);
                return layered;
            }
            using var image = OpenLocalRaster(path, codecs);
            var document = new Document(image.Width, image.Height);
            document.Layers.Add(new Layer(Px.Clone(image), Path.GetFileName(path)));
            document.Cur = 0;
            document.Commit("Open Image");
            // Lossy JPEG re-encoding is not a metadata round trip. A protected
            // original starts with Save As, just like a lossy PSD import.
            // Imported legacy images never become a Save target; exporting is a separate, explicit action.
            // Animated GIF/APNG sources are flattened to one frame here, so they
            // likewise never become a Save target (saving over them would
            // destroy the remaining frames).
            document.FilePath = LegacySourceProtection.Track(document, path, codecs) || JpegSourceProtection.Track(document, path) || AnimatedSourceProtection.Track(document, path) ? null : path;
            document.Name = Path.GetFileName(path);
            document.MarkSaved();
            return document;
        }

        public static void Save(Document document, string path) => Save(document, path, overwrite: true);

        internal static void Save(Document document, string path, bool overwrite)
        {
            LegacySourceProtection.RequireDifferentPath(document, path);
            JpegSourceProtection.RequireDifferentPath(document, path);
            AnimatedSourceProtection.RequireDifferentPath(document, path);
            if (CodecPluginRegistry.Default.ReaderFor(path) != null)
                throw new NotSupportedException("Use File → Export for a flattened codec-package copy. Save keeps the project in a standard format.");
            if (document.PrintProfile != null && !path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save to OpenRaster (.ora) to keep the document print profile. Use explicit export for other formats.");
            if (document.Layers.Any(layer => layer.Settings.HasNativeCreativeMetadata) &&
                !path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save to OpenRaster (.ora) to keep artwork frames, editable ink, and layer effect stacks. Use explicit export for a flattened copy.");
            if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
            {
                AtomicDocumentWrite.Write(path, temporary => Ora.Save(document, temporary), overwrite);
            }
            else if (path.EndsWith(".psd", StringComparison.OrdinalIgnoreCase))
            {
                LayeredPsd.Save(document, path, overwrite);
            }
            else
            {
                Export(document.Composite(), path, overwrite);
            }
            document.FilePath = path;
            document.Name = Path.GetFileName(path);
            document.MarkSaved();
        }

        internal static bool IsJpegExport(string path) =>
            Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg";

        internal static void Export(Document document, Bitmap image, string path, bool includeCameraDetails = false, bool overwrite = true, int jpegQuality = ImageCodecs.DefaultJpegQuality) =>
            Export(document, image, path, CodecPluginRegistry.Default, includeCameraDetails, overwrite, jpegQuality);

        internal static void Export(Document document, Bitmap image, string path, CodecPluginRegistry codecs,
            bool includeCameraDetails = false, bool overwrite = true, int jpegQuality = ImageCodecs.DefaultJpegQuality)
        {
            LegacySourceProtection.RequireDifferentPath(document, path);
            JpegSourceProtection.RequireDifferentPath(document, path);
            AnimatedSourceProtection.RequireDifferentPath(document, path);
            if (!includeCameraDetails) { Export(image, path, overwrite, codecs, jpegQuality); return; }
            if (!IsJpegExport(path)) throw new ArgumentException("Camera details can only be included in a JPEG copy.");
            var details = JpegSourceProtection.CameraDetails(document) ??
                throw new InvalidOperationException("This document has no supported camera make, model or lens details.");
            string extension = Path.GetExtension(path);
            AtomicDocumentWrite.Write(path, temporary =>
            {
                ImageCodecs.Save(image, temporary, extension, jpegQuality);
                details.AddToNewJpeg(temporary);
            }, overwrite);
        }

        public static void Export(Bitmap image, string path) => Export(image, path, overwrite: true);

        internal static void Export(Bitmap image, string path, bool overwrite) =>
            Export(image, path, overwrite, CodecPluginRegistry.Default);

        private static void Export(Bitmap image, string path, bool overwrite, CodecPluginRegistry codecs,
            int jpegQuality = ImageCodecs.DefaultJpegQuality)
        {
            var codecId = codecs.ReaderFor(path);
            if (codecId != null)
            {
                var loaded = codecs.GetCodec(codecId)
                    ?? throw new NotSupportedException("Install a codec package for this export format in Settings → Plugins → Image Codec Packs.");
                var ext = Path.GetExtension(path);
                if (!loaded.Descriptor.CanEncode
                    || !loaded.Descriptor.ExportExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    throw new NotSupportedException("This codec package extension supports import only. Choose an available export format.");
                codecs.ValidateSize(codecId, image.Width, image.Height);
                var rgba = CodecBitmapBridge.ToRgba(image);
                if (loaded.Descriptor.Alpha == "compositeOnWhite")
                    CodecBitmapBridge.CompositeOnWhite(rgba);
                var bytes = codecs.Encode(codecId, rgba);
                AtomicDocumentWrite.Write(path, temp => File.WriteAllBytes(temp, bytes), overwrite);
                return;
            }
            string extension = Path.GetExtension(path);
            AtomicDocumentWrite.Write(path, temporary => ImageCodecs.Save(image, temporary, extension, jpegQuality), overwrite);
        }
    }

    // A multipage file, palette, metadata, higher precision or original encoding cannot
    // in general round-trip. Even an explicit export must name a different file.
    internal static class LegacySourceProtection
    {
        private sealed record Source(string Full, string Resolved);
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Document, Source> Originals = new();
        internal static bool Track(Document doc, string path, CodecPluginRegistry codecs)
        {
            if (codecs.ReaderFor(path) == null) return false;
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
}
