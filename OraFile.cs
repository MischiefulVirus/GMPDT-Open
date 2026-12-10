using System;
using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace PaintClone
{
    static class Ora
    {
        private const long MaxStackCharacters = 16 * 1024 * 1024;
        internal const string PrintProfileEntry = "gmpdt/color/print-output.icc";
        static readonly XNamespace EditorNamespace = "urn:paintclone:openraster";
        static readonly string[] Ops = { "svg:src-over", "svg:multiply", "svg:plus", "svg:color-burn", "svg:color-dodge", "svg:overlay", "svg:difference", "svg:src-over", "svg:lighten", "svg:darken", "svg:screen", "svg:src-over", "svg:src-over", "svg:src-over" };
        static void Put(ZipArchive z, string name, Bitmap b)
        {
            using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); ms.Position = 0; var e = z.CreateEntry(name); using (var s = e.Open()) ms.CopyTo(s); }
        }
        public static void Save(Document d, string path, bool includeTimelapse = true, bool includeMergedImage = true) =>
            WriteArchive(d, path, includeTimelapse, includeMergedImage, null, null, null);

        // Recovery deltas carry a complete ORA stack but write only selected layer resources.
        internal static void WriteRecoveryArchive(Document d, string path, string markerName, byte[] marker, bool[] changedLayers) =>
            WriteArchive(d, path, false, false, markerName, marker, changedLayers);

        private static void WriteArchive(Document d, string path, bool includeTimelapse, bool includeMergedImage,
            string markerName, byte[] marker, bool[] changedLayers)
        {
            // Never overwrite a project with a stack the editor would refuse to reopen.
            ValidateExportLayers(d, ImportLimits.Default);
            if (File.Exists(path)) File.Delete(path);
            using (var z = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("mimetype", CompressionLevel.NoCompression).Open(), new UTF8Encoding(false))) w.Write("image/openraster");
                if (marker != null)
                {
                    using var markerStream = z.CreateEntry(markerName, CompressionLevel.NoCompression).Open();
                    markerStream.Write(marker);
                }
                var sb = new StringBuilder();
                sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><image xmlns:pc=\"" + EditorNamespace + "\" version=\"0.0.3\" w=\"" + d.W + "\" h=\"" + d.H + "\"");
                if (d.PrintProfile is { } profile)
                {
                    sb.Append(" pc:print-profile-name=\"" + SecurityElement.Escape(profile.Name) + "\"");
                    if (changedLayers == null)
                    {
                        using var profileStream = z.CreateEntry(PrintProfileEntry).Open();
                        profileStream.Write(profile.Data);
                    }
                }
                sb.Append("><stack>");
                for (int i = d.Layers.Count - 1; i >= 0; i--)
                {
                    var l = d.Layers[i]; string src = "data/layer" + i + ".png";
                    bool includeResources = changedLayers == null || changedLayers[i];
                    string maskSrc = null, originalSrc = null;
                    if (l.RasterMask?.Length == (long)d.W * d.H)
                    {
                        maskSrc = "gmpdt/masks/layer" + i + ".bin";
                        if (includeResources)
                        {
                            using var mask = z.CreateEntry(maskSrc).Open();
                            mask.Write(l.RasterMask);
                        }
                        if (l.HasEnabledRasterMask)
                        {
                            originalSrc = "gmpdt/masks/layer" + i + "-pixels.png";
                            if (includeResources) Put(z, originalSrc, l.Bmp);
                        }
                    }
                    if (includeResources)
                    {
                        if (originalSrc != null)
                        {
                            using var masked = l.CopyMaskedPixels();
                            Put(z, src, masked);
                        }
                        else Put(z, src, l.Bmp);
                    }
                    // Outside GMPDT, hide companion coverage projections instead of displaying
                    // white paint over the artwork. The merged preview retains the effect.
                    sb.Append("<layer name=\"" + SecurityElement.Escape(l.Name) + "\" src=\"" + src + "\" x=\"0\" y=\"0\" visibility=\"" + (l.Visible && !l.Settings.Draft && !l.HasClippedCoverage ? "visible" : "hidden") +
                        "\" opacity=\"" + l.Opacity.ToString(CultureInfo.InvariantCulture) + "\" composite-op=\"" + ((int)l.Blend < Ops.Length ? Ops[(int)l.Blend] : "svg:src-over") + "\"");
                    if (l.Blend is BlendMode.Negation or BlendMode.Xor || l.Blend >= BlendMode.Reflect) sb.Append(" pc:blend=\"" + l.Blend + "\"");
                    if (l.Settings != new LayerSettings())
                        sb.Append(" pc:settings=\"" + Convert.ToBase64String(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(l.Settings)) + "\"");
                    if (l.HasClippedCoverage)
                    {
                        if (l.Visible) sb.Append(" pc:coverage-visible=\"true\"");
                    }
                    else if (l.Settings.Draft && l.Visible) sb.Append(" pc:draft-visible=\"true\"");
                    if (maskSrc != null)
                    {
                        sb.Append(" pc:mask=\"" + maskSrc + "\"");
                        if (originalSrc != null) sb.Append(" pc:unmasked-src=\"" + originalSrc + "\"");
                        else sb.Append(" pc:mask-disabled=\"true\"");
                    }
                    if (l.Ink is { } ink && ink.Fits(l.Bmp))
                    {
                        string inkSrc = "gmpdt/ink/layer" + i + ".ink";
                        if (includeResources)
                        {
                            using var compact = z.CreateEntry(inkSrc).Open();
                            ink.Write(compact);
                        }
                        sb.Append(" pc:ink=\"" + inkSrc + "\"");
                    }
                    sb.Append("/>");
                }
                sb.Append("</stack></image>");
                using (var w = new StreamWriter(z.CreateEntry("stack.xml").Open(), new UTF8Encoding(false))) w.Write(sb.ToString());
                if (includeMergedImage)
                {
                    if (d.HasDraftLayers)
                    {
                        using var flat = d.CopyExportComposite();
                        Put(z, "mergedimage.png", flat);
                    }
                    else Put(z, "mergedimage.png", d.Composite());
                }
                if (includeTimelapse) d.Timelapse.Write(z);
            }
        }
        private static bool ValidAdjustment(LiveAdjustment layer)
        {
            if (PluginHost.IsEffectKey(layer.Effect))
                return layer.Values != null && layer.Values.Length <= 12 && layer.Values.All(double.IsFinite);
            var effect = layer.Resolve();
            if (effect == null || effect.Ps.Length != layer.Values?.Length) return false;
            for (int i = 0; i < effect.Ps.Length; i++)
                if (!double.IsFinite(layer.Values[i]) || layer.Values[i] < effect.Ps[i].Min || layer.Values[i] > effect.Ps[i].Max)
                    return false;
            return true;
        }

        // The editable raster model expands even cropped layer PNGs to full canvas size.
        // Use the same 48M expanded / 96M source-pixel envelope as layered PSD, but
        // permit translated and differently sized sources. Count each use, not unique ZIP names.
        internal sealed record ImportLimits
        {
            internal static readonly ImportLimits Default = new();
            internal int MaxSide { get; init; } = 30_000;
            internal int MaxLayers { get; init; } = 2_048;
            internal int MaxEntries { get; init; } = 16_384;
            internal long MaxExpandedPixels { get; init; } = 48_000_000;
            internal long MaxSourcePixels { get; init; } = 96_000_000;
            internal long MaxLayerStorageBytes { get; init; } = 256L * 1024 * 1024;
            internal long MaxPngBytes { get; init; } = 256L * 1024 * 1024;
            internal long MaxDecodedEntryBytes { get; init; } = 512L * 1024 * 1024;
            internal long MaxDirectoryBytes { get; init; } = 16L * 1024 * 1024;
            internal long MaxFileBytes { get; init; } = 768L * 1024 * 1024;
        }

        private sealed record PngInput(ZipArchiveEntry Entry, int Width, int Height);
        private sealed record LayerInput(XElement Element, PngInput Pixels, ZipArchiveEntry Mask, PngInput Original);
        private static void Charge(ref long remaining, long amount, string name)
        {
            if (amount < 0 || amount > remaining)
                throw new InvalidDataException("OpenRaster exceeds the supported " + name + " limit.");
            remaining -= amount;
        }

        // ZipArchive builds its central index on first access to Entries/GetEntry. Check
        // the on-disk directory envelope first so the count check is not an after-the-fact
        // allocation limit. Ordinary commented ZIP and single-disk ZIP64 are supported.
        private static void CheckDirectoryLimits(Stream file, ImportLimits limits)
        {
            const int footerSize = 22;
            if (file.Length < footerSize) throw new InvalidDataException("OpenRaster archive is incomplete.");
            long tailStart = Math.Max(0, file.Length - (ushort.MaxValue + footerSize));
            byte[] tail = new byte[(int)(file.Length - tailStart)];
            file.Position = tailStart;
            file.ReadExactly(tail);
            int index = tail.Length - footerSize;
            while (index >= 0)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(index)) == 0x06054b50)
                {
                    if (BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(index + 20)) != tail.Length - index - footerSize)
                        throw new InvalidDataException("Ambiguous or truncated OpenRaster ZIP footer.");
                    break;
                }
                index--;
            }
            if (index < 0) throw new InvalidDataException("OpenRaster archive has no valid ZIP directory.");
            var footer = tail.AsSpan(index);
            int disk = BinaryPrimitives.ReadUInt16LittleEndian(footer[4..]);
            int directoryDisk = BinaryPrimitives.ReadUInt16LittleEndian(footer[6..]);
            int onDisk = BinaryPrimitives.ReadUInt16LittleEndian(footer[8..]);
            if (disk is not (0 or ushort.MaxValue) || directoryDisk is not (0 or ushort.MaxValue))
                throw new InvalidDataException("Multi-disk OpenRaster archives are not supported.");
            ulong count = BinaryPrimitives.ReadUInt16LittleEndian(footer[10..]);
            ulong size = BinaryPrimitives.ReadUInt32LittleEndian(footer[12..]);
            ulong start = BinaryPrimitives.ReadUInt32LittleEndian(footer[16..]);
            ulong end = (ulong)(tailStart + index);
            bool zip64 = disk == ushort.MaxValue || directoryDisk == ushort.MaxValue || onDisk == ushort.MaxValue ||
                count == ushort.MaxValue || size == uint.MaxValue || start == uint.MaxValue;
            // Some writers include ZIP64 records even when all classic values still fit.
            if (!zip64 && start + size <= end && end - (start + size) >= 76)
            {
                file.Position = (long)end - 20;
                Span<byte> signature = stackalloc byte[4]; file.ReadExactly(signature);
                zip64 = BinaryPrimitives.ReadUInt32LittleEndian(signature) == 0x07064b50;
            }
            if (zip64)
            {
                if (end < 20) throw new InvalidDataException("Missing OpenRaster ZIP64 directory locator.");
                file.Position = (long)end - 20;
                Span<byte> locator = stackalloc byte[20]; file.ReadExactly(locator);
                if (BinaryPrimitives.ReadUInt32LittleEndian(locator) != 0x07064b50 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(locator[4..]) != 0 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(locator[16..]) != 1)
                    throw new InvalidDataException("Invalid OpenRaster ZIP64 directory locator.");
                ulong record = BinaryPrimitives.ReadUInt64LittleEndian(locator[8..]);
                if (record > end - 20 || end - 20 - record < 56)
                    throw new InvalidDataException("Invalid OpenRaster ZIP64 directory location.");
                file.Position = (long)record;
                Span<byte> header = stackalloc byte[56]; file.ReadExactly(header);
                if (BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x06064b50 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(header[16..]) != 0 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(header[20..]) != 0)
                    throw new InvalidDataException("Invalid OpenRaster ZIP64 directory.");
                if ((count != ushort.MaxValue && count != BinaryPrimitives.ReadUInt64LittleEndian(header[32..])) ||
                    (size != uint.MaxValue && size != BinaryPrimitives.ReadUInt64LittleEndian(header[40..])) ||
                    (start != uint.MaxValue && start != BinaryPrimitives.ReadUInt64LittleEndian(header[48..])))
                    throw new InvalidDataException("OpenRaster ZIP directories disagree.");
                count = BinaryPrimitives.ReadUInt64LittleEndian(header[32..]);
                size = BinaryPrimitives.ReadUInt64LittleEndian(header[40..]);
                start = BinaryPrimitives.ReadUInt64LittleEndian(header[48..]);
                end = record;
                if (BinaryPrimitives.ReadUInt64LittleEndian(header[24..]) != count)
                    throw new InvalidDataException("Multi-disk OpenRaster archives are not supported.");
            }
            else if ((ulong)onDisk != count)
                throw new InvalidDataException("Multi-disk OpenRaster archives are not supported.");
            if (count > (ulong)limits.MaxEntries) throw new InvalidDataException("OpenRaster contains too many archive entries.");
            // Check the actual available span too: do not trust the declared directory length alone.
            if (start > end || size > end - start || end - start > (ulong)limits.MaxDirectoryBytes)
                throw new InvalidDataException("OpenRaster central directory is too large or has invalid bounds.");
            // The advertised entry count is only a hint until the actual central records agree.
            // Scan fixed headers, skip their variable fields and stop before ZipArchive allocates its index.
            file.Position = (long)start;
            Span<byte> entry = stackalloc byte[46];
            ulong actual = 0;
            while (end - (ulong)file.Position >= (ulong)entry.Length)
            {
                file.ReadExactly(entry);
                if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != 0x02014b50) break;
                if (++actual > count || actual > (ulong)limits.MaxEntries)
                    throw new InvalidDataException("OpenRaster central directory entry count is inconsistent.");
                int variable = BinaryPrimitives.ReadUInt16LittleEndian(entry[28..]) +
                    BinaryPrimitives.ReadUInt16LittleEndian(entry[30..]) +
                    BinaryPrimitives.ReadUInt16LittleEndian(entry[32..]);
                if ((ulong)variable > end - (ulong)file.Position)
                    throw new InvalidDataException("OpenRaster has an incomplete central directory entry.");
                file.Position += variable;
            }
            if (actual != count) throw new InvalidDataException("OpenRaster central directory entry count is inconsistent.");
            file.Position = 0;
        }

        private static long LayerStorageBudget(int w, int h, int count, ImportLimits limits)
        {
            long area = (long)w * h;
            if (w <= 0 || h <= 0 || w > limits.MaxSide || h > limits.MaxSide ||
                count > limits.MaxLayers || area > limits.MaxExpandedPixels / Math.Max(1, count))
                throw new InvalidDataException("OpenRaster canvas or expanded layer stack exceeds the supported limits.");
            long remaining = limits.MaxLayerStorageBytes;
            Charge(ref remaining, checked(area * 4 * Math.Max(1, count)), "layer storage");
            return remaining;
        }

        internal static void ValidateExportLayers(Document doc, ImportLimits limits)
        {
            long remaining = LayerStorageBudget(doc.W, doc.H, doc.Layers.Count, limits);
            foreach (var layer in doc.Layers)
            {
                if (layer.RasterMask?.LongLength == (long)doc.W * doc.H)
                    Charge(ref remaining, layer.RasterMask.LongLength, "layer storage");
                if (layer.Ink?.Fits(layer.Bmp) == true)
                    Charge(ref remaining, layer.Ink.ByteCount, "layer storage");
            }
        }

        private static LayerInput[] PlanLayers(ZipArchive z, XElement root, int w, int h, ImportLimits limits)
        {
            var elements = root.Descendants("layer").Take(limits.MaxLayers + 1).ToArray();
            long stored = LayerStorageBudget(w, h, elements.Length, limits);
            long area = (long)w * h, sourcePixels = limits.MaxSourcePixels, inputBytes = limits.MaxDecodedEntryBytes;
            var layers = new LayerInput[elements.Length];
            ZipArchiveEntry Entry(string name) => string.IsNullOrEmpty(name) ? null : z.GetEntry(name);

            PngInput Inspect(ZipArchiveEntry entry, bool optional)
            {
                if (entry == null)
                {
                    if (optional) return null;
                    throw new InvalidDataException("Missing OpenRaster layer image.");
                }
                if (entry.Length > limits.MaxPngBytes)
                    throw new InvalidDataException("OpenRaster layer PNG exceeds the supported input size.");
                Charge(ref inputBytes, entry.Length, "combined entry bytes");
                Span<byte> header = stackalloc byte[33];
                try
                {
                    using var input = entry.Open();
                    if (entry.Length < header.Length) throw new InvalidDataException("Truncated OpenRaster PNG header.");
                    input.ReadExactly(header);
                    if (!header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
                        BinaryPrimitives.ReadUInt32BigEndian(header[8..]) != 13 || !header.Slice(12, 4).SequenceEqual("IHDR"u8))
                        throw new InvalidDataException("OpenRaster layers must be PNG images.");
                }
                catch (Exception ex) when (optional && (ex is IOException or InvalidDataException)) { return null; }
                int width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
                int height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
                if (width <= 0 || height <= 0 || width > limits.MaxSide || height > limits.MaxSide ||
                    (long)width * height > limits.MaxExpandedPixels)
                    throw new InvalidDataException("OpenRaster source PNG dimensions exceed the supported limits.");
                Charge(ref sourcePixels, (long)width * height, "combined source pixels");
                return new PngInput(entry, width, height);
            }

            for (int i = 0; i < elements.Length; i++)
            {
                var element = elements[i];
                var pixels = Inspect(Entry((string)element.Attribute("src")), false);
                var mask = Entry((string)element.Attribute(EditorNamespace + "mask"));
                PngInput original = null;
                if (mask?.Length == area)
                {
                    bool enabled = (string)element.Attribute(EditorNamespace + "mask-disabled") != "true";
                    if (enabled) original = Inspect(Entry((string)element.Attribute(EditorNamespace + "unmasked-src")), true);
                    if (enabled && original == null) mask = null; // Flattened pixels remain usable.
                    else
                    {
                        Charge(ref stored, area, "layer storage");
                        Charge(ref inputBytes, area, "combined entry bytes");
                    }
                }
                else mask = null;
                var ink = Entry((string)element.Attribute(EditorNamespace + "ink"));
                if (ink != null && ink.Length >= 21 && ink.Length <= area + 20)
                {
                    Charge(ref stored, ink.Length - 20, "layer storage");
                    Charge(ref inputBytes, ink.Length, "combined entry bytes");
                }
                layers[i] = new LayerInput(element, pixels, mask, original);
            }
            return layers;
        }

        static Bitmap ReadLayerPixels(PngInput png, int w, int h, int x, int y, Func<Stream, Image> decode)
        {
            // Entry length, source geometry and aggregate budgets were admitted before the
            // first bitmap allocation. Never let an entry inflate into a growing MemoryStream.
            var encoded = new byte[checked((int)png.Entry.Length)];
            using (var input = png.Entry.Open())
            {
                input.ReadExactly(encoded);
                if (input.ReadByte() != -1) throw new InvalidDataException("OpenRaster layer exceeds its declared size.");
            }
            using var bytes = new MemoryStream(encoded, false);
            using var image = decode(bytes);
            if (image.Width != png.Width || image.Height != png.Height)
                throw new InvalidDataException("OpenRaster layer dimensions do not match its PNG header.");
            var bitmap = Px.Make(w, h);
            try
            {
                using var g = Graphics.FromImage(bitmap);
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.DrawImage(image, new Rectangle(x, y, image.Width, image.Height), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }

        static void TryRestoreMask(LayerInput source, Layer layer, int w, int h, int x, int y, Func<Stream, Image> decode)
        {
            var entry = source.Mask;
            if (entry == null) return;
            long count = (long)w * h;
            bool enabled = source.Original != null;
            try
            {
                var mask = new byte[(int)count];
                using (var stream = entry.Open())
                {
                    stream.ReadExactly(mask);
                    if (stream.ReadByte() != -1) return;
                }
                if (enabled)
                {
                    var pixels = ReadLayerPixels(source.Original, w, h, x, y, decode);
                    layer.Bmp.Dispose();
                    layer.Bmp = pixels;
                }
                layer.RasterMask = mask;
                layer.RasterMaskEnabled = enabled;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException
                or System.Runtime.InteropServices.ExternalException)
            {
                // The standard masked image remains usable if extension entries are missing or corrupt.
            }
        }

        private static void TryRestoreInk(ZipArchive archive, XElement element, Layer layer,
            int w, int h, int x, int y)
        {
            // Other ORA editors can still read the ordinary RGBA projections.
            if (x != 0 || y != 0 || layer.Settings.Text != null || layer.Settings.Shape != null ||
                layer.Settings.Adjustment != null || layer.Settings.ComicPanels != null || layer.Settings.VectorInk != null) return;
            var path = (string)element.Attribute(EditorNamespace + "ink");
            if (string.IsNullOrEmpty(path)) return;
            var entry = archive.GetEntry(path);
            if (entry == null || entry.Length is < 21 || entry.Length > (long)w * h + 20) return;
            try
            {
                using var input = entry.Open();
                var ink = CompactInkRaster.Read(input, entry.Length, w, h);
                ink.ProjectOnto(layer.Bmp);
                layer.Ink = ink;
                layer.Dirty = false;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException
                or System.Runtime.InteropServices.ExternalException)
            {
                // Missing/corrupted optional extension leaves the regular layer usable.
            }
        }

        private static CmykPrintProfile LoadPrintProfile(ZipArchive archive, XElement root)
        {
            var name = (string)root.Attribute(EditorNamespace + "print-profile-name");
            if (name == null) return null;
            var entry = archive.GetEntry(PrintProfileEntry);
            if (entry == null || entry.Length is < 132 or > CmykPrintProfile.MaxBytes) return null;
            try
            {
                var data = new byte[(int)entry.Length];
                using var input = entry.Open();
                input.ReadExactly(data);
                if (input.ReadByte() != -1) return null;
                return new CmykPrintProfile(name, data);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
            {
                // A corrupt optional profile must not prevent opening the layered artwork.
                return null;
            }
        }

        internal static XElement ReadStackMetadata(Stream stream, long maxCharacters = MaxStackCharacters)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = maxCharacters,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };
            try
            {
                using var reader = XmlReader.Create(stream, settings);
                var root = XDocument.Load(reader).Root;
                if (root == null || root.Name.LocalName != "image")
                    throw new InvalidDataException("OpenRaster stack metadata is missing its image element.");
                return root;
            }
            catch (XmlException error)
            {
                throw new InvalidDataException("OpenRaster stack metadata is invalid or too large.", error);
            }
        }

        public static Document Load(string path) => Load(path, ImportLimits.Default, source => Image.FromStream(source));

        internal static Document Load(string path, ImportLimits limits, Func<Stream, Image> decode)
        {
            using var file = File.OpenRead(path);
            if (file.Length > limits.MaxFileBytes) throw new InvalidDataException("OpenRaster file exceeds the supported size.");
            CheckDirectoryLimits(file, limits);
            using (var z = new ZipArchive(file, ZipArchiveMode.Read))
            {
                if (z.Entries.Count > limits.MaxEntries) throw new InvalidDataException("OpenRaster contains too many archive entries.");
                var stack = z.GetEntry("stack.xml") ?? throw new InvalidDataException("Missing OpenRaster stack metadata.");
                // Leave room for multibyte text; the parser also enforces the decoded-character budget.
                if (stack.Length > 4 * MaxStackCharacters)
                    throw new InvalidDataException("OpenRaster stack metadata is too large.");
                XElement root;
                using (var stream = stack.Open()) root = ReadStackMetadata(stream);
                if (!int.TryParse((string)root.Attribute("w"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ||
                    !int.TryParse((string)root.Attribute("h"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) ||
                    w <= 0 || h <= 0 || (long)w * h > int.MaxValue / 4)
                    throw new InvalidDataException("OpenRaster canvas dimensions are missing or unsupported.");

                var planned = PlanLayers(z, root, w, h, limits);
                var d = new Document(w, h);
                try
                {
                    d.PrintProfile = LoadPrintProfile(z, root);
                    foreach (var input in planned.Reverse())
                    {
                        var el = input.Element;
                        int x = (int?)el.Attribute("x") ?? 0, y = (int?)el.Attribute("y") ?? 0;
                        var bmp = ReadLayerPixels(input.Pixels, w, h, x, y, decode);
                        var l = new Layer(bmp, (string)el.Attribute("name") ?? "Layer");
                        d.Layers.Add(l);
                        TryRestoreMask(input, l, w, h, x, y, decode);
                        l.Visible = ((string)el.Attribute("visibility") ?? "visible") != "hidden";
                        float op; if (float.TryParse((string)el.Attribute("opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out op)) l.Opacity = op;
                        int bi = Array.IndexOf(Ops, (string)el.Attribute("composite-op")); if (bi > 0) l.Blend = (BlendMode)bi;
                        if (Enum.TryParse((string)el.Attribute(EditorNamespace + "blend"), out BlendMode custom) && Enum.IsDefined(custom))
                            l.Blend = custom;
                        var settings = (string)el.Attribute(EditorNamespace + "settings");
                        if (!string.IsNullOrEmpty(settings) && settings.Length <= 1_000_000)
                        {
                            try
                            {
                                l.Settings = System.Text.Json.JsonSerializer.Deserialize<LayerSettings>(Convert.FromBase64String(settings))
                                    ?? new LayerSettings();
                                // Keep the flattened layer if optional editable metadata is malformed.
                                if (l.Settings.ComicPanels is { } comic && !comic.IsValid(w, h))
                                    l.Settings = l.Settings with { ComicPanels = null };
                                if (l.Settings.Adjustment is { } adjustment &&
                                    !ValidAdjustment(adjustment)) l.Settings = l.Settings with { Adjustment = null };
                                if (l.Settings.VectorInk is { } ink && (x != 0 || y != 0 || !ink.IsValid() ||
                                    l.Settings.Text != null || l.Settings.Shape != null || l.Settings.ComicPanels != null ||
                                    l.Settings.Adjustment != null)) l.Settings = l.Settings with { VectorInk = null };
                                if (l.Settings.LayerEffect is { } layerEffect &&
                                    !ValidAdjustment(layerEffect)) l.Settings = l.Settings with { LayerEffect = null };
                                if (l.Settings.EffectStack is { } effectStack &&
                                    (l.Settings.Adjustment != null || l.HasClippedCoverage || !effectStack.IsValid()))
                                    l.Settings = l.Settings with { EffectStack = null };
                            }
                            catch (FormatException) { }
                            catch (System.Text.Json.JsonException) { }
                        }
                        if (l.Settings.Draft && (string)el.Attribute(EditorNamespace + "draft-visible") == "true")
                            l.Visible = true;
                        TryRestoreInk(z, el, l, w, h, x, y);
#if GMPDT_UNIFIED
                        // A template can co-exist with live layer effects, but not another
                        // editable pixel source. Keep the known source or plain raster on fallback.
                        if (l.Settings.Artwork is { } artwork && (!artwork.IsValid() ||
                            x != 0 || y != 0 || l.Ink != null || l.HasClippedCoverage ||
                            l.Settings.VectorInk != null || l.Settings.Text != null ||
                            l.Settings.Shape != null || l.Settings.ComicPanels != null ||
                            l.Settings.Adjustment != null))
                            l.Settings = l.Settings.DropArtwork();
#endif
                        if (l.HasClippedCoverage)
                        {
                            l.Visible = l.Ink?.Depth == 8 && (string)el.Attribute(EditorNamespace + "coverage-visible") == "true";
                            if (l.Ink?.Depth == 8)
                            {
                                l.Ink = l.Ink.Recolor(0xFFFFFF);
                                l.Ink.ProjectOnto(l.Bmp);
                            }
                            // A missing or corrupt payload falls back to a hidden ordinary row.
                        }
                    }
                    if (d.Layers.Count == 0) d.Layers.Add(new Layer(w, h, "Background"));
                    d.Cur = d.Layers.Count - 1; d.Timelapse.Read(z);
                    d.Commit("Open Image", keepText: true); d.MarkSaved(); return d;
                }
                catch
                {
                    d.Dispose();
                    throw;
                }
            }
        }
    }
}
