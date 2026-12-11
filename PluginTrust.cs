// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace PaintClone;

internal static partial class PluginHost
{
    private const int MaxApprovals = 256;
    private const string Changed = "Approval needed. Package contents changed; review and enable this version again.";
    // Pin the reviewed files, not a package's self-reported ID or version. This is
    // version consent, not a sandbox or protection from another same-user process.
    internal static string Review(Package package)
    {
        var digest = InspectTree(package.Folder, out var manifest);
        if (manifest != package.Manifest) throw new InvalidDataException("Plugin details changed. Detect plugins and review it again.");
        return digest;
    }

    private static Dictionary<string, string> ReadPins(out bool legacy)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        legacy = false;
        if (!Directory.Exists(Root)) return result;
        RequireUnlinkedDirectory(Root);
        if (!File.Exists(Preferences)) return result;
        var document = ReadJson<JsonElement>(Preferences);
        if (document.ValueKind == JsonValueKind.Array) { legacy = true; return result; }
        if (document.ValueKind != JsonValueKind.Object) throw BadPins();
        bool hasVersion = false, hasPackages = false;
        foreach (var member in document.EnumerateObject())
        {
            if (member.Name == "version" && !hasVersion && member.Value.ValueKind == JsonValueKind.Number &&
                member.Value.TryGetInt32(out var version) && version == 2) hasVersion = true;
            else if (member.Name == "packages" && !hasPackages && member.Value.ValueKind == JsonValueKind.Object)
            {
                hasPackages = true;
                foreach (var pin in member.Value.EnumerateObject())
                {
                    string digest = pin.Value.ValueKind == JsonValueKind.String ? pin.Value.GetString() : null;
                    if (result.Count >= MaxApprovals || !TextFits(pin.Name, 96) || !PluginId.IsMatch(pin.Name) ||
                        digest is not { Length: 64 } || !digest.All(char.IsAsciiHexDigit) ||
                        !result.TryAdd(pin.Name, digest.ToUpperInvariant())) throw BadPins();
                }
            }
            else throw BadPins();
        }
        if (!hasVersion || !hasPackages) throw BadPins();
        return result;

