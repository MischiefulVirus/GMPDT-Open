// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

internal static partial class AnimeBrushPresets
{
    private static (BrushPreset Preset, string UseCase)[] Backgrounds() =>
    [
        (BgTip(new BrushPreset("Corridor Signwriter", FollowStroke: true, Stabilization: .63f,
                DefaultHardness: 100, DefaultSize: 17, DefaultSpacing: 6), BgTrim),
            "Pull once along a stair nosing, window frame or painted stripe in a school corridor. The chisel leaves a crisp lower edge and a worn upper lip."),
        (BgTip(new BrushPreset("Backlit Leaf Cluster", Seed: 2602, Scatter: .24f, Rotation: -9,
                RotationJitter: 33, DefaultSize: 36, DefaultSpacing: 58, Opacity: .89f,
                Advanced: new BrushAdvancedSettings(ScatterSizeJitter: .32f)), BgLeaves),
            "Tap a midtone along the edge of a tree canopy. Overlap a lighter cluster only on the sky-facing side; the gaps let the sky show through."),
        (BgTip(new BrushPreset("Summer Cloud Shelf", Seed: 2603, Scatter: .06f, RotationJitter: 5,
                DefaultSize: 94, DefaultSpacing: 29, Opacity: .55f,
                Advanced: new BrushAdvancedSettings(ScatterSizeJitter: .18f)), BgCloud),
            "Sweep sideways for a bank of distant cumulus. The lobed top stays readable while the underside fades into the sky."),
        (BgTip(new BrushPreset("Retaining Wall Chips", Seed: 2604, Grain: .26f, Scatter: .31f,
                RotationJitter: 48, DefaultSize: 32, DefaultSpacing: 76, Opacity: .72f,
                Advanced: new BrushAdvancedSettings(ScatterSizeJitter: .29f)), BgStone),
            "Tap a lighter stone colour on a concrete retaining wall or worn curb. Separate angular chips break up a flat fill without outlining every pebble."),
        (BgTip(new BrushPreset("Canal Light Ripples", Seed: 2605, Scatter: .11f, RotationJitter: 1,
                DefaultSize: 44, DefaultSpacing: 72, Opacity: .76f,
                Advanced: new BrushAdvancedSettings(ScatterSizeJitter: .22f)), BgRipples),
            "Drag down from a reflected shop sign on night water. The broken glints stay horizontal even when the stroke travels vertically."),
        (BgTip(new BrushPreset("Verge Grass Tuft", Seed: 2606, Scatter: .18f, RotationJitter: 8,
                DefaultSize: 39, DefaultSpacing: 64,
                Advanced: new BrushAdvancedSettings(ScatterSizeJitter: .28f)), BgGrass),
            "Draw sideways along a path or railway embankment. Five tapered blades share a low base, so the roots stay planted rather than following your hand."),
        (BgTip(new BrushPreset("School Desk Grain", Grain: .13f, FollowStroke: true,
                Stabilization: .46f, DefaultSize: 27, DefaultSpacing: 21, Opacity: .48f), BgTimber),
            "Pull with the length of a wooden desk or floorboard. Uneven grain lines split around a knot; leave the adjacent board untouched for contrast."),
    ];

    // Original unit-space alpha stencils. Rasterized once when the catalogue is built, not while painting.
    private static BrushPreset BgTip(BrushPreset p, Func<float, float, float> mask)
    {
        const int side = BrushTipLibrary.Side;
        var tip = new byte[side * side];
        for (int row = 0; row < side; row++)
        for (int col = 0; col < side; col++)
        {
            float x = (col + .5f) * (2f / side) - 1, y = (row + .5f) * (2f / side) - 1;
            tip[row * side + col] = (byte)(255 * BgUnit(mask(x, y)) + .5f);
        }
        return p with { TipWidth = side, TipHeight = side, Tip = tip };
    }

    private static float BgUnit(float a) => Math.Clamp(a, 0f, 1f);
    private static float BgAbs(float a) => MathF.Abs(a);

    private static float BgTrim(float x, float y)
    {
        float u = x - .30f * y;
        float edge = .33f + y - .035f * MathF.Cos(u * 17);
        return BgUnit((.82f - BgAbs(u)) / .035f) * BgUnit(edge / .20f) * BgUnit((.24f - y) / .04f);
    }

