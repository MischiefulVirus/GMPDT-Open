// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;

namespace PaintClone;

/// <summary>Accept only one passive, solid-fill path; never load a general SVG renderer.</summary>
internal static class SvgBrushTipImport
{
    internal const int MaxSvgBytes = 64 * 1024;
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private sealed class StrokeCache
    {
        internal int Resolution;
        internal BrushMaterial Material;
    }
    private static readonly ConditionalWeakTable<BrushMaterial, StrokeCache> StrokeTips = new();

    internal static BrushMaterial Load(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is < 1 or > MaxSvgBytes) throw Error("SVG tip files are limited to 64 KiB.");
        var data = new byte[(int)input.Length];
        input.ReadExactly(data);
        if (input.ReadByte() != -1) throw Error("SVG tip file changed while loading.");
        using var copy = new MemoryStream(data, writable: false);
        return Read(copy);
    }

    internal static BrushMaterial Read(Stream input)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = MaxSvgBytes, IgnoreComments = true, IgnoreWhitespace = true,
            });
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException error) { throw new InvalidDataException("Invalid or unsupported SVG tip XML.", error); }

        var root = document.Root;
        if (root == null || (root.Name != Svg + "svg" && root.Name != "svg") ||
            document.Nodes().Any(node => !ReferenceEquals(node, root)) ||
            root.Elements().Take(2).Count() != 1 ||
            root.Nodes().Any(node => node is not XElement) ||
            !Allowed(root, "viewBox", "width", "height", "version"))
            throw Error("Choose a single-path SVG with a viewBox. Styles, scripts, references, groups and transforms are not supported.");
        var path = root.Elements().Single();
        if (path.Name != root.Name.Namespace + "path" || path.Nodes().Any() ||
            !Allowed(path, "d", "fill", "fill-rule"))
            throw Error("The SVG tip must contain one solid-fill path with no transforms or external resources.");
        string[] box = ((string)root.Attribute("viewBox") ?? "").Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (box.Length != 4) throw Error("The SVG tip needs four viewBox coordinates.");
        string rule = (string)path.Attribute("fill-rule") ?? "nonzero";
        if (rule is not ("nonzero" or "evenodd")) throw Error("The SVG tip fill rule must be nonzero or evenodd.");
        var tip = new BrushSvgTip((string)path.Attribute("d"), Number(box[0]), Number(box[1]), Number(box[2]), Number(box[3]),
            ParseFill((string)path.Attribute("fill") ?? "black"), rule == "evenodd");
        tip.Validate();
        return Render(tip, BrushMaterial.MaxSize, tint: false);
    }

    internal static BrushMaterial RenderForStroke(BrushMaterial material, int maxSize)
    {
        if (material.VectorTip == null || maxSize <= Math.Max(material.Width, material.Height)) return material;
        // Cache one resolution per material and round up to stable buckets. Changing
        // the brush by one pixel should not regenerate all stamp rasters.
        int size = Math.Clamp(((Math.Clamp(maxSize, 128, 512) + 63) / 64) * 64, 128, 512);
        var cache = StrokeTips.GetValue(material, static _ => new StrokeCache());
        lock (cache)
        {
            if (cache.Resolution == size && cache.Material != null) return cache.Material;
            try { cache.Material = Render(material.VectorTip, size, material.Tint); }
            catch (InvalidDataException) { cache.Material = material; } // Retain stored raster fallback.
            cache.Resolution = size;
            return cache.Material;
        }
    }

    private static BrushMaterial Render(BrushSvgTip tip, int maxSize, bool tint)
    {
        tip.Validate();
        using var path = SKPath.ParseSvgPathData(tip.Path);
        if (path == null || path.IsEmpty) throw Error("The SVG tip path could not be drawn.");
        var bounds = path.Bounds;
        float ratio = maxSize / Math.Max(tip.Width, tip.Height);
        if (new[] { bounds.Left, bounds.Right }.Any(x => !float.IsFinite(x) || MathF.Abs(x - tip.X) * ratio > 524288) ||
            new[] { bounds.Top, bounds.Bottom }.Any(y => !float.IsFinite(y) || MathF.Abs(y - tip.Y) * ratio > 524288))
            throw Error("The SVG geometry is too far outside its viewBox.");
        path.FillType = tip.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
        int w = (int)Math.Clamp(MathF.Round(tip.Width * ratio), 1, maxSize);
        int h = (int)Math.Clamp(MathF.Round(tip.Height * ratio), 1, maxSize);
        using var bitmap = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = new SKColor(tip.Fill), Style = SKPaintStyle.Fill, IsAntialias = true })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(w / tip.Width, h / tip.Height);
            canvas.Translate(-tip.X, -tip.Y);
            canvas.DrawPath(path, paint);
        }
        var pixels = new byte[checked(w * h * 4)];
        bool visible = false;
        int i = 0;
        foreach (var color in bitmap.Pixels)
        {
            pixels[i++] = color.Red; pixels[i++] = color.Green; pixels[i++] = color.Blue;
            pixels[i++] = color.Alpha;
            visible |= color.Alpha > 0;
        }
        if (!visible) throw Error("The SVG tip does not fill any pixels inside its viewBox.");
        return new BrushMaterial(w, h, pixels, tint, tip);
    }

    private static bool Allowed(XElement element, params string[] names) => element.Attributes().All(attribute =>
        attribute.IsNamespaceDeclaration ? attribute.Name.LocalName == "xmlns" && attribute.Value == Svg.NamespaceName :
        attribute.Name.Namespace == XNamespace.None && names.Contains(attribute.Name.LocalName));

    private static float Number(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
        ? number : throw Error("Invalid SVG viewBox coordinate.");

    private static uint ParseFill(string text)
    {
        if (text == "black") return 0xff000000;
        if (text == "white") return 0xffffffff;
        if (text is { Length: 4 } && text[0] == '#')
            text = $"#{text[1]}{text[1]}{text[2]}{text[2]}{text[3]}{text[3]}";
        if (text is { Length: 7 } && text[0] == '#' &&
            uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
            return 0xff000000 | rgb;
        throw Error("Use a solid #RGB, #RRGGBB, black, or white SVG fill.");
    }

    private static InvalidDataException Error(string message) => new(message);
}
