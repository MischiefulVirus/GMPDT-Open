// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PaintClone;

internal sealed record EffectDiscoveryEntry(string Id, string Name, string Category, Effect Definition, bool CustomFilter = false)
{
    internal bool HasPreview => CustomFilter || Definition is { Run: not null, Special: null };
    internal string Description => Definition?.Description;
}

internal static class EffectDiscovery
{
    internal const string AllCategories = "All categories";
    internal const string CustomFilterId = "tool:custom-pixel-filter";
    internal static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
    private static readonly char[] SearchSeparators = { ' ', '\t', '\r', '\n', '-', '_', '/' };

    internal static EffectDiscoveryEntry[] Catalog()
    {
        return Fx.Adjust.Select(effect => Entry("adjustment:", "Adjustments", effect))
            .Concat(Fx.Effects.Select(effect => Entry("effect:", effect.Cat, effect)))
            .Concat(PluginHost.Packages.SelectMany(package => package.Effects.Select(effect =>
                Entry("plugin:", "Plugins/" + (package.Manifest?.Name ?? effect.PluginPackageId) + "/" + effect.Cat, effect))))
            .Append(new EffectDiscoveryEntry(CustomFilterId, "Custom Pixel Filter", "Custom", null, CustomFilter: true))
            .DistinctBy(row => row.Id, Ids)
            .OrderBy(row => row.Name, Ids).ThenBy(row => row.Category, Ids)
            .ToArray();

        static EffectDiscoveryEntry Entry(string prefix, string category, Effect effect) =>
            new(prefix + effect.Key, effect.Name, string.IsNullOrWhiteSpace(category) ? "Other" : category.Trim('/'), effect);
    }

    internal static string[] Categories(IEnumerable<EffectDiscoveryEntry> entries) =>
        new[] { AllCategories }.Concat(entries.SelectMany(row =>
        {
            var parts = row.Category.Split('/');
            return Enumerable.Range(1, parts.Length).Select(count => string.Join("/", parts.Take(count)));
        }).Distinct(Ids).OrderBy(row => row, Ids)).ToArray();

    internal static EffectDiscoveryEntry[] Filter(IEnumerable<EffectDiscoveryEntry> entries, string query,
        string category, bool favoritesOnly, HashSet<string> favoriteIds)
    {
        string[] terms = (query ?? "").Split(SearchSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return entries.Where(row =>
                (!favoritesOnly || favoriteIds.Contains(row.Id)) &&
                (category == null || category == AllCategories || Ids.Equals(category, row.Category) ||
                    row.Category.StartsWith(category + "/", StringComparison.OrdinalIgnoreCase)) &&
                terms.All(term => row.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    row.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (row.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)))
            .ToArray();
    }
}

/// <summary>Bounded, atomic settings; absent catalog IDs may reappear after a plugin is enabled.</summary>
internal static class EffectFavoritesStore
{
    private const int MaxCount = 256;
    private const int MaxBytes = 64 * 1024;
    private const int MaxIdLength = 256;
    private sealed record SavedFavorites(int Version, string[] Ids);

    internal static HashSet<string> Read(string path)
    {
        if (path == null || !File.Exists(path)) return new(EffectDiscovery.Ids);
        using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException("The saved favorites file is empty or too large.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("The favorites file changed during reading.");
        var data = JsonSerializer.Deserialize<SavedFavorites>(bytes, new JsonSerializerOptions { MaxDepth = 8 });
        if (data is not { Version: 1, Ids: not null }) throw new InvalidDataException("Unsupported favorites file version.");
        Validate(data.Ids);
        return new(data.Ids, EffectDiscovery.Ids);
    }

    internal static void Write(string path, HashSet<string> favorites)
    {
        if (path == null) throw new IOException("The local settings folder is unavailable.");
        var ids = favorites.OrderBy(value => value, EffectDiscovery.Ids).ToArray();
        Validate(ids);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new SavedFavorites(1, ids));
        if (bytes.Length > MaxBytes) throw new InvalidDataException("The favorites file would be too large.");
        string directory = Path.GetDirectoryName(path) ?? throw new IOException("The local settings folder is unavailable.");
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".gmpdt-effect-favorites-{Guid.NewGuid():N}.tmp");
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
        if (ids.Count > MaxCount || ids.Any(value => string.IsNullOrWhiteSpace(value) ||
            value.Length > MaxIdLength || value.Any(char.IsControl)))
            throw new InvalidDataException("The favorites file contains too many or invalid effect IDs.");
    }
}
