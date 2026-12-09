// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PaintClone;

internal static class EffectRecentsStore
{
    internal const int MaxEntries = 24;
    private const int MaxBytes = 32 * 1024;
    private sealed record SavedRecents(int Version, string[] Ids);

    internal static string[] Read(string path)
    {
        if (path == null || !File.Exists(path)) return Array.Empty<string>();
        using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid recent effects file size.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("The recent effects file changed during reading.");
        var data = JsonSerializer.Deserialize<SavedRecents>(bytes, new JsonSerializerOptions { MaxDepth = 8 });
        if (data is not { Version: 1, Ids: not null })
            throw new InvalidDataException("Unsupported recent effects file version.");
        Validate(data.Ids);
        return data.Ids.Distinct(EffectDiscovery.Ids).ToArray();
    }

    internal static string[] Promote(string id, IEnumerable<string> existing) =>
        existing.Prepend(id).Distinct(EffectDiscovery.Ids).Take(MaxEntries).ToArray();

    internal static void Write(string path, string[] ids)
    {
        Validate(ids);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new SavedRecents(1, ids));
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Recent effects exceed the storage limit.");
        string directory = Path.GetDirectoryName(path) ?? throw new IOException("Local settings folder is unavailable.");
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".gmpdt-effect-recents-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                file.Write(bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void Validate(IReadOnlyCollection<string> ids)
    {
        if (ids.Count > MaxEntries || ids.Any(id => string.IsNullOrWhiteSpace(id) ||
                id.Length > 256 || id.Any(char.IsControl)))
            throw new InvalidDataException("The recent effects file contains invalid IDs.");
    }
}
