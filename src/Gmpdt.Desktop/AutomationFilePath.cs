// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

namespace PaintClone;

/// <summary>Local path syntax for editor automation, not a filesystem sandbox.</summary>
internal static class AutomationFilePath
{
    internal static string Normalize(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("Use an absolute local path.");
        if (!OperatingSystem.IsWindows()) return Path.GetFullPath(path);
        if (!IsWindowsDrivePath(path))
            throw new ArgumentException("Use an ordinary file path on a local Windows drive.");
        string full = Path.GetFullPath(path);
        if (!IsLocalDriveType(new DriveInfo(Path.GetPathRoot(full)).DriveType))
            throw new ArgumentException("Use a local Windows drive, not a network or unavailable drive.");
        return full;
    }

    internal static bool IsLocalDriveType(DriveType type) =>
        type is DriveType.Fixed or DriveType.Removable or DriveType.Ram or DriveType.CDRom;

    // Pure before any drive query or file I/O. Win32 recognizes devices by base name before an extension.
    internal static bool IsWindowsDrivePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 3 || !char.IsAsciiLetter(path[0]) ||
            path[1] != ':' || path[2] is not ('\\' or '/') || path.AsSpan(2).Contains(':')) return false;
        foreach (string component in path[3..].Split(['\\', '/']))
        {
            if (component.Length == 0 || component is "." or "..") continue;
            if (component.EndsWith('.') || component.EndsWith(' ')) return false;
            foreach (char c in component)
                if (c < 32 || c is '<' or '>' or '"' or '|' or '?' or '*') return false;
            int dot = component.IndexOf('.');
            string stem = (dot < 0 ? component : component[..dot]).TrimEnd(' ').ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return false;
            if (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] is >= '1' and <= '9' or '\u00b9' or '\u00b2' or '\u00b3') return false;
        }
        return true;
    }
}