        static InvalidDataException BadPins() => new("Invalid plugin approval file. No saved plugins were enabled.");
    }

    internal static HashSet<string> ReadEnabled()
    {
        var pins = ReadPins(out _);
        return Packages.Where(p => p.Manifest != null && pins.TryGetValue(p.Manifest.Id, out var grant) &&
            p.ReviewDigest == grant).Select(p => p.Manifest.Id).ToHashSet(StringComparer.Ordinal);
    }

    internal static void SaveEnabled(IEnumerable<string> displayedIds, IEnumerable<string> checkedIds)
    {
        var edits = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in displayedIds) edits[id] = null;
        foreach (var id in checkedIds)
        {
            var package = Packages.SingleOrDefault(p => p.Manifest?.Id == id);
            edits[id] = package?.ReviewDigest ?? throw new InvalidDataException(Changed);
        }
        SaveApprovalEdits(edits);
    }

    // Null revokes one ID. An enable carries the exact digest from its consent
    // prompt, not a later catalog refresh. Leave all other saved choices alone.
    internal static void SaveApprovalEdits(IReadOnlyDictionary<string, string> edits)
    {
        if (edits.Count == 0) return;
        Dictionary<string, string> pins;
        try { pins = ReadPins(out _); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        { pins = new(StringComparer.Ordinal); } // Malformed and legacy approvals never authorize bytes.
        foreach (var (id, approved) in edits)
        {
            if (approved == null) { pins.Remove(id); continue; }
            var package = Packages.SingleOrDefault(p => p.Manifest?.Id == id);
            if (package?.ReviewDigest != approved || Review(package) != approved)
                throw new InvalidDataException(Changed);
            pins[id] = approved;
        }
        if (pins.Count > MaxApprovals) throw new InvalidDataException("Too many approved plugins.");
        Directory.CreateDirectory(Root);
        RequireUnlinkedDirectory(Root);
        string temp = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(file, new { version = 2, packages = pins }, Json);
            File.Move(temp, Preferences, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    // Includes paths and complete bytes of all managed/native files and resources.
    // Discovery of a disabled package reads only metadata, not its entire tree.
    private static string InspectTree(string folder, out Manifest manifest)
    {
        folder = Path.GetFullPath(folder);
        PluginPackageIntake.RequireDirectories(folder);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[PluginPackageIntake.BufferBytes];
        var header = new byte[13];
        long remaining = PluginPackageIntake.MaxBytes;
        int entries = 0;
        byte[] manifestBytes = null;
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        Walk(folder, "", 0);
        if (manifestBytes == null) throw new InvalidDataException("Missing plugin.json.");
        // Keep UTF-8 BOM compatibility with the existing streaming manifest reader.
        using var captured = new MemoryStream(manifestBytes, writable: false);
        manifest = JsonSerializer.Deserialize<Manifest>(captured, Json);
        Validate(manifest);
        if (!files.Contains(manifest.Assembly)) throw new InvalidDataException("The plugin DLL is missing or its filename case does not match the manifest.");
        return Convert.ToHexString(hash.GetHashAndReset());

        void Walk(string directory, string prefix, int depth)
        {
            if (depth > PluginPackageIntake.MaxDepth) throw new InvalidDataException("Plugin package is too deeply nested.");
            PluginPackageIntake.RequireDirectories(directory);
            var members = new List<FileSystemInfo>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (++entries > PluginPackageIntake.MaxEntries) throw new InvalidDataException("Plugin package contains too many entries.");
                if (!names.Add(item.Name) || item.Name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) >= 0)
                    throw new InvalidDataException("Ambiguous plugin package filenames.");
                members.Add(item);
            }
            foreach (var member in members.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var relative = prefix + member.Name;
                bool directoryEntry = (member.Attributes & FileAttributes.Directory) != 0;
                if ((member.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    throw new InvalidDataException("Plugin packages cannot contain links or special files.");
                if (directoryEntry)
                {
                    AppendHeader(1, relative, 0);
                    Walk(member.FullName, relative + "/", depth + 1);
                    continue;
                }
                var path = CheckedPackageFile(folder, member.FullName);
                using var source = PluginPackageIntake.OpenRegularRead(path);
                long length = source.Length;
                bool isManifest = string.Equals(relative, "plugin.json", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                if (length < 0 || length > remaining || isManifest && length > 64 * 1024)
                    throw new InvalidDataException("Plugin package or manifest exceeds its size limit.");
                remaining -= length;
                AppendHeader(2, relative, length);
                files.Add(relative);
                if (isManifest) manifestBytes = new byte[(int)length];
                long offset = 0;
                while (offset < length)
                {
                    int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, length - offset));
                    if (read == 0) throw new InvalidDataException("Plugin package changed during review.");
                    hash.AppendData(buffer, 0, read);
                    if (isManifest) Buffer.BlockCopy(buffer, 0, manifestBytes, (int)offset, read);
                    offset += read;
                }
                if (source.ReadByte() != -1) throw new InvalidDataException("Plugin package changed during review.");
            }
        }
        void AppendHeader(byte kind, string relative, long length)
        {
            byte[] name = Encoding.UTF8.GetBytes(relative);
            header[0] = kind;
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1), name.Length);
            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(5), length);
            hash.AppendData(header);
            hash.AppendData(name);
        }
    }

    internal sealed class VerifiedPackage : IDisposable
    {
        // A private, unique temp directory independent of the writable catalog: delayed
        // managed/native dependency resolution must not reopen the reviewed source tree.
        internal string Folder { get; }
        internal string Digest { get; private set; }
        private static readonly ConditionalWeakTable<AssemblyLoadContext, VerifiedPackage> ContextSnapshots = new();
        // Keep only paths created by this process; never discover or delete other applications' temp files.
        private static readonly ConcurrentDictionary<string, byte> OwnedFolders = new();
        static VerifiedPackage()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                foreach (var path in OwnedFolders.Keys) TryRemoveOwnedFolder(path);
            };
        }
        private VerifiedPackage(string folder)
        {
            Folder = folder;
            OwnedFolders.TryAdd(folder, 0);
        }
        // Unload is cooperative: a running render or queued delegate may still hold the
        // old context after Detect/Disable. Keep its immutable files with the actual context.
        internal void RetainUntilCollected(AssemblyLoadContext context) => ContextSnapshots.Add(context, this);
        ~VerifiedPackage()
        {
            if (Folder is { } path && !Environment.HasShutdownStarted)
                ThreadPool.UnsafeQueueUserWorkItem(static folder => TryRemoveOwnedFolder(folder), path, preferLocal: false);
        }
        internal static VerifiedPackage Capture(Package package, string expectedDigest)
        {
            var copy = new VerifiedPackage(Directory.CreateTempSubdirectory("gmpdt-trusted-").FullName);
            try
            {
                PluginPackageIntake.CopyTree(package.Folder, copy.Folder);
                copy.Digest = InspectTree(copy.Folder, out var metadata);
                if (metadata != package.Manifest || (expectedDigest != null && expectedDigest != copy.Digest))
                    throw new InvalidDataException(Changed);
                return copy;
            }
            catch { copy.Dispose(); throw; }
        }
        public void Dispose()
        {
            TryRemoveOwnedFolder(Folder);
            GC.SuppressFinalize(this);
        }
        private static void TryRemoveOwnedFolder(string folder)
        {
            if (!OwnedFolders.ContainsKey(folder)) return;
            try { Directory.Delete(folder, recursive: true); }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { return; } // Native DLLs may remain locked even at exit.
            catch (UnauthorizedAccessException) { return; }
            OwnedFolders.TryRemove(folder, out _);
        }
    }
}
