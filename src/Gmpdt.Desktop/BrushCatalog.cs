// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaintClone
{
    internal sealed record BrushCatalogSettings(
        int Version, string[] Groups, Dictionary<string, string> Assignments, decimal[] Sizes)
    {
        internal static BrushCatalogSettings Empty => new(1, Array.Empty<string>(),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), Array.Empty<decimal>());
    }

    internal sealed record BrushPack(int Version, BrushPreset[] Presets, BrushCatalogSettings Catalog);

    internal sealed record BrushFavorite(string Name, bool Custom)
    {
        internal bool Matches(BrushFavorite other) =>
            Custom == other.Custom && StringComparer.OrdinalIgnoreCase.Equals(Name, other.Name);
    }

    /// <summary>Versioned, bounded local settings and data-only exchange, separate from preset JSON.</summary>
    internal static class BrushCatalog
    {
        internal const int MaximumGroups = 32;
        internal const int MaximumSizes = 24;
        internal const int MaximumPresets = 128;
        internal const int MaximumName = 40;
        private const int MaximumPackBytes = 16 * 1024 * 1024;
        private const int MaximumSettingsBytes = 96 * 1024;
        private const int MaximumFavorites = 256;
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        private static readonly JsonSerializerOptions Json = new()
        {
            MaxDepth = 20, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        private static string SettingsPath(CustomBrushLibrary store) => Path.Combine(store.Folder, "groups.catalog");

        internal static BrushCatalogSettings ReadSettings(CustomBrushLibrary store)
        {
            var path = SettingsPath(store);
            return File.Exists(path) ? Validate(Read<BrushCatalogSettings>(path, MaximumSettingsBytes)) : BrushCatalogSettings.Empty;
        }

        internal static void SaveSettings(CustomBrushLibrary store, BrushCatalogSettings settings)
        {
            Directory.CreateDirectory(store.Folder);
            Write(SettingsPath(store), Validate(settings), MaximumSettingsBytes, overwrite: true);
        }

        // These shortcuts belong to the local library. Keep the groups catalog
        // and version 1 brush pack readable by older GMPDT versions.
        private static string FavoritesPath(CustomBrushLibrary store) => Path.Combine(store.Folder, "favorites.catalog");

        internal static BrushFavorite[] ReadFavorites(CustomBrushLibrary store)
        {
            var path = FavoritesPath(store);
            return File.Exists(path) ? ValidateFavorites(Read<BrushFavorite[]>(path, MaximumSettingsBytes)) : [];
        }

        internal static void SaveFavorites(CustomBrushLibrary store, BrushFavorite[] favorites)
        {
            var valid = ValidateFavorites(favorites);
            Directory.CreateDirectory(store.Folder);
            Write(FavoritesPath(store), valid, MaximumSettingsBytes, overwrite: true);
        }

        private static BrushFavorite[] ValidateFavorites(BrushFavorite[] favorites)
        {
            if (favorites == null || favorites.Length > MaximumFavorites)
                throw new InvalidDataException($"The brush library can hold up to {MaximumFavorites} favorites.");
            var builtins = new HashSet<string>(Names);
            var custom = new HashSet<string>(Names);
            foreach (var favorite in favorites)
            {
                if (favorite == null || string.IsNullOrWhiteSpace(favorite.Name) ||
                    favorite.Name.Length > CustomBrushLibrary.MaxNameLength || favorite.Name.Any(char.IsControl) ||
                    !(favorite.Custom ? custom : builtins).Add(favorite.Name))
                    throw new InvalidDataException("The brush library contains an invalid favorite.");
            }
            return favorites;
        }

        internal static string ValidateGroup(string group)
        {
            var name = (group ?? "").Trim();
            if (name.Length is < 1 or > MaximumName || name.Any(char.IsControl))
                throw new InvalidDataException($"Enter a brush group name with 1–{MaximumName} characters.");
            return name;
        }

        internal static decimal ValidateSize(decimal size)
        {
            if (size is < .25m or > 500m) throw new InvalidDataException("Brush sizes must be between 0.25 and 500 px.");
            return Math.Round(size, 2);
        }

        private static BrushCatalogSettings Validate(BrushCatalogSettings data)
        {
            if (data is not { Version: 1, Groups: not null, Assignments: not null, Sizes: not null } ||
                data.Groups.Length > MaximumGroups || data.Sizes.Length > MaximumSizes || data.Assignments.Count > MaximumPresets * 4)
                throw new InvalidDataException("The brush catalog version or collection size is unsupported.");
            var groups = data.Groups.Select(ValidateGroup).Distinct(Names).ToArray();
            var assigned = new Dictionary<string, string>(Names);
            foreach (var (brush, group) in data.Assignments)
            {
                var canonical = groups.FirstOrDefault(candidate => Names.Equals(candidate, group));
                if (string.IsNullOrWhiteSpace(brush) || brush.Length > CustomBrushLibrary.MaxNameLength ||
                    brush.Any(char.IsControl) || canonical == null || !assigned.TryAdd(brush, canonical))
                    throw new InvalidDataException("The brush catalog contains an invalid group assignment.");
            }
            return new BrushCatalogSettings(1, groups, assigned,
                data.Sizes.Select(ValidateSize).Distinct().Order().ToArray());
        }

        internal static void ExportPack(CustomBrushLibrary store, string path)
        {
            var preset = store.Load().ToArray();
            if (preset.Length > MaximumPresets)
                throw new InvalidDataException($"A brush pack can hold up to {MaximumPresets} presets.");
            var catalog = ReadSettings(store);
            var names = preset.Select(item => item.Name).ToHashSet(Names);
            var assignments = catalog.Assignments.Where(item => names.Contains(item.Key))
                .ToDictionary(item => item.Key, item => item.Value, Names);
            Write(path, new BrushPack(1, preset, catalog with { Assignments = assignments }), MaximumPackBytes, overwrite: false);
        }

        internal static int ImportPack(CustomBrushLibrary store, string path)
        {
            var pack = Read<BrushPack>(path, MaximumPackBytes);
            if (pack is not { Version: 1, Presets: not null, Catalog: not null } || pack.Presets.Length > MaximumPresets)
                throw new InvalidDataException("The brush pack version or preset count is unsupported.");
            var incoming = Validate(pack.Catalog);
            var current = ReadSettings(store);
            var groups = current.Groups.Concat(incoming.Groups).Distinct(Names).ToArray();
            var sizes = current.Sizes.Concat(incoming.Sizes).Distinct().Order().ToArray();
            var assignments = new Dictionary<string, string>(current.Assignments, Names);
            var used = store.Load().Concat(BrushPreset.Builtins).Concat(AnimeBrushPresets.All).Select(item => item.Name).ToHashSet(Names);
            var originalNames = new HashSet<string>(Names);
            var presets = new List<BrushPreset>();
            foreach (var raw in pack.Presets)
            {
                if (!CustomBrushLibrary.TryValidate(raw, out var preset, out string reason))
                    throw new InvalidDataException(reason);
                if (!originalNames.Add(preset.Name))
                    throw new InvalidDataException("A brush pack cannot contain duplicate preset names.");
                string name = UniqueName(preset.Name, used, "import");
                if (incoming.Assignments.TryGetValue(preset.Name, out string group))
                    assignments[name] = group;
                presets.Add(preset with { Name = name });
            }
            if (incoming.Assignments.Keys.Any(name => !originalNames.Contains(name)))
                throw new InvalidDataException("The brush pack groups refer to a preset that is not in the pack.");

            // Validate both complete datasets before touching local files. A collision always
            // imports a copy; a partially failed import rolls back only the new files it made.
            var updated = Validate(new BrushCatalogSettings(1, groups, assignments, sizes));
            var added = new List<string>();
            try
            {
                foreach (var item in presets) added.Add(store.SaveCatalogCopy(item));
                SaveSettings(store, updated);
            }
            catch
            {
                foreach (string file in added)
                    try { File.Delete(file); }
                    catch (IOException error) { System.Diagnostics.Trace.WriteLine(error); }
                    catch (UnauthorizedAccessException error) { System.Diagnostics.Trace.WriteLine(error); }
                throw;
            }
            return presets.Count;
        }

        internal static string UniqueName(string original, HashSet<string> used, string label)
        {
            if (used.Add(original)) return original;
            for (int index = 1; ; index++)
            {
                string suffix = index == 1 ? $" ({label})" : $" ({label} {index})";
                string name = original[..Math.Min(original.Length, CustomBrushLibrary.MaxNameLength - suffix.Length)] + suffix;
                if (used.Add(name)) return name;
            }
        }

        private static T Read<T>(string path, int maximum)
        {
            using var source = File.OpenRead(path);
            if (source.Length <= 0 || source.Length > maximum)
                throw new InvalidDataException("The brush data file is empty or too large.");
            var bytes = new byte[(int)source.Length];
            source.ReadExactly(bytes);
            if (source.ReadByte() != -1) throw new InvalidDataException("The brush data changed while being read.");
            return JsonSerializer.Deserialize<T>(bytes, Json);
        }

        private static void Write<T>(string path, T data, int maximum, bool overwrite)
        {
            if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("Choose a local file.");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Json);
            if (bytes.Length > maximum) throw new InvalidDataException("The brush data exceeds the export size limit.");
            string temp = Path.Combine(Path.GetDirectoryName(path)!, $".gmpdt-brush-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                    file.Write(bytes);
                File.Move(temp, path, overwrite);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
