// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintClone;

internal sealed record AnimeBrushCollection(string Name, (BrushPreset Preset, string UseCase)[] Entries)
{
    public override string ToString() => Name;
}

/// <summary>Original data-only brush recipes for cel-style and visual-novel illustration.</summary>
internal static partial class AnimeBrushPresets
{
    internal static readonly AnimeBrushCollection[] Collections =
    [
        new("Anime / VN: Inking", Ink()),
        new("Anime / VN: Cels", Cels()),
        new("Anime / VN: Eyes & Hair", EyesHair()),
        new("Anime / VN: Rendering", Render()),
        new("Anime / VN: Backgrounds", Backgrounds()),
        new("Anime / VN: Accents", Accents()),
    ];

    internal static readonly BrushPreset[] All = Collections.SelectMany(collection => collection.Entries)
        .Select(entry => entry.Preset).ToArray();

    private static readonly Dictionary<string, (string Collection, string UseCase)> Info =
        Collections.SelectMany(f => f.Entries.Select(e => (e.Preset.Name, f.Name, e.UseCase)))
            .ToDictionary(e => e.Item1, e => (e.Item2, e.UseCase), StringComparer.Ordinal);

    internal static string UseCaseFor(BrushPreset preset) =>
        preset != null && Info.TryGetValue(preset.Name, out var item) ? item.UseCase : null;

    internal static string CollectionFor(BrushPreset preset) =>
        preset != null && Info.TryGetValue(preset.Name, out var item) ? item.Collection : null;
}
