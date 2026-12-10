// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

/// <summary>Display-only units for a downscaled built-in effect preview.</summary>
internal static class EffectDragPreviewPolicy
{
    internal static bool CanUse(Effect effect)
    {
        if (effect?.Run == null || effect.Special != null || effect.PluginEffectId != null ||
            effect.Ps is not { Length: > 0 } parameters)
            return false;
        // Only registry identities can opt in. A custom, plugin, or test effect
        // must not inherit preview behavior merely by having a built-in's name.
        bool canonical = false;
        foreach (var candidate in Fx.Adjust)
            if (ReferenceEquals(candidate, effect)) { canonical = true; break; }
        if (!canonical)
            foreach (var candidate in Fx.Effects)
                if (ReferenceEquals(candidate, effect)) { canonical = true; break; }
        if (!canonical) return false;

        foreach (var parameter in parameters)
            if (IsSlider(parameter)) return true;
        return false;
    }

    internal static double[] ScaleValues(Effect effect, double[] values, double scale)
    {
        ArgumentNullException.ThrowIfNull(values);
        var proxy = (double[])values.Clone();
        if (!double.IsFinite(scale) || scale <= 0 || scale >= 1 || !CanUse(effect) ||
            proxy.Length != effect.Ps.Length)
            return proxy;

        for (int i = 0; i < proxy.Length; i++)
        {
            var parameter = effect.Ps[i];
            if (!IsSlider(parameter) || !Fx.IsValidParameter(parameter, values[i]) ||
                !IsPixelDistance(effect.Name, parameter.Name))
                continue;

            double scaled = values[i] * scale;
            proxy[i] = parameter.Int
                ? Math.Clamp(Math.Round(scaled), Math.Ceiling(parameter.Min), Math.Floor(parameter.Max))
                : Math.Clamp(scaled, parameter.Min, parameter.Max);
        }
        return proxy;
    }

    private static bool IsSlider(Param parameter) =>
        parameter != null && parameter.Choices == null && !parameter.Color && parameter.ColorSlot == 0 &&
        double.IsFinite(parameter.Min) && double.IsFinite(parameter.Max) && parameter.Max > parameter.Min;

    private static bool IsPixelDistance(string effect, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('%')) return false;
        if (name.EndsWith(" (px)", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(" [px]", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(" px", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(" pixels", StringComparison.OrdinalIgnoreCase))
            return true;

        // Vignette's historical "Radius" label actually means percentage of
        // the corner distance. Bare Width/Size/Offset/Scale/Length/Wavelength
        // are also ambiguous; opt in only known meanings, not substrings.
        return (effect, name) switch
        {
            ("Vignette", "Radius") => false,
            (_, "Radius" or "Blur radius" or "Field radius" or "Distance" or
                "Block size" or "Cell size" or "Tile size" or "Fragment size" or
                "Band height" or "Offset X" or "Offset Y") => true,
            ("Chromatic Aberration" or "Glitch", "Offset") => true,
            ("Rain Streaks", "Length") => true,
            _ => false,
        };
    }
}
