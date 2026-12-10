// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

internal static partial class AnimeBrushPresets
{
    private static (BrushPreset Preset, string UseCase)[] Cels() =>
    [
        (CelTip(new BrushPreset("Flatting Sled", DefaultHardness: 100, DefaultSize: 58,
                DefaultSpacing: 8, Stabilization: .16f,
                Advanced: new BrushAdvancedSettings(PressureSize: false, PressureOpacity: false)),
            (x, y) => x >= -.68f && (x <= .14f
                ? MathF.Abs(y) <= .63f
                : (x - .14f) * (x - .14f) + y * y <= .63f * .63f)),
            "Block in a blazer or a wall with the broad face; the flat left edge can run right up to a vertical outline."),

        (CelTip(new BrushPreset("Collar Corner Wedge", DefaultHardness: 100, DefaultSize: 28,
                DefaultSpacing: 6, Stabilization: .22f,
                Advanced: new BrushAdvancedSettings(PressureSize: true, PressureOpacity: false, MinimumWidth: .32f)),
            (x, y) => x >= -.63f && MathF.Abs(y + .07f) <= (.90f - x) * .38f),
            "Aim the right-hand point into the V between a shirt collar and a necktie, then pull left to fill the cast shadow."),

        (CelTip(new BrushPreset("Pleat Valley", DefaultHardness: 100, DefaultSize: 55, DefaultSpacing: 108,
                Advanced: new BrushAdvancedSettings(PressureSize: false, PressureOpacity: false)),
            (x, y) =>
            {
                // Broad end at the waistband, a single offset point toward the hem.
                float t = (y + .78f) / 1.67f;
                return t >= 0 && t <= 1 && x >= -.32f + .55f * t && x <= .38f - .15f * t;
            }),
            "Tap just below a waistband to put down a long triangular pleat shadow that ends in a point toward the hem."),

        (CelTip(new BrushPreset("Under-Chin Crescent", DefaultHardness: 100, DefaultSize: 48, DefaultSpacing: 120,
                Advanced: new BrushAdvancedSettings(PressureSize: false, PressureOpacity: false)),
            (x, y) =>
            {
                float span = 1 - x * x / (.91f * .91f);
                return span > 0 && MathF.Abs(y - (.23f - .72f * x * x)) <= .20f * span;
            }),
            "Tap a darker skin flat below the jaw for a curved neck shadow that narrows to a point on both sides."),

        (new BrushPreset("Contact Sliver", Taper: .78f, FollowStroke: true, Stabilization: .47f,
                DefaultHardness: 100, DefaultSize: 10, DefaultSpacing: 6,
                Advanced: new BrushAdvancedSettings(PressureSize: true, PressureOpacity: false, MinimumWidth: .18f,
                    EndTaper: .90f, EndTaperLength: 3.20f))
                .WithTip(BrushTipLibrary.Shape.Nib, .61f, .12f),
            "Trace the little dark gap where a sleeve presses against the torso; the narrow stroke tapers instead of fading."),

        (CelTip(new BrushPreset("Uniform Piping Pair", FollowStroke: true, Stabilization: .43f,
                DefaultHardness: 100, DefaultSize: 22, DefaultSpacing: 7,
                Advanced: new BrushAdvancedSettings(PressureSize: false, PressureOpacity: false)),
            (x, y) => MathF.Abs(x) <= .38f && ((y >= -.49f && y <= -.29f) || (y >= .04f && y <= .40f))),
            "Draw both stripes of a sailor collar in one stroke while leaving the base fabric visible between them."),

        (CelTip(new BrushPreset("Hem Stitch Dashes", FollowStroke: true, Stabilization: .23f,
                DefaultHardness: 100, DefaultSize: 14, DefaultSpacing: 90,
                Advanced: new BrushAdvancedSettings(PressureSize: false, PressureOpacity: false)),
            (x, y) => MathF.Abs(x) <= .53f && MathF.Abs(y + .28f * x) <= .13f &&
                MathF.Abs(x) + .65f * MathF.Abs(y + .28f * x) <= .56f),
            "Follow a hem with short, slanted stitches; each dash leaves a clean break before the next one.")
    ];

    // Original silhouettes in tip-local coordinates; supersampling only antialiases the
    // perimeter and keeps the flat interiors fully opaque. No imported brush assets.
    private static BrushPreset CelTip(BrushPreset brush, Func<float, float, bool> inside)
    {
        const int side = BrushTipLibrary.Side, samples = 3;
        byte[] mask = new byte[side * side];
        for (int row = 0; row < side; row++)
        for (int col = 0; col < side; col++)
        {
            int hits = 0;
            for (int sy = 0; sy < samples; sy++)
            for (int sx = 0; sx < samples; sx++)
                if (inside(2f * (col + (sx + .5f) / samples) / side - 1,
                           2f * (row + (sy + .5f) / samples) / side - 1))
                    hits++;
            mask[row * side + col] = (byte)((255 * hits + samples * samples / 2) / (samples * samples));
        }
        return brush with { Tip = mask, TipWidth = side, TipHeight = side };
    }
}
