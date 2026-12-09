// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PaintClone.Updater;

internal sealed class InstallBusyException() : IOException(
    "GMPDT is applying an update, or its install lease is unavailable. Try again after the update finishes.");

/// <summary>Directory swaps must not race any participating editor instance.</summary>
internal static class InstallLease
{
    internal static FileStream? AcquireForEditor(string installDirectory)
    {
        string install = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory));
        if (Path.GetDirectoryName(install) is null)
            return null;
        string lease = LeasePath(install);
        if (!File.Exists(Path.Combine(install, "PACKAGE-FILES.txt")) && !File.Exists(lease))
            return null; // Don't create locks for unpackaged builds.
        try
        {
            RefuseLink(lease);
            return new FileStream(lease, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
        }
        catch (UnauthorizedAccessException)
        {
            return null; // System-owned/read-only packages can run but not self-replace.
        }
        catch (IOException)
        {
            // A competing helper may currently own the path while the app directory is
            // between renames. Never start an editor through a known inaccessible lease.
            if (File.Exists(lease))
                throw new InstallBusyException();
            return null;
        }
    }

    internal static FileStream AcquireForUpdater(string installDirectory)
    {
        string lease = LeasePath(installDirectory);
        RefuseLink(lease);
        return new FileStream(lease, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal static long GetProcessIdentity(Process process)
    {
        if (!OperatingSystem.IsLinux())
            return process.StartTime.ToUniversalTime().Ticks;

        // Linux Process.StartTime converts kernel ticks to wall-clock time using a
        // per-process boot-time approximation. Compare the original kernel tick
        // value instead, which is stable across the editor and helper processes.
        string stat = File.ReadAllText("/proc/" + process.Id.ToString(CultureInfo.InvariantCulture) + "/stat");
        int endComm = stat.LastIndexOf(')');
        if (endComm < 0)
            throw new IOException("Could not read the editor process identity.");
        string[] fields = stat[(endComm + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 20 || !long.TryParse(fields[19], NumberStyles.None,
                CultureInfo.InvariantCulture, out long start) || start <= 0)
            throw new IOException("Could not read the editor process identity.");
        return start;
    }

    private static string LeasePath(string installDirectory)
    {
        string install = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory));
        string parent = Path.GetDirectoryName(install) ?? throw new IOException("Invalid portable install path.");
        string key = OperatingSystem.IsWindows() ? install.ToUpperInvariant() : install;
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(parent, ".gmpdt-update-" + digest[..24] + ".lock");
    }

    private static void RefuseLink(string path)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget != null || (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0))
            throw new IOException("The update lock cannot be a link.");
    }
}
