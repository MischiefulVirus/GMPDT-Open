// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gmpdt.Codecs;

namespace PaintClone;

/// <summary>
/// Description of one codec as declared in a package manifest. The host
/// cross-checks every field against the codec the plugin assembly actually
/// exposes; a mismatch prevents the package from loading.
/// </summary>
internal sealed record CodecPackageCodec(
    string Id, string DisplayName, string[] Extensions, string[] ExportExtensions,
    bool CanDecode, bool CanEncode, string Alpha, string ConversionNote, int Priority = 0);

/// <summary>Parsed, validated contents of a package's manifest.json (schemaVersion 2).</summary>
internal sealed record CodecPackageManifest(
    string Id, string Name, string Version, string Publisher, string License,
    string CodecApi, string EntryAssembly, CodecPackageCodec[] Codecs,
    IReadOnlyDictionary<string, string> Files, string PublisherId = "", string MinGmpdtVersion = "");

internal sealed record InstalledCodecPackage(CodecPackageManifest Manifest, string Directory);

/// <summary>One pre-2.0 manifest-only pack found in the old install location.</summary>
internal sealed record LegacyManifestInfo(string Path, string Name, string[] CodecIds);

/// <summary>
/// Reads, validates and installs .gmpdtcodecs packages. A package is a ZIP
/// archive containing manifest.json plus the plugin's actual managed and
/// native binaries. Validation happens before anything is extracted into
/// its final location, and every payload file must be listed in the
/// manifest with a matching SHA-256 hash:
/// - entry names are relative, separator-normalized and traversal-free;
/// - duplicate entries, symlinks and non-allowlisted extensions are rejected;
/// - entry count, per-file and total uncompressed sizes are capped;
/// - the codec API version must be compatible with the host SDK.
/// </summary>
internal static class CodecPackageIO
{
    internal const string Extension = ".gmpdtcodecs";
    internal const int MaxPackageBytes = 128 * 1024 * 1024;
    internal const int MaxEntries = 512;
    internal const int MaxFileBytes = 64 * 1024 * 1024;
    internal const long MaxTotalBytes = 256L * 1024 * 1024;
    private static readonly string[] AllowedExtensions =
        { ".dll", ".so", ".dylib", ".exe", ".json", ".txt", ".md", ".pdb", ".xml" };
    private static readonly Regex PluginIdPattern = new("^[a-z0-9][a-z0-9.-]{0,62}$", RegexOptions.Compiled);
    private static readonly Regex CodecIdPattern = new("^([a-z][a-z0-9_-]{0,31}|[a-z][a-z0-9-]{1,40}\\.[a-z][a-z0-9_-]{0,30})$", RegexOptions.Compiled);
    private static readonly Regex PublisherIdPattern = new("^[a-z][a-z0-9-]{0,40}$", RegexOptions.Compiled);
    /// <summary>This host build's GMPDT version for package compatibility checks.</summary>
    internal const string HostVersion = "2.0.0";
    private static readonly Regex ExtensionPattern = new(@"^\.[a-z0-9]{1,10}$", RegexOptions.Compiled);
    private static readonly Regex VersionPattern = new(@"^\d+\.\d+\.\d+$", RegexOptions.Compiled);
    private static readonly Regex Sha256Pattern = new("^[0-9a-f]{64}$", RegexOptions.Compiled);
    private static readonly Regex EntryAssemblyPattern = new(@"^[A-Za-z0-9][A-Za-z0-9._-]*\.dll$", RegexOptions.Compiled);
    internal static readonly CodecLimits Limits = CodecLimits.Default;

