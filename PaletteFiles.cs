using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PaintClone
{
    internal sealed record Swatch(Color Color, string Name = "");

    internal static class PaletteFiles
    {
        internal const int MaxColors = 4096;
        private const int MaxBytes = 8 * 1024 * 1024;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        internal const string ImportFilter = "Palette and swatch files|*.txt;*.gpl;*.pal;*.hex;*.css;*.svg;*.json;*.csv;*.tsv;*.ase;*.aco;*.act;*.kpl;*.swatches;*.png;*.gif;*.bmp|All files|*.*";
        internal const string ExportFilter = "GMPDT palette|*.json|Paint.NET palette|*.txt|GIMP palette|*.gpl|JASC palette|*.pal|Hex list|*.hex|CSS variables|*.css|CSV palette|*.csv|Adobe Swatch Exchange|*.ase|Adobe color swatches|*.aco|Adobe Color Table|*.act";

        internal static (string Name, Swatch[] Colors) Load(string path)
        {
            using var input = File.OpenRead(path);
            if (input.Length > MaxBytes) throw new InvalidDataException("Palette files are limited to 8 MB.");
            string extension = Path.GetExtension(path).ToLowerInvariant(), name = Path.GetFileNameWithoutExtension(path);
            var list = new List<Swatch>();
            switch (extension)
            {
                case ".ase": name = ReadAse(input, list) ?? name; break;
                case ".aco": ReadAco(input, list); break;
                case ".act": ReadAct(input, list); break;
                case ".kpl": name = ReadKrita(input, list) ?? name; break;
                case ".swatches": name = ReadProcreate(input, list) ?? name; break;
                case ".png": case ".gif": case ".bmp":
                    using (var bitmap = new Bitmap(input))
                    {
                        foreach (var color in bitmap.Palette.Entries) Add(list, color);
                        if (list.Count == 0)
                        {
                            int stepX = Math.Max(1, (bitmap.Width + 127) / 128);
                            int stepY = Math.Max(1, (bitmap.Height + 127) / 128);
                            var frequency = new Dictionary<int, int>();
                            for (int y = 0; y < bitmap.Height; y += stepY)
                                for (int x = 0; x < bitmap.Width; x += stepX)
                                {
                                    int argb = bitmap.GetPixel(x, y).ToArgb();
                                    if ((argb >>> 24) != 0) frequency[argb] = frequency.GetValueOrDefault(argb) + 1;
                                }
                            foreach (var kv in frequency.OrderByDescending(kv => kv.Value).Take(256))
                                Add(list, Color.FromArgb(kv.Key));
                        }
                    }
                    break;
                default:
                    byte[] bytes = new byte[(int)input.Length];
                    input.ReadExactly(bytes);
                    if (extension == ".pal" && bytes.AsSpan().StartsWith("RIFF"u8)) ReadRiff(bytes, list);
                    else
                    {
                        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
                        name = ReadText(reader.ReadToEnd(), extension, name, list);
                    }
                    break;
            }
            if (list.Count == 0) throw new InvalidDataException("No supported colors were found.");
            return (name, list.ToArray());
        }

        private static string ReadText(string text, string extension, string name, List<Swatch> list)
        {
            if (extension == ".json")
            {
                using var json = JsonDocument.Parse(text);
                var root = json.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                    name = n.GetString();
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("colors", out var colors)) root = colors;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    foreach (var v in root.EnumerateArray())
                    {
                        if (v.ValueKind == JsonValueKind.String && TryColor(v.GetString(), false, out var color)) Add(list, color);
                        else if (v.ValueKind == JsonValueKind.Object)
                        {
                            string label = v.TryGetProperty("name", out var labelValue) && labelValue.ValueKind == JsonValueKind.String ? labelValue.GetString() : "";
                            if (v.TryGetProperty("hex", out var hex) && hex.ValueKind == JsonValueKind.String && TryColor(hex.GetString(), false, out color))
                                Add(list, color, label);
                            else if (v.TryGetProperty("argb", out var argb) && argb.ValueKind == JsonValueKind.String && TryColor(argb.GetString(), true, out color))
                                Add(list, color, label);
                            else if (v.TryGetProperty("r", out var r) && v.TryGetProperty("g", out var g) && v.TryGetProperty("b", out var b))
                                Add(list, Color.FromArgb(v.TryGetProperty("a", out var a) ? a.GetByte() : 255, r.GetByte(), g.GetByte(), b.GetByte()), label);
                        }
                    }
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    foreach (var pair in root.EnumerateObject())
                        if (pair.Value.ValueKind == JsonValueKind.String && TryColor(pair.Value.GetString(), false, out var color)) Add(list, color, pair.Name);
                }
                return name;
            }
            if (extension == ".css" || extension == ".svg")
            {
                if (extension == ".svg")
                {
                    using var input = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
                    var xml = XDocument.Load(input);
                    foreach (var element in xml.Descendants())
                    {
                        foreach (var attribute in element.Attributes())
                            if (attribute.Name.LocalName is "fill" or "stroke" or "stop-color" or "color"
                                && TryColor(attribute.Value, false, out var color)) Add(list, color);
                        if (element.Name.LocalName == "style") ReadCss(element.Value, list);
                        if (element.Attribute("style") is { } style) ReadCss(style.Value, list);
                    }
                }
                else ReadCss(text, list);
                return name;
            }

            string[] lines = text.Replace("\r", "").Split('\n');
            bool gpl = lines[0].Equals("GIMP Palette", StringComparison.OrdinalIgnoreCase);
            bool jasc = lines[0].Equals("JASC-PAL", StringComparison.OrdinalIgnoreCase);
            if (jasc && (lines.Length < 3 || lines[1] != "0100" || !int.TryParse(lines[2], out _)))
                throw new InvalidDataException("Invalid JASC palette header.");
            bool argbOrder = extension == ".txt" || lines.Any(l => l.Contains("AARRGGBB", StringComparison.OrdinalIgnoreCase));
            foreach (string raw in lines.Skip(jasc ? 3 : gpl ? 1 : 0))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith("//", StringComparison.Ordinal)) continue;
                if (line.StartsWith("Name:", StringComparison.OrdinalIgnoreCase))
                {
                    name = line.Substring(5).Trim();
                    continue;
                }
                if (gpl || jasc)
                {
                    var tokens = Regex.Split(line, @"\s+");
                    if (tokens.Length >= 3 && TryRgb(tokens[0], tokens[1], tokens[2], "255", out var rgb))
                        Add(list, rgb, string.Join(" ", tokens.Skip(3)));
                    continue;
                }

                if (TryColor(line, argbOrder, out var one)) { Add(list, one); continue; }
                if (extension is ".csv" or ".tsv")
                {
                    // The named hex column is also accepted from palette spreadsheets.
                    var cells = SplitCsv(line, extension == ".tsv" ? '\t' : ',');
                    if (cells.Count >= 3 && TryRgb(cells[0], cells[1], cells[2], cells.Count > 3 ? cells[3] : "255", out var rgb))
                        Add(list, rgb, cells.Count > 4 ? cells[4] : "");
                    else
                        for (int i = 0; i < cells.Count; i++)
                            if (TryColor(cells[i], false, out var color))
                            {
                                Add(list, color, i == 0 ? (cells.Count > 1 ? cells[1] : "") : cells[0]);
                                break;
                            }
                }
            }
            return name;
        }

        private static List<string> SplitCsv(string text, char separator)
        {
            var cells = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    if (quoted && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = !quoted;
                }
                else if (c == separator && !quoted) { cells.Add(field.ToString().Trim()); field.Clear(); }
                else field.Append(c);
            }
            cells.Add(field.ToString().Trim());
            return cells;
        }

        private static void ReadCss(string text, List<Swatch> list)
        {
            text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline, TimeSpan.FromSeconds(2));
            foreach (Match match in Regex.Matches(text, @"(?<key>[\w-]+)\s*:\s*(?<value>[^;{}]+)", RegexOptions.None, TimeSpan.FromSeconds(2)))
                if (TryColor(match.Groups["value"].Value, false, out var color)) Add(list, color, match.Groups["key"].Value.TrimStart('-'));
        }

        private static bool TryRgb(string r, string g, string b, string a, out Color result)
        {
            result = default;
            if (!byte.TryParse(r, out byte red) || !byte.TryParse(g, out byte green) || !byte.TryParse(b, out byte blue) || !byte.TryParse(a, out byte alpha)) return false;
            result = Color.FromArgb(alpha, red, green, blue);
            return true;
        }

        private static bool TryColor(string value, bool argb, out Color color)
        {
            color = default;
            string text = value.Trim();
            bool prefixed = text.StartsWith('#');
            string hex = prefixed ? text.Substring(1) : text;
            if (prefixed && hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length is 6 or 8 && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, Invariant, out uint bits))
            {
                if (hex.Length == 6) bits |= 0xFF000000;
                else if (!argb) bits = (bits >> 8) | (bits << 24);
                color = Color.FromArgb(unchecked((int)bits));
                return true;
            }

            var match = Regex.Match(text, @"^rgba?\(\s*([\d.]+%?)[,\s]+([\d.]+%?)[,\s]+([\d.]+%?)(?:[,/\s]+([\d.]+%?))?\s*\)$", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                int Channel(string token, double scale) => token.EndsWith('%') ? Byte(double.Parse(token.TrimEnd('%'), Invariant) / 100)
                    : Byte(double.Parse(token, Invariant) / scale);
                color = Color.FromArgb(match.Groups[4].Success ? Channel(match.Groups[4].Value, 1) : 255,
                    Channel(match.Groups[1].Value, 255), Channel(match.Groups[2].Value, 255), Channel(match.Groups[3].Value, 255));
                return true;
            }
            if (!argb && !prefixed && Regex.IsMatch(text, @"^[A-Za-z]{3,24}$"))
            {
                var named = Color.FromName(text);
                if (named.IsKnownColor && !named.IsSystemColor)
                {
                    color = named == Color.Transparent ? Color.FromArgb(0, 0, 0, 0) : named;
                    return true;
                }
            }
            return false;
        }

        private static int Byte(double n) => (int)Math.Round(Math.Clamp(double.IsFinite(n) ? n : 0, 0, 1) * 255);
        private static Color Rgb(double r, double g, double b, double a = 1) => Color.FromArgb(Byte(a), Byte(r), Byte(g), Byte(b));
        private static Color Cmyk(double c, double m, double y, double k) => Rgb((1 - c) * (1 - k), (1 - m) * (1 - k), (1 - y) * (1 - k));

        private static Color Hsv(double h, double s, double v, double a = 1)
        {
            h = (h - Math.Floor(h)) * 6;
            double chroma = v * s, second = chroma * (1 - Math.Abs(h % 2 - 1)), offset = v - chroma;
            var (r, g, b) = ((int)h) switch
            {
                0 => (chroma, second, 0d), 1 => (second, chroma, 0d), 2 => (0d, chroma, second),
                3 => (0d, second, chroma), 4 => (second, 0d, chroma), _ => (chroma, 0d, second)
            };
            return Rgb(r + offset, g + offset, b + offset, a);
        }

        private static Color Lab(double l, double a, double b)
        {
            double fy = (l + 16) / 116, fx = fy + a / 500, fz = fy - b / 200;
            double Inv(double f) => f > 6d / 29 ? f * f * f : 3 * (6d / 29) * (6d / 29) * (f - 4d / 29);
            double x = .96422 * Inv(fx), y = Inv(fy), z = .82521 * Inv(fz);
            // D50 CIE Lab to sRGB (D65), with chromatic adaptation included in the matrix.
            double Gamma(double c) => c <= .0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - .055;
            return Rgb(Gamma(3.13386*x - 1.61687*y - .49061*z),
                Gamma(-.97877*x + 1.91614*y + .03345*z), Gamma(.07195*x - .22899*y + 1.40524*z));
        }

        private static void Add(List<Swatch> list, Color color, string name = "")
        {
            if (list.Count >= MaxColors) throw new InvalidDataException($"A palette can contain up to {MaxColors} swatches.");
            list.Add(new Swatch(color, name ?? ""));
        }

        private static ushort U16(Stream s) { Span<byte> b = stackalloc byte[2]; s.ReadExactly(b); return BinaryPrimitives.ReadUInt16BigEndian(b); }
        private static uint U32(Stream s) { Span<byte> b = stackalloc byte[4]; s.ReadExactly(b); return BinaryPrimitives.ReadUInt32BigEndian(b); }
        private static float F32(Stream s) => BitConverter.Int32BitsToSingle(unchecked((int)U32(s)));
        private static string Unicode(Stream s, uint count)
        {
            if (count > 32768) throw new InvalidDataException("Invalid swatch name length.");
            byte[] data = new byte[(int)count * 2];
            s.ReadExactly(data);
            return Encoding.BigEndianUnicode.GetString(data).TrimEnd('\0');
        }

        private static string ReadAse(Stream input, List<Swatch> colors)
        {
            Span<byte> signature = stackalloc byte[4];
            input.ReadExactly(signature);
            if (!signature.SequenceEqual("ASEF"u8) || U16(input) != 1) throw new InvalidDataException("Invalid Adobe Swatch Exchange header.");
            U16(input);
            uint blocks = U32(input);
            string group = null;
            if (blocks > 32768) throw new InvalidDataException("Too many Adobe swatch blocks.");
            for (uint i = 0; i < blocks; i++)
            {
                ushort kind = U16(input);
                uint size = U32(input);
                long end = input.Position + size;
                if (end > input.Length) throw new InvalidDataException("Truncated Adobe swatch block.");
                if (kind is 1 or 0xC001)
                {
                    string label = Unicode(input, U16(input));
                    if (kind == 0xC001) group ??= label;
                    else
                    {
                        input.ReadExactly(signature);
                        string model = Encoding.ASCII.GetString(signature);
                        Color? color = model switch
                        {
                            "RGB " => Rgb(F32(input), F32(input), F32(input)),
                            "CMYK" => Cmyk(F32(input), F32(input), F32(input), F32(input)),
                            "LAB " => Lab(F32(input) * 100, F32(input), F32(input)),
                            "Gray" => Gray(F32(input)),
                            _ => null
                        };
                        if (color.HasValue) Add(colors, color.Value, label);
                    }
                }
                if (input.Position > end) throw new InvalidDataException("Invalid Adobe swatch block length.");
                input.Position = end;
            }
            return group;
        }

        private static Color Gray(double g) => Rgb(g, g, g);

        private static void ReadAco(Stream input, List<Swatch> list)
        {
            while (input.Position < input.Length)
            {
                ushort version = U16(input), count = U16(input);
                if (version is not (1 or 2) || count > MaxColors) throw new InvalidDataException("Invalid Adobe Color Swatch header.");
                var current = new List<Swatch>();
                for (int i = 0; i < count; i++)
                {
                    int space = U16(input);
                    ushort v1 = U16(input), v2 = U16(input), v3 = U16(input), v4 = U16(input);
                    string name = version == 2 ? Unicode(input, U32(input)) : "";
                    double a = v1 / 65535d, b = v2 / 65535d, c = v3 / 65535d;
                    Color? color = space switch
                    {
                        0 => Rgb(a, b, c), 1 => Hsv(a, b, c), 2 => Cmyk(1-a, 1-b, 1-c, 1-v4/65535d),
                        7 => Lab(v1 / 100d, unchecked((short)v2) / 100d, unchecked((short)v3) / 100d),
                        8 => Gray(v1 / 10000d), _ => null
                    };
                    if (color.HasValue) Add(current, color.Value, name);
                }
                if (current.Count > 0) { list.Clear(); list.AddRange(current); }
            }
        }

        private static void ReadAct(Stream input, List<Swatch> list)
        {
            if (input.Length is not (768 or 772)) throw new InvalidDataException("ACT must contain 768 or 772 bytes.");
            var values = new byte[768];
            input.ReadExactly(values);
            int count = input.Length == 772 ? U16(input) : 256;
            int transparency = input.Length == 772 ? U16(input) : -1;
            if (count is < 1 or > 256) throw new InvalidDataException("Invalid ACT color count.");
            for (int i = 0; i < count; i++) Add(list, Color.FromArgb(i == transparency ? 0 : 255,
                values[i * 3], values[i * 3 + 1], values[i * 3 + 2]));
        }

        private static void ReadRiff(byte[] values, List<Swatch> list)
        {
            if (values.Length < 12 || !values.AsSpan(8, 4).SequenceEqual("PAL "u8)) throw new InvalidDataException("Invalid RIFF palette.");
            for (int i = 12; i <= values.Length - 8;)
            {
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(values.AsSpan(i + 4, 4));
                if (size > values.Length - i - 8) throw new InvalidDataException("Truncated RIFF palette.");
                if (values.AsSpan(i, 4).SequenceEqual("data"u8) && size >= 4)
                {
                    int count = BinaryPrimitives.ReadUInt16LittleEndian(values.AsSpan(i + 10, 2));
                    if (4 + count * 4 > size) throw new InvalidDataException("Truncated RIFF color entries.");
                    for (int j = 0; j < count; j++)
                    {
                        int p = i + 12 + j * 4;
                        Add(list, Color.FromArgb(values[p], values[p + 1], values[p + 2]));
                    }
                    return;
                }
                i += 8 + (int)size + ((int)size & 1);
            }
        }

        private static ZipArchiveEntry FindEntry(ZipArchive zip, string name)
        {
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry == null || entry.Length > MaxBytes) throw new InvalidDataException("Palette archive has no valid " + name + ".");
            return entry;
        }

        private static string ReadKrita(Stream input, List<Swatch> list)
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            using var entry = FindEntry(zip, "colorset.xml").Open();
            using var reader = XmlReader.Create(entry, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = MaxBytes });
            var root = XDocument.Load(reader).Root;
            if (root == null) return null;
            foreach (var swatch in root.Descendants().Where(e => e.Name.LocalName == "ColorSetEntry"))
            {
                string name = (string)swatch.Attribute("name") ?? "";
                foreach (var model in swatch.Elements())
                {
                    double Value(string key) => (double?)model.Attribute(key) ?? 0;
                    Color? color = model.Name.LocalName switch
                    {
                        "sRGB" or "RGB" => Rgb(Value("r"), Value("g"), Value("b")),
                        "CMYK" => Cmyk(Value("c"), Value("m"), Value("y"), Value("k")),
                        "Lab" => Lab(Value("L"), Value("a"), Value("b")),
                        "Gray" => Gray(Value("g")),
                        _ => null
                    };
                    if (color.HasValue) Add(list, color.Value, name);
                }
            }
            return (string)root.Attribute("name");
        }

        private static string ReadProcreate(Stream input, List<Swatch> list)
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            using var entry = FindEntry(zip, "Swatches.json").Open();
            using var json = JsonDocument.Parse(entry);
            string title = null;
            var root = json.RootElement;
            IEnumerable<JsonElement> palettes = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToArray() : new[] { root };
            foreach (var palette in palettes)
            {
                if (palette.ValueKind != JsonValueKind.Object || !palette.TryGetProperty("swatches", out var swatches)) continue;
                if (palette.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String) title ??= name.GetString();
                foreach (var v in swatches.EnumerateArray())
                {
                    if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty("hue", out var h)
                        || !v.TryGetProperty("saturation", out var s) || !v.TryGetProperty("brightness", out var b)) continue;
                    Add(list, Hsv(h.GetDouble(), s.GetDouble(), b.GetDouble(),
                        v.TryGetProperty("alpha", out var alpha) ? alpha.GetDouble() : 1));
                }
            }
            return title;
        }

        internal static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";
        private static string SingleLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ');

        internal static void Save(string path, string name, IReadOnlyList<Swatch> list, bool overwrite)
        {
            if (list.Count == 0 || list.Count > MaxColors) throw new InvalidDataException("Palette has an invalid number of colors.");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), ".paintclone-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                if (ext is ".ase" or ".aco" or ".act")
                {
                    using var output = File.Create(temp);
                    WriteBinary(output, ext, name, list);
                }
                else
                {
                    string content = ext switch
                    {
                        ".json" => JsonSerializer.Serialize(new { name, colors = list.Select(s => new { name = s.Name, hex = Hex(s.Color) }) },
                            new JsonSerializerOptions { WriteIndented = true }),
                        ".gpl" => $"GIMP Palette\nName: {SingleLine(name)}\nColumns: 12\n#\n" + string.Join("\n", list.Select(s => $"{s.Color.R} {s.Color.G} {s.Color.B}\t{SingleLine(s.Name)}")),
                        ".pal" => $"JASC-PAL\n0100\n{list.Count}\n" + string.Join("\n", list.Select(s => $"{s.Color.R} {s.Color.G} {s.Color.B}")),
                        ".txt" => $"; Paint.NET Palette File: {SingleLine(name)}\n; Color Format - AARRGGBB\n" + string.Join("\n", list.Select(s => unchecked((uint)s.Color.ToArgb()).ToString("X8"))),
                        ".hex" => string.Join("\n", list.Select(s => Hex(s.Color))),
                        ".css" => ":root {\n" + string.Join("\n", list.Select((s, i) => $"  --swatch-{i + 1}: {Hex(s.Color)};")) + "\n}",
                        ".csv" => "name,hex\n" + string.Join("\n", list.Select(s => "\"" + SingleLine(s.Name).Replace("\"", "\"\"") + "\"," + Hex(s.Color))),
                        _ => throw new InvalidDataException("Choose JSON, TXT, GPL, PAL, HEX, CSS, CSV, ASE, ACO, or ACT.")
                    };
                    File.WriteAllText(temp, content + "\n", new UTF8Encoding(false));
                }
                File.Move(temp, path, overwrite);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static void Put16(Stream output, int value)
        {
            Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, checked((ushort)value)); output.Write(b);
        }
        private static void Put32(Stream output, int value)
        {
            Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, value); output.Write(b);
        }

        private static void WriteBinary(Stream output, string ext, string name, IReadOnlyList<Swatch> list)
        {
            if (ext == ".act")
            {
                if (list.Count > 256) throw new InvalidDataException("ACT can store up to 256 colors.");
                int transparent = -1;
                for (int i = 0; i < 256; i++)
                {
                    Color c = i < list.Count ? list[i].Color : Color.Black;
                    if (c.A == 0 && transparent < 0) transparent = i;
                    output.WriteByte(c.R); output.WriteByte(c.G); output.WriteByte(c.B);
                }
                Put16(output, list.Count); Put16(output, transparent < 0 ? 65535 : transparent);
                return;
            }
            if (ext == ".aco")
            {
                for (int version = 1; version <= 2; version++)
                {
                    Put16(output, version); Put16(output, list.Count);
                    foreach (var item in list)
                    {
                        Color c = item.Color;
                        Put16(output, 0); Put16(output, c.R * 257); Put16(output, c.G * 257); Put16(output, c.B * 257); Put16(output, 0);
                        if (version == 2)
                        {
                            string label = item.Name + "\0";
                            Put32(output, label.Length); output.Write(Encoding.BigEndianUnicode.GetBytes(label));
                        }
                    }
                }
                return;
            }

            output.Write("ASEF"u8);
            Put16(output, 1); Put16(output, 0); Put32(output, list.Count + 2);
            Block(0xC001, name);
            foreach (var item in list) Block(1, item.Name, item.Color);
            Put16(output, 0xC002); Put32(output, 0);

            void Block(int type, string label, Color? color = null)
            {
                byte[] data = Encoding.BigEndianUnicode.GetBytes(label + "\0");
                Put16(output, type); Put32(output, data.Length + 2 + (color.HasValue ? 18 : 0));
                Put16(output, data.Length / 2); output.Write(data);
                if (!color.HasValue) return;
                output.Write("RGB "u8);
                Put32(output, BitConverter.SingleToInt32Bits(color.Value.R / 255f));
                Put32(output, BitConverter.SingleToInt32Bits(color.Value.G / 255f));
                Put32(output, BitConverter.SingleToInt32Bits(color.Value.B / 255f));
                Put16(output, 2);
            }
        }
    }
}
