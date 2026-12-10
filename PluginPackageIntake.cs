// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

namespace PaintClone;

// Local folder intake only. A successful copy does not grant permission to run any code.
internal static partial class PluginPackageIntake
{
    internal const int MaxEntries = 2048, MaxDepth = 24, BufferBytes = 64 * 1024;
    internal const long MaxBytes = 512L * 1024 * 1024;
    internal const string StagingPrefix = ".install-";

    internal static void RequireDisjoint(string source, string liveRoot)
    {
        if (Within(source, liveRoot) || Within(liveRoot, source))
            throw new InvalidDataException("Choose one plugin package folder outside the installed plugins folder.");
    }

    private static bool Within(string parent, string path)
    {
        string rel = Path.GetRelativePath(Path.GetFullPath(parent), Path.GetFullPath(path));
        return rel != ".." && !rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Path.IsPathRooted(rel);
    }

    internal static void RequireDirectories(string path, bool allowMissing = false)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
        {
            FileAttributes attr;
            try { attr = File.GetAttributes(dir.FullName); }
            catch (FileNotFoundException) when (allowMissing) { continue; }
            catch (DirectoryNotFoundException) when (allowMissing) { continue; }
            if ((attr & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != FileAttributes.Directory)
                throw new InvalidDataException("Plugin folders must not contain links or special directories.");
        }
    }

    // The caller owns the new staging directory. No files can overwrite existing files.
    internal static void CopyTree(string source, string staging, long maxBytes = MaxBytes,
        int maxEntries = MaxEntries, int maxDepth = MaxDepth)
    {
        if (maxBytes < 0 || maxBytes > MaxBytes || maxEntries < 0 || maxEntries > MaxEntries ||
            maxDepth < 0 || maxDepth > MaxDepth) throw new ArgumentOutOfRangeException("Invalid package limits.");
        RequireDisjoint(source, staging);
        RequireDirectories(source);
        RequireDirectories(staging, allowMissing: true);
        var buffer = new byte[BufferBytes]; // One transfer buffer per installation, not per file.
        long bytesLeft = maxBytes;
        int entriesLeft = maxEntries;
        Copy(new DirectoryInfo(source), staging, 0);

        void Copy(DirectoryInfo folder, string target, int depth)
        {
            if (depth > maxDepth) throw new InvalidDataException("Plugin package is nested too deeply.");
            RequireDirectories(folder.FullName);
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(target);
            else Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            RequireDirectories(target);
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entriesLeft-- <= 0) throw new InvalidDataException("Plugin package contains too many entries.");
                if ((entry.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    throw new InvalidDataException("Plugin packages cannot contain links or special files.");
                string path = Path.Combine(target, entry.Name);
                if (entry is DirectoryInfo nested) Copy(nested, path, depth + 1);
                else if (entry is FileInfo file)
                {
                    using var input = OpenRegularRead(file.FullName);
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        CopyExact(input, output, input.Length, ref bytesLeft, buffer);
                        if (OperatingSystem.IsLinux())
                        {
                            const UnixFileMode exec = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
                            File.SetUnixFileMode(output.SafeFileHandle, File.GetUnixFileMode(output.SafeFileHandle) |
                                (File.GetUnixFileMode(input.SafeFileHandle) & exec));
                        }
                    }
                    CopyZoneIdentifier(file.FullName, path, ref bytesLeft, buffer);
                }
                else throw new InvalidDataException("Plugin packages must contain ordinary files and directories.");
            }
        }
    }

    // Copy an exact snapshot from one open handle. A growing file never writes beyond its
    // declared extent; changed length in either direction rejects the entire staged package.
    internal static void CopyExact(Stream source, Stream destination, long length, ref long bytesLeft, byte[] buffer)
    {
        if (buffer.Length == 0) throw new ArgumentException("A copy buffer is required.", nameof(buffer));
        if (length < 0 || length > bytesLeft) throw new InvalidDataException("Plugin package exceeds its size limit.");
        long left = length;
        while (left != 0)
        {
            int count = source.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
            if (count == 0) throw new InvalidDataException("A package file changed while it was copied.");
            destination.Write(buffer, 0, count);
            bytesLeft -= count;
            left -= count;
        }
        if (source.ReadByte() != -1) throw new InvalidDataException("A package file changed while it was copied.");
    }

    internal static void CleanupStaging(string root, string staging)
    {
        var folder = new DirectoryInfo(staging);
        if (!string.Equals(folder.Parent?.FullName, Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            !folder.Name.StartsWith(StagingPrefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(folder.Name.AsSpan(StagingPrefix.Length), "N", out _))
            throw new InvalidDataException("The temporary plugin directory is not inside the install root.");
        if (!Directory.Exists(folder.FullName)) return;
        RequireDirectories(folder.FullName);
        folder.Delete(recursive: true);
    }
}