    private static float BgLeaves(float x, float y)
    {
        // A narrowing lens has two tips, unlike an ordinary scatter of oval dots.
        float Leaf(float cx, float cy, float cs, float sn, float a, float b)
        {
            float dx = x - cx, dy = y - cy, u = (dx*cs + dy*sn) / a;
            float v = (-dx*sn + dy*cs) / b;
            return BgUnit((1 - u*u - BgAbs(v)) * 4);
        }
        return MathF.Max(MathF.Max(Leaf(-.40f, -.18f, .77f, .64f, .37f, .13f),
                    Leaf(-.02f, -.43f, .38f, -.925f, .31f, .12f)),
                MathF.Max(Leaf(.34f, -.05f, .89f, -.46f, .38f, .14f),
                    MathF.Max(Leaf(.18f, .45f, .63f, .78f, .34f, .14f),
                        Leaf(-.42f, .30f, .98f, -.20f, .27f, .11f))));
    }

    private static float BgCloud(float x, float y)
    {
        float Puff(float cx, float cy, float rx, float ry)
        {
            float dx = (x - cx) / rx, dy = (y - cy) / ry;
            return BgUnit((1 - dx*dx - dy*dy) / .44f);
        }
        float mass = MathF.Max(MathF.Max(Puff(-.53f, .05f, .32f, .32f), Puff(-.19f, -.10f, .43f, .48f)),
                      MathF.Max(Puff(.22f, -.04f, .42f, .37f), Puff(.53f, .12f, .37f, .25f)));
        return mass * BgUnit((.48f - y) / .55f);
    }

    private static float BgStone(float x, float y)
    {
        float Chip(float cx, float cy, float rx, float ry, float slant)
        {
            float v = (y - cy) / ry, u = (x - cx - slant * (y - cy)) / rx;
            return BgUnit(MathF.Min(1 - BgAbs(v), MathF.Min(1 - BgAbs(u), 1.36f - BgAbs(u + .72f*v))) * 3.5f);
        }
        return MathF.Max(MathF.Max(Chip(-.40f, -.32f, .20f, .14f, -.7f), .65f * Chip(.08f, -.50f, .12f, .07f, .4f)),
                MathF.Max(Chip(.32f, .02f, .32f, .20f, -.37f), MathF.Max(.8f * Chip(-.35f, .32f, .24f, .10f, .6f),
                    .64f * Chip(.13f, .54f, .11f, .09f, -.2f))));
    }

    private static float BgRipples(float x, float y)
    {
        float Glint(float cx, float cy, float half, float height)
        {
            float u = (x - cx) / half;
            return BgUnit((1 - u*u - BgAbs(y - cy) / height) * 2);
        }
        return MathF.Max(MathF.Max(.7f * Glint(-.15f, -.45f, .32f, .060f), Glint(.14f, -.16f, .63f, .072f)),
            MathF.Max(Glint(-.45f, .12f, .34f, .065f), MathF.Max(.82f * Glint(.25f, .15f, .25f, .050f),
                .65f * Glint(-.06f, .48f, .51f, .059f))));
    }

    private static float BgGrass(float x, float y)
    {
        float Blade(float root, float lean, float height, float width)
        {
            float t = (.68f - y) / height;
            if (t < 0 || t > 1) return 0;
            float axis = root + lean * (.27f * t + .73f * t*t);
            return BgUnit((width * (1 - t) + .016f - BgAbs(x - axis)) / .036f) * BgUnit((1 - t) * 14);
        }
        return MathF.Max(MathF.Max(Blade(-.28f, -.40f, .86f, .12f), Blade(-.10f, -.24f, 1.31f, .13f)),
            MathF.Max(Blade(.01f, .14f, 1.49f, .13f), MathF.Max(Blade(.16f, .44f, 1.13f, .11f),
                Blade(.30f, .40f, .72f, .10f))));
    }

    private static float BgTimber(float x, float y)
    {
        float knot = MathF.Max(0, 1 - 2.2f * (x + .13f) * (x + .13f));
        float envelope = BgUnit((.89f - BgAbs(x)) / .26f);
        float line(float shift, float bow, float width) =>
            BgUnit((width - BgAbs(y - shift - bow * knot*knot - .021f * MathF.Sin(6*x + shift*8))) / .04f);
        return envelope * MathF.Max(.8f * line(-.23f, -.19f, .065f),
            MathF.Max(line(-.16f, .085f, .054f), MathF.Max(.68f * line(.04f, .12f, .061f), line(.33f, .04f, .049f))));
    }
}
