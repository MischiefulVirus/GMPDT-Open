// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

internal static partial class AnimeBrushPresets
{
    private static (BrushPreset Preset, string UseCase)[] Render() =>
    [
        (WithRenderMask(new("Powder Puff Wedge", Rotation: -12, DefaultSize: 48, DefaultHardness: 28,
            DefaultSpacing: 15, Opacity: .48f, Advanced: new(PressureSize: false, PressureOpacity: true,
                MinimumOpacity: .18f, Flow: .29f)),
            static (x, y) => RenderOval(x, y / (.78f - .21f * x), .94f, .92f, .88f)
                * (.68f - .28f * x)),
            "Dab the broad end over the apple of the cheek. The faint, narrower end carries the blush toward the nose."),

        (WithRenderMask(new("Jaw Contact Glaze", FollowStroke: true, DefaultSize: 30, DefaultHardness: 60,
            DefaultSpacing: 8, Opacity: .67f, Stabilization: .46f,
            Advanced: new(PressureSize: true, PressureOpacity: true, MinimumWidth: .54f, MinimumOpacity: .28f, Flow: .61f)),
            static (x, y) => RenderOval(x, y - .09f, .94f, .83f, .77f) * RenderRamp((y + .31f) / .13f)),
            "Draw along the underside of a jaw or cuff. One edge holds the contact line while the other fades; reverse direction to flip it."),

        (WithRenderMask(new("Lip Jelly Glint", Rotation: -12, DefaultSize: 17, DefaultHardness: 86,
            DefaultSpacing: 80, Opacity: .91f, Advanced: new(PressureSize: true, PressureOpacity: true,
                MinimumWidth: .60f, MinimumOpacity: .38f)),
            static (x, y) => MathF.Max(RenderOval(x + .2f, y - .05f, .53f, .19f, .38f),
                .65f * RenderOval(x - .55f, y + .10f, .13f, .10f, .45f))),
            "Tap once on the lower lip to place a short reflection and a smaller, separate bead of light."),

        (WithRenderMask(new("Chiffon Turned Hem", FollowStroke: true, DefaultSize: 21, DefaultHardness: 65,
            DefaultSpacing: 8, Opacity: .67f, Stabilization: .52f,
            Advanced: new(PressureSize: true, PressureOpacity: true, MinimumWidth: .55f, MinimumOpacity: .30f,
                Flow: .73f, EndTaper: .26f, EndTaperLength: 1.4f)),
            static (x, y) => MathF.Max(.17f * RenderOval(x, y, .92f, .40f, .40f),
                MathF.Max(RenderOval(x, y + .27f, .86f, .088f, .47f),
                    .55f * RenderOval(x, y - .27f, .78f, .088f, .56f)))),
            "Trace a sheer sleeve or bow: the folded edge makes two fine rails with a translucent strip in between."),

        (WithRenderMask(new("Satin Fold Flash", FollowStroke: true, DefaultSize: 33, DefaultHardness: 68,
            DefaultSpacing: 9, Opacity: .87f, Taper: .32f, Stabilization: .54f,
            Advanced: new(PressureSize: true, PressureOpacity: false, MinimumWidth: .24f,
                EndTaper: .71f, EndTaperLength: 2f)),
            static (x, y) => MathF.Max(RenderOval(x, y + .19f, .89f, .14f, .38f),
                .43f * RenderOval(x + .12f, y - .07f, .73f, .49f, .91f))),
            "Pull the bright stripe along the crest of a satin fold. Its soft shoulder describes the turn back into shadow."),

        (WithRenderMask(new("Wool Bounce Scumble", Rotation: -18, DefaultSize: 39, DefaultHardness: 44,
            DefaultSpacing: 13, Opacity: .72f, Advanced: new(PressureSize: false, PressureOpacity: true,
                MinimumOpacity: .19f, Flow: .56f, PaperTexture: RenderWeave())),
            static (x, y) => RenderOval(x, y, .91f, .63f, .60f)),
            "Skim reflected light across a dark knit cuff. The small staggered weave stays put when you pass over it again."),

        (WithRenderMask(new("Windowlight Veil", Rotation: -23, DefaultSize: 124, DefaultHardness: 20,
            DefaultSpacing: 13, Opacity: .39f, Advanced: new(PressureSize: false, PressureOpacity: true,
                MinimumOpacity: .28f, Flow: .26f)),
            static (x, y) => RenderRamp((.95f - MathF.Abs(x)) / .42f)
                * RenderRamp((.86f - MathF.Abs(y + .05f)) / .64f)),
            "Wash amber or blue across a portrait on a separate layer. The wide oblong tip suggests window light without a round hotspot."),
    ];

    // Locally drawn alpha masks. Sample once while building the catalog, not on the stroke path.
    private static BrushPreset WithRenderMask(BrushPreset preset, Func<float, float, float> sample)
    {
        const int side = 64;
        var tip = new byte[side * side];
        for (int row = 0; row < side; row++)
        for (int col = 0; col < side; col++)
        {
            float coverage = 0;
            for (int v = 0; v < 2; v++)
            for (int u = 0; u < 2; u++)
            {
                float x = (2 * col + u + .5f) / side - 1;
                float y = (2 * row + v + .5f) / side - 1;
                coverage += sample(x, y);
            }
            tip[row * side + col] = (byte)(255f * Math.Clamp(coverage * .25f, 0f, 1f) + .5f);
        }
        return preset with { Tip = tip, TipWidth = side, TipHeight = side };
    }

    private static float RenderOval(float x, float y, float rx, float ry, float feather)
    {
        x /= rx;
        y /= ry;
        return RenderRamp((1 - MathF.Sqrt(x * x + y * y)) / feather);
    }

    private static float RenderRamp(float value)
    {
        float t = Math.Clamp(value, 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private static BrushPaperTexture RenderWeave()
    {
        const int side = 8;
        var rgba = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            int offset = (y * side + x) * 4;
            // Alternate the direction of the raised threads in adjacent 4px squares.
            bool horizontal = ((x / 4 + y / 4) & 1) == 0;
            int thread = (horizontal ? y : x) % 4;
            byte level = thread switch { 0 => 47, 1 => 189, 2 => 247, _ => 117 };
            rgba[offset] = rgba[offset + 1] = rgba[offset + 2] = level;
            rgba[offset + 3] = 255;
        }
        return new(new BrushMaterial(side, side, rgba), Strength: .90f, MinimumDepth: .06f);
    }
}