    /// <summary>Reads only the manifest for an install-confirmation preview. Full validation happens in <see cref="Install"/>.</summary>
    internal static CodecPackageManifest ReadManifestPreview(string packagePath)
    {
        if (!string.Equals(Path.GetExtension(packagePath), Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .gmpdtcodecs codec package (a ZIP containing manifest.json and the codec binaries). Manifest-only files are no longer supported.");
        using var archive = ZipFile.OpenRead(packagePath);
        var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName, "manifest.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Codec package has no manifest.json at its root.");
        return ParseManifest(ReadBounded(entry, 256 * 1024));
    }

    internal static InstalledCodecPackage Install(string packagePath, string root, bool replaceSameVersion = false)
    {
        if (!string.Equals(Path.GetExtension(packagePath), Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .gmpdtcodecs codec package.");
        var file = new FileInfo(packagePath);
        if (!file.Exists || file.Length < 1 || file.Length > MaxPackageBytes)
            throw new InvalidDataException("Codec package is missing or exceeds the package size limit.");

        Directory.CreateDirectory(root);
        string staging = Path.Combine(root, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var manifest = ExtractVerified(packagePath, staging);
            var pluginDir = Path.Combine(root, manifest.Id);
            var destDir = Path.Combine(pluginDir, manifest.Version);
            if (Directory.Exists(destDir) && !replaceSameVersion)
            {
                var existing = ReadInstalledManifests(root)
                    .FirstOrDefault(p => p.Manifest.Id == manifest.Id);
                if (existing != null)
                    throw new InvalidOperationException(
                        $"Version {manifest.Version} of '{manifest.Name}' is already installed. Publish a newer version to update.");
            }
            var installedSameId = ReadInstalledManifests(root)
                .FirstOrDefault(p => p.Manifest.Id == manifest.Id);
            if (installedSameId != null && CompareVersions(installedSameId.Manifest.Version, manifest.Version) > 0)
                throw new InvalidOperationException(
                    $"Version {installedSameId.Manifest.Version} of '{manifest.Name}' is installed; refusing to downgrade to {manifest.Version}.");
            // Codec-ID conflicts with a different installed plugin reject the install.
            foreach (var other in ReadInstalledManifests(root))
            {
                if (other.Manifest.Id == manifest.Id) continue;
                var clash = manifest.Codecs.Select(c => c.Id).Intersect(other.Manifest.Codecs.Select(c => c.Id)).FirstOrDefault();
                if (clash != null)
                    throw new InvalidOperationException(
                        $"Codec '{clash}' is already provided by '{other.Manifest.Name}'. Remove that package first.");
            }
            CommitStaged(staging, destDir, pluginDir);
            return new InstalledCodecPackage(manifest, destDir);
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
            throw;
        }
    }

    private static void CommitStaged(string staging, string destDir, string pluginDir)
    {
        Directory.CreateDirectory(pluginDir);
        string? backup = null;
        try
        {
            if (Directory.Exists(destDir))
            {
                backup = Path.Combine(pluginDir, ".old-" + Guid.NewGuid().ToString("N"));
                Directory.Move(destDir, backup);
            }
            Directory.Move(staging, destDir);
            if (backup != null)
            {
                try { Directory.Delete(backup, recursive: true); } catch { /* replaced version: best effort */ }
            }
        }
        catch
        {
            try
            {
                if (!Directory.Exists(destDir) && backup != null && Directory.Exists(backup))
                    Directory.Move(backup, destDir);
            }
            catch { }
            throw;
        }
    }

    internal static CodecPackageManifest ExtractVerified(string packagePath, string stagingDir)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        if (archive.Entries.Count < 1 || archive.Entries.Count > MaxEntries)
            throw new InvalidDataException("Codec package entry count is outside the supported range.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        byte[]? manifestBytes = null;
        var payload = new List<(string Name, ZipArchiveEntry Entry)>();
        foreach (var entry in archive.Entries)
        {
            var name = NormalizeEntryName(entry);
            if (name == null) continue; // directory entry
            if (!seen.Add(name))
                throw new InvalidDataException($"Duplicate package entry '{name}'.");
            total += entry.Length;
            if (entry.Length > MaxFileBytes || total > MaxTotalBytes)
                throw new InvalidDataException("Codec package uncompressed size exceeds the supported limits.");
            if (string.Equals(name, "manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                manifestBytes = ReadBounded(entry, 256 * 1024);
                continue;
            }
            ValidatePayloadPath(name);
            payload.Add((name, entry));
        }
        if (manifestBytes == null)
            throw new InvalidDataException("Codec package has no manifest.json at its root.");
        var manifest = ParseManifest(manifestBytes);
        WriteStagedFile(stagingDir, "manifest.json", manifestBytes);
        // Every payload file must be listed with a matching hash, and vice versa.
        if (payload.Count != manifest.Files.Count)
            throw new InvalidDataException("Package contents do not match the manifest file list.");
        foreach (var (name, entry) in payload)
        {
            if (!manifest.Files.TryGetValue(name, out var expected))
                throw new InvalidDataException($"Package entry '{name}' is not listed in the manifest.");
            var bytes = ReadBounded(entry, MaxFileBytes);
            var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Package entry '{name}' does not match its manifest SHA-256 hash.");
            WriteStagedFile(stagingDir, name, bytes);
        }
        if (!manifest.Files.ContainsKey(manifest.EntryAssembly) && payload.All(p => p.Name != manifest.EntryAssembly))
            throw new InvalidDataException("Package entry assembly is missing.");
        return manifest;
    }

    private static void WriteStagedFile(string stagingDir, string name, byte[] bytes)
    {
        var dest = Path.GetFullPath(Path.Combine(stagingDir, name.Replace('/', Path.DirectorySeparatorChar)));
        var rootFull = Path.GetFullPath(stagingDir);
        if (!dest.StartsWith(rootFull + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Package entry escapes the install directory.");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.WriteAllBytes(dest, bytes);
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length > limit) throw new InvalidDataException("Codec package entry exceeds its size limit.");
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (memory.Length + read > limit)
                throw new InvalidDataException("Codec package entry exceeds its size limit.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    /// <returns>Normalized forward-slash name, or null for a directory entry.</returns>
    internal static string? NormalizeEntryName(ZipArchiveEntry entry)
    {
        var raw = entry.FullName;
        if (string.IsNullOrEmpty(raw)) throw new InvalidDataException("Codec package contains an empty entry name.");
        if (raw.Contains('\\'))
            throw new InvalidDataException("Codec package entry names must use '/' separators.");
        // Unix symlink entries carry the file type in the high external attributes.
        uint mode = (uint)(entry.ExternalAttributes >> 16);
        if ((mode & 0xF000) == 0xA000)
            throw new InvalidDataException("Codec package must not contain symbolic links.");
        bool directory = raw.EndsWith('/');
        var name = directory ? raw.TrimEnd('/') : raw;
        if (string.IsNullOrEmpty(name) || name.StartsWith('/') || name.Contains(':'))
            throw new InvalidDataException("Codec package contains an absolute entry name.");
        foreach (var segment in name.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
                throw new InvalidDataException("Codec package contains a traversing entry name.");
        }
        return directory ? null : name;
    }

    private static void ValidatePayloadPath(string name)
    {
        var ext = Path.GetExtension(name);
        bool nativeDir = name.StartsWith("runtimes/", StringComparison.OrdinalIgnoreCase)
            && name.Contains("/native/", StringComparison.OrdinalIgnoreCase);
        if (ext.Length == 0)
        {
            if (!nativeDir)
                throw new InvalidDataException($"Package entry '{name}' has no recognised extension.");
            return;
        }
        if (!AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException($"Package entry '{name}' has a disallowed extension.");
    }

    internal static CodecPackageManifest ParseManifest(byte[] bytes)
    {
        try
        {
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 6 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Bad();
            var allowed = new HashSet<string>(StringComparer.Ordinal)
                { "schemaVersion", "id", "name", "version", "publisher", "publisherId", "license", "codecApi", "entryAssembly", "codecs", "files", "minGmpdtVersion" };
            foreach (var prop in root.EnumerateObject())
                if (!allowed.Contains(prop.Name)) throw Bad();
            if (root.GetProperty("schemaVersion").GetRawText() != "2") throw Bad();
            string id = RequiredString(root, "id", 64);
            if (!PluginIdPattern.IsMatch(id) || id.Contains("..") || id.EndsWith('.')) throw Bad();
            string name = RequiredString(root, "name", 80);
            ValidateDisplayName(name);
            string version = RequiredString(root, "version", 24);
            if (!VersionPattern.IsMatch(version)) throw Bad();
            string publisher = OptionalString(root, "publisher", 80);
            string publisherId = OptionalString(root, "publisherId", 41);
            if (publisherId.Length > 0 && !PublisherIdPattern.IsMatch(publisherId)) throw Bad();
            string minVersion = OptionalString(root, "minGmpdtVersion", 24);
            if (minVersion.Length > 0 && !VersionPattern.IsMatch(minVersion)) throw Bad();
            if (minVersion.Length > 0 && CompareVersions(HostVersion, minVersion) < 0)
                throw new InvalidDataException(
                    $"This package requires GMPDT {minVersion} or later. This build is GMPDT {HostVersion} — update GMPDT, or install a package version made for this release.");
            string license = OptionalString(root, "license", 80);
            string api = RequiredString(root, "codecApi", 16);
            if (!CodecSdk.IsCompatible(api))
                throw new InvalidDataException(
                    $"Codec API '{api}' is not compatible with this GMPDT build (requires major {CodecSdk.Major}).");
            string entry = RequiredString(root, "entryAssembly", 128);
            if (!EntryAssemblyPattern.IsMatch(entry)) throw Bad();
            var codecs = ParseCodecs(root, publisherId);
            var files = ParseFiles(root);
            return new CodecPackageManifest(id, name.Trim(), version, publisher, license, api, entry, codecs, files, publisherId, minVersion);
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid codec package manifest.", ex); }

        static InvalidDataException Bad() => new("Invalid codec package manifest (schemaVersion 2 required).");
    }

    private static CodecPackageCodec[] ParseCodecs(JsonElement root, string publisherId = "")
    {
        if (!root.TryGetProperty("codecs", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() < 1 || list.GetArrayLength() > 64)
            throw new InvalidDataException("Invalid codec package manifest codecs.");
        var allowed = new HashSet<string>(StringComparer.Ordinal)
            { "id", "displayName", "extensions", "exportExtensions", "canDecode", "canEncode", "alpha", "conversionNote", "priority" };
        var result = new List<CodecPackageCodec>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid codec descriptor.");
            foreach (var prop in item.EnumerateObject())
                if (!allowed.Contains(prop.Name)) throw new InvalidDataException("Invalid codec descriptor field.");
            string cid = RequiredString(item, "id", 80);
            if (!CodecIdPattern.IsMatch(cid) || !seen.Add(cid))
                throw new InvalidDataException("Invalid or duplicate codec ID in package manifest.");
            // Namespace ownership: namespaced IDs must belong to the declared
            // publisher; bare IDs are the reserved official set and may only
            // be claimed by the official publisher (or pre-publisherId packs).
            var ns = CodecIdentity.NamespaceOf(cid);
            if (ns != null)
            {
                if (publisherId.Length == 0 || !string.Equals(ns, publisherId, StringComparison.Ordinal))
                    throw new InvalidDataException($"Codec ID '{cid}' namespace does not match the package publisherId '{publisherId}'.");
            }
            else if (publisherId.Length > 0 && publisherId != "gmpdt")
            {
                throw new InvalidDataException($"Codec ID '{cid}' is a reserved official ID and cannot be claimed by publisher '{publisherId}'. Use a namespaced ID such as '{publisherId}.{cid}'.");
            }
            string display = RequiredString(item, "displayName", 80);
            var exts = StringArray(item, "extensions", required: true);
            if (exts.Length < 1 || exts.Any(e => !ExtensionPattern.IsMatch(e)) || exts.Distinct(StringComparer.Ordinal).Count() != exts.Length)
                throw new InvalidDataException("Invalid codec extensions in package manifest.");
            var exportExts = StringArray(item, "exportExtensions", required: false);
            if (exportExts.Any(e => !ExtensionPattern.IsMatch(e)) || !exportExts.All(exts.Contains))
                throw new InvalidDataException("Invalid codec exportExtensions in package manifest.");
            bool canDecode = Bool(item, "canDecode"), canEncode = Bool(item, "canEncode");
            if (!canDecode && !canEncode) throw new InvalidDataException("Codec must decode or encode.");
            if (canEncode && exportExts.Length == 0) exportExts = exts;
            if (!canEncode && exportExts.Length > 0) throw new InvalidDataException("Import-only codec declares exportExtensions.");
            string alpha = OptionalString(item, "alpha", 32);
            if (alpha.Length == 0) alpha = "preserve";
            if (alpha is not ("preserve" or "compositeOnWhite")) throw new InvalidDataException("Invalid codec alpha handling.");
            string note = OptionalString(item, "conversionNote", 300);
            int priority = 0;
            if (item.TryGetProperty("priority", out var prio))
            {
                if (prio.ValueKind != JsonValueKind.Number || !prio.TryGetInt32(out priority) || priority < -100 || priority > 100)
                    throw new InvalidDataException("Invalid codec priority in package manifest.");
            }
            result.Add(new CodecPackageCodec(cid, display, exts, exportExts, canDecode, canEncode, alpha, note, priority));
        }
        return result.ToArray();
    }

    private static IReadOnlyDictionary<string, string> ParseFiles(JsonElement root)
    {
        if (!root.TryGetProperty("files", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() < 1 || list.GetArrayLength() > MaxEntries)
            throw new InvalidDataException("Invalid codec package manifest files.");
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 2)
                throw new InvalidDataException("Invalid codec package file entry.");
            string path = RequiredString(item, "path", 300);
            string sha = RequiredString(item, "sha256", 64);
            if (path.Contains('\\') || path.StartsWith('/') || path.Contains(':')
                || path.Split('/').Any(s => s.Length == 0 || s == "." || s == "..")
                || string.Equals(path, "manifest.json", StringComparison.OrdinalIgnoreCase)
                || !Sha256Pattern.IsMatch(sha) || !map.TryAdd(path, sha.ToLowerInvariant()))
                throw new InvalidDataException("Invalid codec package file entry.");
        }
        return map;
    }

    private static string RequiredString(JsonElement obj, string name, int max)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"Invalid codec package manifest field '{name}'.");
        var s = v.GetString()!;
        if (s.Length < 1 || s.Length > max) throw new InvalidDataException($"Invalid codec package manifest field '{name}'.");
        return s;
    }

    private static string OptionalString(JsonElement obj, string name, int max)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return "";
        if (v.ValueKind != JsonValueKind.String) throw new InvalidDataException($"Invalid codec package manifest field '{name}'.");
        var s = v.GetString()!;
        if (s.Length > max) throw new InvalidDataException($"Invalid codec package manifest field '{name}'.");
        return s;
    }

    private static bool Bool(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException($"Invalid codec package manifest field '{name}'.");
        return v.GetBoolean();
    }

    private static string[] StringArray(JsonElement obj, string name, bool required)
    {
        if (!obj.TryGetProperty(name, out var v))
            return required ? throw new InvalidDataException($"Invalid codec package manifest field '{name}'.") : Array.Empty<string>();
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > 32)
            throw new InvalidDataException($"Invalid codec package manifest field '{name}'.");
        return v.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw new InvalidDataException("Invalid codec package manifest array.")).ToArray();
    }

    private static void ValidateDisplayName(string name)
    {
        bool hasAlnum = false;
        foreach (var rune in name.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune)) { hasAlnum = true; continue; }
            var category = Rune.GetUnicodeCategory(rune);
            if (category is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark
                or System.Globalization.UnicodeCategory.EnclosingMark) continue;
            if (!rune.IsAscii || !" _.,'()+#&-".Contains((char)rune.Value)) throw new InvalidDataException("Invalid codec package name.");
        }
        if (!hasAlnum) throw new InvalidDataException("Invalid codec package name.");
    }

    internal static InstalledCodecPackage[] ReadInstalledManifests(string root)
    {
        var result = new List<InstalledCodecPackage>();
        if (!Directory.Exists(root)) return result.ToArray();
        foreach (var pluginDir in Directory.EnumerateDirectories(root))
        {
            if (Path.GetFileName(pluginDir).StartsWith('.')) continue;
            InstalledCodecPackage? best = null;
            foreach (var versionDir in Directory.EnumerateDirectories(pluginDir))
            {
                var manifestPath = Path.Combine(versionDir, "manifest.json");
                if (!File.Exists(manifestPath)) continue;
                try
                {
                    var m = ParseManifest(File.ReadAllBytes(manifestPath));
                    var candidate = new InstalledCodecPackage(m, versionDir);
                    if (best == null || CompareVersions(m.Version, best.Manifest.Version) > 0) best = candidate;
                }
                catch { /* skip unreadable installs; registry surfaces load errors separately */ }
            }
            if (best != null) result.Add(best);
        }
        return result.OrderBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.').Select(int.Parse).ToArray();
        var pb = b.Split('.').Select(int.Parse).ToArray();
        for (int i = 0; i < 3; i++)
        {
            int c = pa[i].CompareTo(pb[i]);
            if (c != 0) return c;
        }
        return 0;
    }

    internal static string HostRid => OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
}

/// <summary>One codec vended by a plugin worker process, with its manifest descriptor.</summary>
internal sealed record LoadedCodec(CodecPackageCodec Descriptor, string PackageName, CodecWorkerClient Client);
internal sealed record LoadedPlugin(InstalledCodecPackage Package, CodecWorkerClient Client);

/// <summary>
/// Host registry for modular codec packages. The base application contains
/// no optional codec implementations: every non-standard format comes from
/// an installed package that the user explicitly installed (and can remove
/// or update independently). Plugins load lazily, an unloadable plugin is
/// isolated and reported instead of breaking the host, and removal/update
/// unloads its collectible load context.
/// </summary>
internal sealed class CodecPluginRegistry : IDisposable
{
    private readonly string? _root;
    private readonly object _gate = new();
    private InstalledCodecPackage[]? _installed;
    private bool _loaded;
    private readonly Dictionary<string, LoadedPlugin> _plugins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LoadedCodec> _codecs = new(StringComparer.Ordinal);
    private string[] _loadErrors = Array.Empty<string>();

