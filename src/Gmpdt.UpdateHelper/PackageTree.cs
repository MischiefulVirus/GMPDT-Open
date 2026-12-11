// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace PaintClone.Updater;

internal static class PackageTree
{
    internal const string BuildInfo = "BUILD-INFO.txt";
    internal const string Inventory = "PACKAGE-FILES.txt";
    internal const string Configuration = "Configuration: framework-dependent unified distribution";
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly char[] BadChars = ['<', '>', ':', '"', '\\', '|', '?', '*'];
    private const int MaximumInventoryBytes = 512 * 1024;

    internal static string? PlatformRid =>
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture !=
            System.Runtime.InteropServices.Architecture.X64 ? null :
        OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsLinux() ? "linux-x64" : null;

    internal static string CanonicalDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new InvalidDataException("An update path was not absolute.");
        string result = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetDirectoryName(result) == null)
            throw new InvalidDataException("The updater cannot use a filesystem root.");
        return result;
    }

    internal static bool IsCommit(string value) => value.Length == 40 &&
        value.All(c => c is >= 'a' and <= 'f' or >= '0' and <= '9');

    internal static string Launcher(string rid) => rid == "win-x64" ? "GMPDT.exe" : "GMPDT";

    internal static void Validate(string dir, string commit, string rid, bool allowExtraFiles = false,
        CancellationToken cancellationToken = default)
        => ValidateCore(dir, commit, rid, allowExtraFiles, null, cancellationToken);

    internal static void ValidateStaged(string dir, string commit, string rid, string expectedSeal,
        CancellationToken cancellationToken = default)
    {
        if (!PackageContentSeal.IsValid(expectedSeal))
            throw new InvalidDataException("The expected update content verification data is missing or invalid.");
        ValidateCore(dir, commit, rid, false, expectedSeal, cancellationToken);
    }

    private static void ValidateCore(string dir, string commit, string rid, bool allowExtraFiles,
        string? expectedSeal, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var seal = expectedSeal is null ? null : new PackageContentSeal();
        if (!IsCommit(commit) || rid != PlatformRid)
            throw new InvalidDataException("Invalid package build identity.");
        EnsureUnlinkedDirectory(dir);
        string build = ReadText(Path.Combine(dir, BuildInfo), 512);
        var buildLines = Lines(build);
        // Existing-install preflight (no seal) tolerates the optional
        // "Version: " line from the first 2.0.0 manual archives so those
        // installs can still update; staged payloads stay strict 3-line.
        if (expectedSeal is null && buildLines.Length == 4 && buildLines[2].StartsWith("Version: ", StringComparison.Ordinal))
            buildLines = [buildLines[0], buildLines[1], buildLines[3]];
        if (!buildLines.SequenceEqual([$"Commit: {commit}", $"Runtime: {rid}", Configuration]))
            throw new InvalidDataException("Package build information does not match.");

        var files = new HashSet<string>(Paths);
        var directories = new HashSet<string>(Paths);
        foreach (string relative in Lines(ReadText(Path.Combine(dir, Inventory), MaximumInventoryBytes)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (relative.Length > 512 || relative.Split('/').Any(InvalidComponent) || !files.Add(relative) || files.Count > 4096)
                throw new InvalidDataException("The package file inventory is invalid.");
            for (int i = relative.IndexOf('/'); i >= 0; i = relative.IndexOf('/', i + 1))
                directories.Add(relative[..i]);
        }
        if (!RequiredFiles(rid).All(files.Contains) || directories.Overlaps(files))
            throw new InvalidDataException("The package inventory is missing required files.");

        var pending = new Stack<(string path, string relative)>();
        pending.Push((dir, ""));
        int seen = 0;
        while (pending.TryPop(out var item))
        {
            foreach (string child in Directory.EnumerateFileSystemEntries(item.path))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++seen > 8192)
                    throw new InvalidDataException("The package directory contains too many files.");
                string relative = item.relative + Path.GetFileName(child);
                FileAttributes attributes = File.GetAttributes(child);
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    throw new InvalidDataException("The package directory contains a link or device.");
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (!directories.Contains(relative))
                    {
                        if (allowExtraFiles)
                            continue; // Don't inspect user folders when merely reopening the old editor.
                        throw new InvalidDataException("The install folder contains files not owned by GMPDT.");
                    }
                    pending.Push((child, relative + "/"));
                }
                else if (files.Remove(relative))
                    seal?.AddFile(child, relative, cancellationToken);
                else if (!allowExtraFiles)
                    throw new InvalidDataException("The install folder contains files not owned by GMPDT.");
            }
        }
        if (files.Count > 0)
            throw new InvalidDataException("The package directory is incomplete.");
        if (seal != null && !string.Equals(seal.Finish(), expectedSeal, StringComparison.Ordinal))
            throw new InvalidDataException("The staged files no longer match the verified release download.");
    }

    internal static string[] RequiredFiles(string rid)
    {
        string suffix = rid == "win-x64" ? ".exe" : "";
        return [
            BuildInfo, Inventory, Launcher(rid), "GMPDT.Linux.dll", "GMPDT.Linux.runtimeconfig.json",
            "GMPDT.Linux.deps.json", "mcp/GMPDT.Mcp" + suffix, "mcp/GMPDT.Mcp.dll",
            "updater/GMPDT.UpdateHelper" + suffix, "updater/GMPDT.UpdateHelper.dll",
            "updater/GMPDT.UpdateHelper.runtimeconfig.json", "updater/GMPDT.UpdateHelper.deps.json"
        ];
    }

    internal static void EnsureUnlinkedDirectory(string path)
    {
        for (DirectoryInfo? dir = new(path); dir is not null; dir = dir.Parent)
        {
            FileAttributes a = File.GetAttributes(dir.FullName);
            if ((a & FileAttributes.ReparsePoint) != 0 || (a & FileAttributes.Directory) == 0)
                throw new InvalidDataException("The update directory cannot contain linked path components.");
        }
    }

    internal static bool IsRegularFile(string path)
    {
        FileAttributes a = File.GetAttributes(path);
        return (a & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) == 0;
    }

    private static string ReadText(string path, int limit)
    {
        if (!IsRegularFile(path) || new FileInfo(path).Length is <= 0 || new FileInfo(path).Length > limit)
            throw new InvalidDataException("The package marker is not an ordinary file.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 || stream.Length > limit)
            throw new InvalidDataException("The package marker has an invalid length.");
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("The package marker changed while validating it.");
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static string[] Lines(string value)
    {
        string text = value.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (text.EndsWith('\n'))
            text = text[..^1];
        return text.Split('\n');
    }

    private static bool InvalidComponent(string component)
    {
        if (component.Length == 0 || component is "." or ".." || component.Length > 255 ||
            component.IndexOfAny(BadChars) >= 0 || component.Any(char.IsControl) ||
            component.EndsWith('.') || component.EndsWith(' '))
            return true;
        string stem = component.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" ||
               stem.Length == 4 && stem[3] is >= '1' and <= '9' &&
               (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal));
    }
}
