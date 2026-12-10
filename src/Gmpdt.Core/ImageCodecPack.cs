// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PaintClone;

// A pack can name audited readers. It cannot supply code, a filename, a URI, decoder arguments, or file associations.
internal sealed class ImageCodecPack
{
    internal const string Extension = ".gmpdtcodecs";
    internal const int MaxBytes = 16 * 1024;
    internal static readonly (string Id, string Description, string[] Extensions)[] Readers =
    {
        ("sgi", "SGI image", new[] { ".sgi", ".rgb", ".rgba", ".bw" }),
        ("sun", "Sun raster", new[] { ".ras", ".sun" }),
        ("xwd", "X Window Dump", new[] { ".xwd" }),
        ("wbmp", "Wireless bitmap (type 0)", new[] { ".wbmp" }),
        ("dcx", "DCX fax (first page)", new[] { ".dcx" }),
        ("avs", "AVS X image", new[] { ".avs" }),
        ("mtv", "MTV ray-tracer image", new[] { ".mtv" }),
        ("hrz", "HRZ slow-scan television image", new[] { ".hrz" }),
    };
    internal string Name { get; }
    internal IReadOnlyList<string> Codecs { get; }
    // Hash content, not a user-supplied path. Different packs can safely enable overlapping readers.
    internal string Key => Convert.ToHexString(SHA256.HashData(Encode())).ToLowerInvariant();
    internal string Description => string.Join(", ", Readers.Where(reader => Codecs.Contains(reader.Id))
        .Select(reader => reader.Description));
    private ImageCodecPack(string name, IEnumerable<string> codecs)
    {
        Name = name;
        Codecs = Array.AsReadOnly(codecs.Order(StringComparer.Ordinal).ToArray());
    }
    internal byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, name = Name, codecs = Codecs });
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
    internal static ImageCodecPack ReadFile(string path)
    {
        if (!string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .gmpdtcodecs file.");
        return Parse(ReadBoundedFile(path, MaxBytes));
    }
    internal static ImageCodecPack Parse(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is < 1 or > MaxBytes) throw new InvalidDataException("Codec packs are limited to 16 KiB.");
        try
        {
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in root.EnumerateObject())
                if (!(item.Name is "schemaVersion" or "name" or "codecs") || !keys.Add(item.Name)) throw Invalid();
            if (keys.Count != 3 || root.GetProperty("schemaVersion").GetRawText() != "1") throw Invalid();
            var nameField = root.GetProperty("name");
            if (nameField.ValueKind != JsonValueKind.String) throw Invalid();
            string name = nameField.GetString();
            if (name.Length is < 1 or > 80) throw Invalid();
            bool hasAlnum = false;
            foreach (var rune in name.EnumerateRunes())
            {
                if (Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune)) { hasAlnum = true; continue; }
                var category = Rune.GetUnicodeCategory(rune);
                if (category is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark
                    or System.Globalization.UnicodeCategory.EnclosingMark) continue;
                if (!rune.IsAscii || !" _.,'()+#&-".Contains((char)rune.Value)) throw Invalid();
            }
            if (!hasAlnum) throw Invalid();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var list = root.GetProperty("codecs");
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is < 1 or > 8) throw Invalid();
            foreach (var value in list.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.String) throw Invalid();
                string id = value.GetString();
                if (!Readers.Any(reader => reader.Id == id) || !ids.Add(id)) throw Invalid();
            }
            return new ImageCodecPack(name.Trim(' ').Normalize(NormalizationForm.FormC), ids);
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid codec pack JSON.", ex); }
        catch (InvalidOperationException ex) { throw new InvalidDataException("Invalid codec pack text.", ex); }
    }
    private static InvalidDataException Invalid() => new("Invalid codec pack. Version 1 requires a name and unique supported reader IDs, and no other fields.");
}

// Holds a snapshot for fast file pickers. Only explicit local consent writes a pack. Never scans downloads or plugin folders.
internal sealed class ImageCodecRegistry
{
    private readonly string root;
    private readonly object gate = new();
    private ImageCodecPack[] installed;
    internal volatile bool StartupDisabled;
    private const int MaxPacks = 32;
    private static readonly Lazy<ImageCodecRegistry> DefaultInstance = new(() =>
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new ImageCodecRegistry(string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "GMPDT", "ImageCodecPacks"));
    });
    internal static ImageCodecRegistry Default => DefaultInstance.Value;
    internal ImageCodecRegistry(string root) => this.root = root;
    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    private ImageCodecPack[] ReadInstalled()
    {
        var packs = new List<ImageCodecPack>();
        try
        {
            if (!Directory.Exists(root) || IsLink(root)) return Array.Empty<ImageCodecPack>();
            foreach (string path in Directory.EnumerateFiles(root, "*" + ImageCodecPack.Extension).Take(MaxPacks + 1))
            {
                if (packs.Count == MaxPacks) break;
                try
                {
                    if (IsLink(path)) continue;
                    var pack = ImageCodecPack.ReadFile(path);
                    if (string.Equals(Path.GetFileNameWithoutExtension(path), pack.Key, StringComparison.Ordinal))
                        packs.Add(pack);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return packs.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal ImageCodecPack[] List()
    {
        lock (gate) return (ImageCodecPack[])(installed ??= ReadInstalled()).Clone();
    }
    internal bool Install(ImageCodecPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        lock (gate)
        {
            if (StartupDisabled) throw new InvalidOperationException("Open GMPDT normally to enable codec packs.");
            if (root == null) throw new IOException("Your local settings folder is unavailable.");
            Directory.CreateDirectory(root);
            if (IsLink(root)) throw new IOException("Codec pack settings must use a local folder, not a link.");
            installed = ReadInstalled();
            if (installed.Any(p => p.Key == pack.Key)) return false;
            if (installed.Length >= MaxPacks) throw new InvalidOperationException("Remove a codec pack before installing another.");
            var destination = Path.Combine(root, pack.Key + ImageCodecPack.Extension);
            AtomicDocumentWrite.Write(destination, p => File.WriteAllBytes(p, pack.Encode()), overwrite: false);
            installed = ReadInstalled();
            return true;
        }
    }
    internal void Remove(ImageCodecPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        lock (gate)
        {
            if (StartupDisabled) throw new InvalidOperationException("Open GMPDT normally to manage codec packs.");
            if (!Directory.Exists(root) || IsLink(root)) throw new IOException("Codec pack settings folder is unavailable.");
            File.Delete(Path.Combine(root, pack.Key + ImageCodecPack.Extension));
            installed = ReadInstalled();
        }
    }
    internal string[] Patterns()
    {
        if (StartupDisabled) return Array.Empty<string>();
        var ids = List().SelectMany(p => p.Codecs).ToHashSet(StringComparer.Ordinal);
        return ImageCodecPack.Readers.Where(r => ids.Contains(r.Id)).SelectMany(r => r.Extensions)
            .SelectMany(e => new[] { "*" + e, "*" + e.ToUpperInvariant() }).ToArray();
    }
    internal static string ReaderFor(string path)
    {
        string ext = Path.GetExtension(path);
        foreach (var reader in ImageCodecPack.Readers)
            if (reader.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) return reader.Id;
        return null;
    }
    internal bool Enabled(string reader) => reader != null && !StartupDisabled && List().Any(p => p.Codecs.Contains(reader));
}
