// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

internal static partial class AnimeBrushPresets
{
    private static (BrushPreset Preset, string UseCase)[] EyesHair() =>
    [
        (WithEyeHairTip(new("Upper Iris Glaze", DefaultSize: 42, DefaultHardness: 24,
                DefaultSpacing: 16, Opacity: .48f), UpperIris),
            "Clip to the iris, then sweep a dark iris color under the upper lid. The dab fades toward the pupil."),
        (WithEyeHairTip(new("Iris Radial Flecks", DefaultSize: 21, DefaultHardness: 95,
                DefaultSpacing: 112, Opacity: .74f), IrisFlecks),
            "Tap a lighter iris color below the pupil for three short, outward-pointing flecks. Rotate the tip for the corners."),
        (WithEyeHairTip(new("Lower Iris Crescent", DefaultSize: 34, DefaultHardness: 93,
                DefaultSpacing: 125, Opacity: .85f), IrisCrescent),
            "Tap once across the bottom of the iris in a bright local color; leave space between the crescent and the pupil."),
        (WithEyeHairTip(new("Window Catchlight Pair", DefaultSize: 19, DefaultHardness: 100,
                DefaultSpacing: 145), WindowCatchlight),
            "Tap near the same upper corner of both eyes for a broad window reflection and a smaller reflected point."),
        (WithEyeHairTip(new("Split Fringe Flash", DefaultSize: 48, DefaultHardness: 98,
                DefaultSpacing: 115, Opacity: .90f), FringeFlash),
            "Tap across a bang in a lighter hair color. Three broken wedges suggest a hard cel highlight without filling the part."),
        (WithEyeHairTip(new("Silk Filament Comb", DefaultSize: 24, DefaultHardness: 92,
                DefaultSpacing: 7, Opacity: .72f, FollowStroke: true, Taper: .30f,
                Stabilization: .53f), FilamentComb),
            "Pull along a lock, not across it: one stroke lays a bright strand with three finer, unevenly spaced neighbors."),
        (WithEyeHairTip(new("Backlit Strand Halo", DefaultSize: 16, DefaultHardness: 57,
                DefaultSpacing: 9, Opacity: .85f, FollowStroke: true, Stabilization: .52f,
                Advanced: new BrushAdvancedSettings(EndTaper: .28f)), BacklitStrand),
            "Trace the outermost loose hairs in the light color; a pinpoint core and faint soft fringe keep single strands legible on dark backgrounds."),
    ];

    // Original monochrome masks generated once at catalog initialization; the selected color supplies all pigment.
    private static BrushPreset WithEyeHairTip(BrushPreset preset, Func<float, float, float> sample)
    {
        const int side = 48;
        byte[] alpha = new byte[side * side];
        for (int y = 0; y < side; ++y)
        for (int x = 0; x < side; ++x)
        {
            float s = sample(2f * (x + .5f) / side - 1f, 2f * (y + .5f) / side - 1f);
            alpha[y * side + x] = (byte)MathF.Round(255f * Math.Clamp(s, 0f, 1f));
        }
        return preset with { TipWidth = side, TipHeight = side, Tip = alpha };
    }

    private static float UpperIris(float x, float y)
    {
        // Darkest against the lid; a rounded lower wash rather than a symmetrical airbrush halo.
        float v = (y + .17f) / .76f;
        float edge = (1f - MathF.Sqrt(x * x / .75f + v * v)) / .28f;
        float fade = Math.Clamp((.53f - y - .24f * x * x) / .83f, 0f, 1f);
        return Math.Clamp(edge, 0f, 1f) * fade * fade * (3f - 2f * fade);
    }

    // A tapered strip centered at (cx, cy); long axis is horizontal and slope sets the slant.
    private static float EyeHairShard(float x, float y, float cx, float cy, float halfLength, float halfWidth, float slope)
    {
        float along = x - cx, t = along / halfLength;
        if (MathF.Abs(t) >= 1) return 0;
        float width = halfWidth * (1f - t * t);
        return Math.Clamp(.5f + (width - MathF.Abs(y - cy - slope * along)) * 27f, 0f, 1f);
    }

    private static float IrisFlecks(float x, float y)
    {
        // Swap axes so the short facets point downward and fan out away from the pupil.
        float left = EyeHairShard(y, x, .02f, -.40f, .29f, .074f, -.36f);
        float middle = EyeHairShard(y, x, .10f, -.03f, .43f, .11f, -.035f);
        float right = EyeHairShard(y, x, -.03f, .36f, .24f, .068f, .43f);
        return Math.Max(middle, Math.Max(.77f * left, .93f * right));
    }

    private static float IrisCrescent(float x, float y)
    {
        float u = x / .81f;
        if (MathF.Abs(u) >= 1) return 0;
        float arc = .35f - .56f * u * u;
        float halfWidth = .104f * (1 - u * u);
        return Math.Clamp(.5f + (halfWidth - MathF.Abs(y - arc)) * 25f, 0f, 1f);
    }

    private static float WindowCatchlight(float x, float y)
    {
        // Softly rounded, slanted pane with a separate oval echo. No spray or random rotation.
        float v = y + .15f;
        float a = MathF.Abs(x + .18f - .24f * v) - .19f;
        float b = MathF.Abs(v) - .20f;
        float ap = Math.Max(0f, a), bp = Math.Max(0f, b);
        float pane = .092f - (MathF.Sqrt(ap * ap + bp * bp) + Math.Min(Math.Max(a, b), 0f));
        float u = (x - .39f) / .13f;
        float w = (y - .36f) / .112f;
        float echo = (1 - MathF.Sqrt(u * u + w * w)) * .112f;
        return Math.Clamp(.5f + 27f * Math.Max(pane, echo), 0f, 1f);
    }

    private static float FringeFlash(float x, float y)
    {
        float a = EyeHairShard(x, y, -.60f, -.10f, .23f, .14f, .31f);
        float b = EyeHairShard(x, y, -.045f, -.025f, .28f, .21f, -.17f);
        float c = EyeHairShard(x, y, .54f, -.13f, .22f, .12f, -.43f);
        return Math.Max(b, Math.Max(a, c));
    }

    private static float FilamentComb(float x, float y)
    {
        // Deliberately asymmetric: the broadest rail reads as the main strand at small sizes.
        float main = EyeHairShard(x, y, .05f, -.11f, .60f, .115f, 0f);
        float high = EyeHairShard(x, y, -.08f, -.48f, .36f, .058f, 0f);
        float close = EyeHairShard(x, y, .12f, .16f, .43f, .060f, 0f);
        float far = EyeHairShard(x, y, -.03f, .52f, .30f, .046f, 0f);
        return Math.Max(main, Math.Max(.60f * high, Math.Max(.82f * close, .45f * far)));
    }

    private static float BacklitStrand(float x, float y)
    {
        float u = x / .62f, v = y / .54f;
        float r = Math.Clamp(1f - MathF.Sqrt(u * u + v * v), 0f, 1f);
        float haze = .37f * r * r;
        float core = EyeHairShard(x, y, 0f, 0f, .43f, .066f, 0f);
        return Math.Max(core, haze);
    }
}
