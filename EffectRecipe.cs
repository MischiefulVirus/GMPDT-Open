// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace PaintClone;

internal sealed record LayerEffectStep(string Effect, ImmutableArray<double> Values, bool Enabled, int Seed)
{
    internal static LayerEffectStep FromAdjustment(LiveAdjustment value, int seed) =>
        new(value.Effect, value.Values == null ? default : value.Values.ToImmutableArray(), true, seed);

    internal Effect Resolve() => Fx.FindEffect(Effect);

    internal bool IsValid()
    {
        if (string.IsNullOrWhiteSpace(Effect) || Effect.Length > 128 || Values.IsDefault) return false;
        var effect = Resolve();
        // Imported data must not activate third-party code. Legacy single effects still support live plugins.
        if (effect == null || effect.PluginEffectId != null || !effect.SupportsLiveLayers ||
            effect.Ps.Length != Values.Length) return false;
        for (int i = 0; i < Values.Length; i++)
            if (!Fx.IsValidParameter(effect.Ps[i], Values[i])) return false;
        return true;
    }
}

internal sealed record EffectRecipe(int Version, string Name, ImmutableArray<LayerEffectStep> Steps)
{
    internal const int CurrentVersion = 1;
    internal const int MaximumSteps = 8;
    internal const int MaximumNameLength = 80;
    internal const int MaximumFileBytes = 32 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 8,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    internal static EffectRecipe VhsCover { get; } = new(CurrentVersion, "VHS Cover",
    [
        new("CRT Signal Damage", [8, 15, 50, 923], true, 0),
        new("Chromatic Aberration", [3, 0], true, 0),
        new("Film Grain", [25, 9], true, 120481),
    ]);

    internal bool HasEnabledSteps => !Steps.IsDefaultOrEmpty && Steps.Any(step => step.Enabled);

    internal bool IsValid() => Version == CurrentVersion && !string.IsNullOrWhiteSpace(Name) &&
        Name.Length <= MaximumNameLength && Name.All(c => !char.IsControl(c)) &&
        !Steps.IsDefaultOrEmpty && Steps.Length <= MaximumSteps &&
        Steps.All(step => step != null && step.IsValid());

    // Callers outside composition retain their input array. Compose passes a newly read layer buffer.
    internal int[] Render(int[] source, int width, int height, bool copySource = true) =>
        RenderCore(source, width, height, copySource, background: false, CancellationToken.None);

    // Call only from an existing background worker. The thread-local compute
    // scope must never cross an await or affect live layer composition.
    internal int[] RenderBackground(int[] source, int width, int height, CancellationToken cancellation)
    {
        using var compute = EffectComputeContext.BeginBackgroundEffect();
        return RenderCore(source, width, height, copySource: true, background: true, cancellation);
    }

    private int[] RenderCore(int[] source, int width, int height, bool copySource, bool background,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (source == null || width <= 0 || height <= 0 || (long)width * height != source.Length)
            throw new ArgumentException("Effect recipe pixels do not match the image dimensions.");
        if (!IsValid()) throw new InvalidDataException("Invalid effect stack.");
        var result = copySource ? (int[])source.Clone() : source;
        foreach (var step in Steps)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!step.Enabled) continue;
            var effect = step.Resolve();
            var values = step.Values.ToArray();
            if (effect.RunSeeded != null)
                result = effect.RunSeeded(result, width, height, values, step.Seed);
            else if (background)
                result = Fx.RenderEffect(effect, result, width, height, values, null, cancellation) ?? result;
            else
                result = Fx.RenderLiveEffect(effect, result, width, height, values) ?? result;
        }
        cancellation.ThrowIfCancellationRequested();
        return result;
    }

    internal static EffectRecipe Read(Stream stream)
    {
        byte[] bytes = new byte[MaximumFileBytes + 1];
        int size = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (size > MaximumFileBytes) throw new InvalidDataException("An effect recipe cannot exceed 32 KiB.");
        EffectRecipe recipe;
        try { recipe = JsonSerializer.Deserialize<EffectRecipe>(bytes.AsSpan(0, size), Json); }
        catch (JsonException error) { throw new InvalidDataException("This is not a valid GMPDT effect recipe.", error); }
        if (recipe == null || !recipe.IsValid())
            throw new InvalidDataException("Unsupported effect recipe version, effect, or parameter value.");
        return recipe;
    }

    internal void Write(Stream stream)
    {
        if (!IsValid()) throw new InvalidDataException("Give the recipe a name and include at least one valid effect.");
        JsonSerializer.Serialize(stream, this, Json);
    }
}