    internal volatile bool StartupDisabled;
    private const int MaxPacks = 32;

    internal CodecPluginRegistry(string? root) => _root = root;

    private static readonly Lazy<CodecPluginRegistry> DefaultInstance = new(() =>
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new CodecPluginRegistry(string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "GMPDT", "CodecPlugins"));
    });
    internal static CodecPluginRegistry Default => DefaultInstance.Value;

    internal string[] LoadErrors { get { lock (_gate) return _loadErrors.ToArray(); } }
    internal bool IsAvailable(string id) => GetCodec(id) != null;

    internal InstalledCodecPackage[] List()
    {
        lock (_gate)
        {
            if (_installed == null) RefreshInstalledLocked();
            return _installed!.ToArray();
        }
    }

    internal InstalledCodecPackage Install(string packagePath, bool replaceSameVersion = false)
    {
        if (_root == null) throw new IOException("Your local settings folder is unavailable.");
        if (StartupDisabled) throw new InvalidOperationException("Open GMPDT normally to install codec packages.");
        // Validate (and load-test against the staged copy inside Install's
        // caller-visible flow) by installing, then loading; a load failure
        // rolls the install back out.
        var installed = CodecPackageIO.Install(packagePath, _root, replaceSameVersion);
        lock (_gate)
        {
            UnloadPluginLocked(installed.Manifest.Id);
            _installed = null; _loaded = false;
        }
        try
        {
            EnsureLoaded();
            lock (_gate)
            {
                if (!installed.Manifest.Codecs.All(c => _codecs.ContainsKey(c.Id)))
                {
                    var detail = string.Join(" ", _loadErrors);
                    throw new InvalidOperationException("Codec package failed to load and was rolled back. " + detail);
                }
            }
        }
        catch
        {
            try { Remove(installed.Manifest.Id); } catch { }
            throw;
        }
        return installed;
    }

    /// <summary>Default directory where pre-2.0 manifest-only packs were installed.</summary>
    internal static string DefaultLegacyRoot()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "GMPDT", "ImageCodecPacks");
    }

    /// <summary>
    /// Finds manifest-only (schemaVersion 1) packs left by GMPDT 1.x in the
    /// old install directory. These no longer enable anything (the base app
    /// contains no optional codecs); detection is read-only.
    /// </summary>
    internal static LegacyManifestInfo[] DetectLegacyManifests(string oldRoot)
    {
        var result = new List<LegacyManifestInfo>();
        if (string.IsNullOrEmpty(oldRoot) || !Directory.Exists(oldRoot)) return result.ToArray();
        foreach (var path in Directory.EnumerateFiles(oldRoot, "*" + CodecPackageIO.Extension))
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllBytes(path));
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                if (!root.TryGetProperty("schemaVersion", out var sv) || sv.GetRawText() != "1") continue;
                string name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : Path.GetFileName(path);
                string[] codecs = root.TryGetProperty("codecs", out var c) && c.ValueKind == JsonValueKind.Array
                    ? c.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray()
                    : Array.Empty<string>();
                result.Add(new LegacyManifestInfo(path, name, codecs));
            }
            catch { /* unreadable legacy file: skip, never touch it */ }
        }
        return result.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// Migrates one detected legacy manifest to a modular package: the
    /// replacement is preview-checked (it must provide every codec the old
    /// manifest enabled), installed through the normal validated path, and
    /// only then is the old manifest file deleted. Any failure before the
    /// install commits leaves the old installation untouched. Nothing is
    /// downloaded or executed beyond the user-chosen replacement package.
    /// </summary>
    internal InstalledCodecPackage MigrateLegacyManifest(LegacyManifestInfo legacy, string replacementPackagePath)
    {
        var preview = CodecPackageIO.ReadManifestPreview(replacementPackagePath);
        var missing = legacy.CodecIds
            .Where(id => preview.Codecs.All(c => c.Id != id)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException(
                $"Replacement package does not provide codec(s) {string.Join(", ", missing)} from '{legacy.Name}'; the legacy pack was kept.");
        var installed = Install(replacementPackagePath);
        File.Delete(legacy.Path);
        return installed;
    }

    /// <summary>
    /// Shuts down every running codec worker and releases plugin files.
    /// Loaded state is cleared, so the registry remains usable (workers
    /// restart lazily on next use). Used at app shutdown and by tests that
    /// delete temporary install directories.
    /// </summary>
    /// <summary>Shuts down all workers; the registry remains usable afterwards (workers restart lazily).</summary>
    public void Dispose() => ShutdownWorkers();

    internal void ShutdownWorkers()
    {
        lock (_gate)
        {
            foreach (var loaded in _plugins.Values.ToArray())
            {
                try { loaded.Client.Dispose(); } catch { }
            }
            _plugins.Clear();
            _codecs.Clear();
            _loaded = false;
        }
    }

    internal void Remove(string pluginId)
    {
        if (_root == null) throw new IOException("Your local settings folder is unavailable.");
        lock (_gate)
        {
            UnloadPluginLocked(pluginId);
            var dir = Path.Combine(_root, pluginId);
            _installed = null; _loaded = false;
            // A collectible context releases its files asynchronously and may
            // hold locks briefly. Rename the directory aside first (the
            // registry ignores dot-prefixed names), then delete best-effort;
            // an orphaned directory is inert and cleaned up on a later pass.
            var target = dir;
            if (Directory.Exists(dir))
            {
                var orphan = Path.Combine(_root, ".removing-" + Guid.NewGuid().ToString("N"));
                try { Directory.Move(dir, orphan); target = orphan; } catch { /* fall back to deleting in place */ }
            }
            for (int attempt = 0; attempt < 30 && Directory.Exists(target); attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                try { Directory.Delete(target, recursive: true); }
                catch (IOException) { System.Threading.Thread.Sleep(100); }
                catch (UnauthorizedAccessException) { System.Threading.Thread.Sleep(100); }
            }
        }
    }

    private void RefreshInstalledLocked()
    {
        _installed = _root == null ? Array.Empty<InstalledCodecPackage>()
            : CodecPackageIO.ReadInstalledManifests(_root).Take(MaxPacks + 1).ToArray();
        if (_installed.Length > MaxPacks)
        {
            _loadErrors = _loadErrors.Concat(new[] { "Too many codec packages are installed; extras are ignored." }).ToArray();
            _installed = _installed.Take(MaxPacks).ToArray();
        }
    }

    internal LoadedCodec? GetCodec(string? id)
    {
        if (id == null || StartupDisabled) return null;
        EnsureLoaded();
        lock (_gate) return _codecs.TryGetValue(id, out var c) ? c : null;
    }

    internal void EnsureLoaded()
    {
        lock (_gate)
        {
            if (_loaded) return;
            if (_installed == null) RefreshInstalledLocked();
            var errors = new List<string>();
            foreach (var package in _installed!)
            {
                if (_plugins.ContainsKey(package.Manifest.Id)) continue; // already loaded (e.g. after installing another package)
                try { LoadPackageLocked(package); }
                catch (Exception ex) { errors.Add($"{package.Manifest.Id}: {ex.GetType().Name}: {ex.Message}"); }
            }
            _loadErrors = errors.ToArray();
            _loaded = true;
        }
    }

    // Worker configuration (tests may tighten these per registry instance).
    internal int WorkerTimeoutMs { get; set; } = 30000;
    internal int WorkerMemoryMb { get; set; } = 1024;

    internal static string ResolveWorkerExe()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "GMPDT.CodecWorker.exe" : "GMPDT.CodecWorker"),
            Path.Combine(Path.GetDirectoryName(typeof(CodecPluginRegistry).Assembly.Location) ?? AppContext.BaseDirectory,
                OperatingSystem.IsWindows() ? "GMPDT.CodecWorker.exe" : "GMPDT.CodecWorker"),
        };
        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
    }

    /// <summary>OS enforcement level of a plugin's running worker (for UI/tests).</summary>
    internal string SandboxLevelFor(string pluginId)
    {
        lock (_gate) return _plugins.TryGetValue(pluginId, out var l) ? l.Client.SandboxLevel : "not-loaded";
    }

    internal string SandboxStatusFor(string pluginId)
    {
        lock (_gate) return _plugins.TryGetValue(pluginId, out var l)
            ? l.Client.SandboxLevel + (l.Client.SandboxWarning != null ? " [" + l.Client.SandboxWarning + "]" : "")
            : "not-loaded";
    }

    private void LoadPackageLocked(InstalledCodecPackage package)
    {
        // Plugin code is loaded and executed only inside the worker process.
        CodecWorkerClient? client = null;
        try
        {
            var entryPath = Path.GetFullPath(Path.Combine(package.Directory, package.Manifest.EntryAssembly));
            if (!File.Exists(entryPath)) throw new InvalidDataException("Plugin entry assembly is missing.");
            client = new CodecWorkerClient(package, ResolveWorkerExe(), WorkerTimeoutMs, WorkerMemoryMb);
            var codecs = client.ListCodecs();
            ValidateDescriptors(package, codecs);
            var loaded = new LoadedPlugin(package, client);
            _plugins[package.Manifest.Id] = loaded;
            foreach (var codec in codecs)
            {
                var descriptor = package.Manifest.Codecs.Single(c => c.Id == codec.Id);
                _codecs[codec.Id] = new LoadedCodec(descriptor, package.Manifest.Name, client);
            }
            if (client.SandboxWarning != null)
                _loadWarnings.Add($"{package.Manifest.Id}: {client.SandboxWarning}");
        }
        catch
        {
            client?.Dispose();
            throw;
        }
    }

    private readonly List<string> _loadWarnings = new();

    private void ValidateDescriptors(InstalledCodecPackage package, IReadOnlyList<WorkerCodecInfo> codecs)
    {
        if (codecs.Count != package.Manifest.Codecs.Length)
            throw new InvalidDataException("Plugin codec list does not match its manifest.");
        foreach (var codec in codecs)
        {
            var d = package.Manifest.Codecs.FirstOrDefault(c => c.Id == codec.Id)
                ?? throw new InvalidDataException($"Plugin codec '{codec.Id}' is not declared in its manifest.");
            if (!string.Equals(d.DisplayName, codec.DisplayName, StringComparison.Ordinal)
                || !d.Extensions.SequenceEqual(codec.Extensions, StringComparer.Ordinal)
                || !d.ExportExtensions.SequenceEqual(codec.ExportExtensions, StringComparer.Ordinal)
                || d.CanDecode != codec.CanDecode || d.CanEncode != codec.CanEncode
                || !string.Equals(d.Alpha, codec.Alpha, StringComparison.Ordinal)
                || !string.Equals(d.ConversionNote ?? "", codec.ConversionNote ?? "", StringComparison.Ordinal))
                throw new InvalidDataException($"Plugin codec '{codec.Id}' descriptor does not match its manifest.");
            if (_codecs.ContainsKey(codec.Id))
                throw new InvalidDataException($"Codec '{codec.Id}' conflicts with another installed package.");
        }
    }

    private void UnloadPluginLocked(string pluginId)
    {
        if (!_plugins.TryGetValue(pluginId, out var loaded)) return;
        foreach (var id in _codecs.Where(kv => ReferenceEquals(kv.Value.Client, loaded.Client)).Select(kv => kv.Key).ToArray())
            _codecs.Remove(id);
        _plugins.Remove(pluginId);
        loaded.Client.Dispose();
    }

    internal string? ReaderFor(string path)
    {
        if (ImageCodecs.CanOpen(path)) return null;
        var ext = Path.GetExtension(path);
        if (ext.Length == 0) return null;
        EnsureLoaded();
        lock (_gate)
        {
            // Multiple codecs may claim one extension; the highest-priority
            // loaded codec wins (ties broken deterministically by package
            // name, then codec ID). Export remains explicit: the export
            // dialog lists every codec, so users choose there directly.
            var best = _codecs.Values
                .Where(c => c.Descriptor.CanDecode
                    && c.Descriptor.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(c => c.Descriptor.Priority)
                .ThenBy(c => c.PackageName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Descriptor.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (best != null) return best.Descriptor.Id;
            // Installed but not (successfully) loaded: still claim the
            // extension so callers surface "install/enable the package"
            // instead of falling through to the standard saver.
            foreach (var pkg in (_installed ?? Array.Empty<InstalledCodecPackage>()))
                foreach (var codec in pkg.Manifest.Codecs.OrderByDescending(c => c.Priority))
                    if (codec.CanDecode && codec.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                        return codec.Id;
        }
        return null;
    }

    /// <summary>All loaded codecs claiming an extension, in resolution priority order.</summary>
    internal LoadedCodec[] CodecsForExtension(string extension)
    {
        if (StartupDisabled || string.IsNullOrEmpty(extension)) return Array.Empty<LoadedCodec>();
        var ext = extension.StartsWith('.') ? extension : "." + extension;
        EnsureLoaded();
        lock (_gate)
        {
            return _codecs.Values
                .Where(c => c.Descriptor.CanDecode
                    && c.Descriptor.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(c => c.Descriptor.Priority)
                .ThenBy(c => c.PackageName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Descriptor.Id, StringComparer.Ordinal)
                .ToArray();
        }
    }

    internal LoadedCodec? CodecForExtension(string path) => GetCodec(ReaderFor(path));

    internal bool Enabled(string? reader) => reader != null && !StartupDisabled && GetCodec(reader) != null;

    internal string[] Patterns()
    {
        if (StartupDisabled) return Array.Empty<string>();
        EnsureLoaded();
        lock (_gate)
        {
            return _codecs.Values.Where(c => c.Descriptor.CanDecode)
                .SelectMany(c => c.Descriptor.Extensions)
                .Where(e => ReaderFor("image" + e) != null)
                .SelectMany(e => new[] { "*" + e, "*" + e.ToUpperInvariant() }).ToArray();
        }
    }

    internal LoadedCodec[] ExportCodecs()
    {
        if (StartupDisabled) return Array.Empty<LoadedCodec>();
        EnsureLoaded();
        lock (_gate)
            return _codecs.Values.Where(c => c.Descriptor.CanEncode).OrderBy(c => c.Descriptor.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal CodecImage Decode(string codecId, ReadOnlyMemory<byte> bytes)
    {
        var loaded = GetCodec(codecId) ?? throw new NotSupportedException("Codec is not installed.");
        if (!loaded.Descriptor.CanDecode) throw new NotSupportedException("Codec is import-only in reverse: it cannot decode.");
        CodecPackageIO.Limits.ValidateInput(bytes);
        var image = loaded.Client.Decode(codecId, bytes, CodecPackageIO.Limits);
        // Enforce host limits regardless of plugin leniency.
        CodecPackageIO.Limits.PixelCount(image.Width, image.Height);
        return image;
    }

    internal byte[] Encode(string codecId, CodecImage image)
    {
        var loaded = GetCodec(codecId) ?? throw new NotSupportedException("Codec is not installed.");
        if (!loaded.Descriptor.CanEncode) throw new NotSupportedException("This codec supports import only.");
        var bytes = loaded.Client.Encode(codecId, image, CodecPackageIO.Limits);
        CodecPackageIO.Limits.ValidateEncoded(bytes);
        return bytes;
    }

    internal void ValidateSize(string codecId, int width, int height)
    {
        var loaded = GetCodec(codecId) ?? throw new NotSupportedException("Codec is not installed.");
        loaded.Client.ValidateSize(codecId, width, height);
    }
}

/// <summary>Bitmap &lt;-&gt; RGBA conversion at the host/plugin boundary.</summary>
internal static class CodecBitmapBridge
{
    internal static CodecImage ToRgba(System.Drawing.Bitmap bitmap)
    {
        var argb = Px.Get(bitmap);
        var rgba = new byte[argb.Length * 4];
        for (int i = 0, o = 0; i < argb.Length; i++, o += 4)
        {
            int p = argb[i];
            rgba[o] = (byte)(p >> 16);
            rgba[o + 1] = (byte)(p >> 8);
            rgba[o + 2] = (byte)p;
            rgba[o + 3] = (byte)(p >> 24);
        }
        return new CodecImage(bitmap.Width, bitmap.Height, rgba, CodecLimits.Default);
    }

    internal static System.Drawing.Bitmap ToBitmap(CodecImage image)
    {
        var argb = new int[image.Width * image.Height];
        for (int i = 0, o = 0; i < argb.Length; i++, o += 4)
            argb[i] = unchecked((int)((uint)image.Rgba[o + 3] << 24 | (uint)image.Rgba[o] << 16 | (uint)image.Rgba[o + 1] << 8 | image.Rgba[o + 2]));
        var bitmap = Px.Make(image.Width, image.Height);
        try { Px.Set(bitmap, argb); return bitmap; }
        catch { bitmap.Dispose(); throw; }
    }

    internal static void CompositeOnWhite(CodecImage image)
    {
        var rgba = image.Rgba;
        for (int o = 0; o < rgba.Length; o += 4)
        {
            int a = rgba[o + 3];
            if (a == 255) continue;
            if (a == 0) { rgba[o] = 255; rgba[o + 1] = 255; rgba[o + 2] = 255; rgba[o + 3] = 255; continue; }
            int bias = 255 * (255 - a) + 127;
            rgba[o] = (byte)((rgba[o] * a + bias) / 255);
            rgba[o + 1] = (byte)((rgba[o + 1] * a + bias) / 255);
            rgba[o + 2] = (byte)((rgba[o + 2] * a + bias) / 255);
            rgba[o + 3] = 255;
        }
    }
}
