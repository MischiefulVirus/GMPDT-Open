// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using Avalonia.Media;

namespace PaintClone;

/// <summary>A local display preference; not a theme palette or document setting.</summary>
internal sealed class CanvasSurroundPreference(string path)
{
    internal static string StartupPath => StudioProfileStore.ResolveDirectory() is { } directory
        ? Path.Combine(directory, "canvas-surround.txt") : null;

    internal Color? Load()
    {
        try
        {
            if (path == null || !File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            Span<byte> buffer = stackalloc byte[33];
            int count = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return count < buffer.Length &&
                EditorThemePalette.TryParseColor(Encoding.ASCII.GetString(buffer[..count]), out var color)
                ? color : null;
        }
        catch (Exception error) when (EditorThemePreferences.IsFileError(error)) { return null; }
    }

    internal void Save(Color? color)
    {
        if (path == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        AtomicDocumentWrite.Write(path, staging => File.WriteAllText(staging,
            color is { } rgb ? EditorThemePalette.Hex(rgb) + "\n" : "theme\n", Encoding.ASCII));
    }
}
