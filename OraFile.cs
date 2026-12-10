using System;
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

        static Bitmap ReadLayerPixels(ZipArchive z, string src, int w, int h, int x, int y)
        {
            var entry = string.IsNullOrEmpty(src) ? null : z.GetEntry(src);
            if (entry == null) throw new InvalidDataException("Missing OpenRaster layer image.");
            using var stream = entry.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes); bytes.Position = 0;
            using var image = Image.FromStream(bytes);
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

        static void TryRestoreMask(ZipArchive z, XElement element, Layer layer, int w, int h, int x, int y)
        {
            var path = (string)element.Attribute(EditorNamespace + "mask");
            if (string.IsNullOrEmpty(path)) return;
            var entry = z.GetEntry(path);
            long count = (long)w * h;
            if (entry == null || entry.Length != count || count <= 0 || count > Array.MaxLength) return;
            bool enabled = (string)element.Attribute(EditorNamespace + "mask-disabled") != "true";
            var original = (string)element.Attribute(EditorNamespace + "unmasked-src");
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
                    var pixels = ReadLayerPixels(z, original, w, h, x, y);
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

        public static Document Load(string path)
        {
            using (var z = ZipFile.OpenRead(path))
            {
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

                var d = new Document(w, h);
                try
                {
                    d.PrintProfile = LoadPrintProfile(z, root);
                    foreach (var el in root.Descendants("layer").Reverse())
                    {
                        int x = (int?)el.Attribute("x") ?? 0, y = (int?)el.Attribute("y") ?? 0;
                        var bmp = ReadLayerPixels(z, (string)el.Attribute("src"), w, h, x, y);
                        var l = new Layer(bmp, (string)el.Attribute("name") ?? "Layer");
                        d.Layers.Add(l);
                        TryRestoreMask(z, el, l, w, h, x, y);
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
