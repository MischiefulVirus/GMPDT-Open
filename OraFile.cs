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
using System.Xml.Linq;

namespace PaintClone
{
    static class Ora
    {
        static readonly XNamespace EditorNamespace = "urn:paintclone:openraster";
        static readonly string[] Ops = { "svg:src-over", "svg:multiply", "svg:plus", "svg:color-burn", "svg:color-dodge", "svg:overlay", "svg:difference", "svg:src-over", "svg:lighten", "svg:darken", "svg:screen", "svg:src-over", "svg:src-over", "svg:src-over" };
        static void Put(ZipArchive z, string name, Bitmap b)
        {
            using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); ms.Position = 0; var e = z.CreateEntry(name); using (var s = e.Open()) ms.CopyTo(s); }
        }
        public static void Save(Document d, string path)
        {
            if (File.Exists(path)) File.Delete(path);
            using (var z = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("mimetype", CompressionLevel.NoCompression).Open(), new UTF8Encoding(false))) w.Write("image/openraster");
                var sb = new StringBuilder();
                sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><image xmlns:pc=\"" + EditorNamespace + "\" version=\"0.0.3\" w=\"" + d.W + "\" h=\"" + d.H + "\"><stack>");
                for (int i = d.Layers.Count - 1; i >= 0; i--)
                {
                    var l = d.Layers[i]; string src = "data/layer" + i + ".png"; Put(z, src, l.Bmp);
                    sb.Append("<layer name=\"" + SecurityElement.Escape(l.Name) + "\" src=\"" + src + "\" x=\"0\" y=\"0\" visibility=\"" + (l.Visible ? "visible" : "hidden") +
                        "\" opacity=\"" + l.Opacity.ToString(CultureInfo.InvariantCulture) + "\" composite-op=\"" + ((int)l.Blend < Ops.Length ? Ops[(int)l.Blend] : "svg:src-over") + "\"");
                    if (l.Blend is BlendMode.Negation or BlendMode.Xor || l.Blend >= BlendMode.Reflect) sb.Append(" pc:blend=\"" + l.Blend + "\"");
                    if (l.Settings != new LayerSettings())
                        sb.Append(" pc:settings=\"" + Convert.ToBase64String(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(l.Settings)) + "\"");
                    sb.Append("/>");
                }
                sb.Append("</stack></image>");
                using (var w = new StreamWriter(z.CreateEntry("stack.xml").Open(), new UTF8Encoding(false))) w.Write(sb.ToString());
                Put(z, "mergedimage.png", d.Composite());
                d.Timelapse.Write(z);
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

        public static Document Load(string path)
        {
            using (var z = ZipFile.OpenRead(path))
            {
                XDocument xd; using (var s = z.GetEntry("stack.xml").Open()) xd = XDocument.Load(s);
                int w = (int)xd.Root.Attribute("w"), h = (int)xd.Root.Attribute("h"); var d = new Document(w, h);
                foreach (var el in xd.Root.Descendants("layer").Reverse())
                {
                    var bmp = Px.Make(w, h);
                    using (var s = z.GetEntry((string)el.Attribute("src")).Open()) using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms); ms.Position = 0;
                        using (var img = Image.FromStream(ms)) using (var g = Graphics.FromImage(bmp))
                            g.DrawImage(img, new Rectangle((int?)el.Attribute("x") ?? 0, (int?)el.Attribute("y") ?? 0, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
                    }
                    var l = new Layer(bmp, (string)el.Attribute("name") ?? "Layer");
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
                            if (l.Settings.Adjustment is { } adjustment &&
                                !ValidAdjustment(adjustment)) l.Settings = l.Settings with { Adjustment = null };
                            if (l.Settings.LayerEffect is { } layerEffect &&
                                !ValidAdjustment(layerEffect)) l.Settings = l.Settings with { LayerEffect = null };
                        }
                        catch (FormatException) { }
                        catch (System.Text.Json.JsonException) { }
                    }
                    d.Layers.Add(l);
                }
                if (d.Layers.Count == 0) d.Layers.Add(new Layer(w, h, "Background"));
                d.Cur = d.Layers.Count - 1; d.Timelapse.Read(z);
                d.Commit("Open Image"); d.MarkSaved(); return d;
            }
        }
    }
}
