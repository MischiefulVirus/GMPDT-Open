// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

internal static partial class AnimeBrushPresets
{
    private static (BrushPreset Preset, string UseCase)[] Accents() =>
    [
        (AccentTip("Wish Glint", 38, 126, Glint),
            "Tap once in white on a brooch or wet pavement: a long point and two pinpricks mark the brightest reflection."),
        (AccentTip("Lens Ghost Pair", 76, 144, Ghosts, opacity: .72f),
            "Tap along the line from the sun toward the camera to place two unequal, translucent flare rings."),
        (AccentTip("Impact Wedge", 72, 108, Fan),
            "Tap at the left side of an action panel; three tapered rays point right toward the subject. Rotate for other edges."),
        (AccentTip("Blush Dot Fade", 54, 110, DotFade),
            "Tap once beneath a cheek or nose in a muted rose for tidy staggered print dots that shrink toward the edge."),
        (AccentTip("Festival Paper Drift", 48, 69, Confetti, jitter: 49, scatter: .23f),
            "Draw a loose arc above a crowd for tumbling paper slips. Switch colors for a second pass."),
        (AccentTip("Display Glass Sweep", 62, 116, Glass, opacity: .68f),
            "Tap in a pale color over a phone or glasses lens for a wide diagonal reflection beside a narrow glint."),
        (AccentTip("Ribbon Topstitch", 18, 60, Stitch, follow: true),
            "Trace a lapel or a dialogue-box ribbon for two parallel rows of short stitches that turn with the stroke.")
    ];

    // Original scalar alpha fields in normalized tip space; 2x2 subpixels keep fine
    // dots and sloping edges legible at native size. No external stamp assets.
    private static BrushPreset AccentTip(string name, float diameter, int spacing,
        Func<float, float, float> field, float opacity = 1, float jitter = 0, float scatter = 0, bool follow = false)
    {
        const int side = 48;
        var mask = new byte[side * side];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            float alpha = 0;
            for (int j = 0; j < 2; j++)
            for (int i = 0; i < 2; i++)
            {
                float u = (2*x + i + .5f) / side - 1, v = (2*y + j + .5f) / side - 1;
                alpha += Math.Clamp(field(u, v), 0, 1);
            }
            mask[y * side + x] = (byte)MathF.Round(alpha * (255f / 4));
        }
        return new BrushPreset(name, DefaultSize: diameter, DefaultSpacing: spacing, DefaultHardness: 100,
            RotationJitter: jitter, Scatter: scatter, FollowStroke: follow, Opacity: opacity,
            TipWidth: side, TipHeight: side, Tip: mask);
    }

    private static float AccentRadius(float x, float y) => MathF.Sqrt(x*x + y*y);
    private static float AccentCut(float inside) => Math.Clamp(.5f + 32*inside, 0, 1);

    // Superelliptic arms taper into a concave diamond; two off-axis glints stay optically separate.
    private static float Glint(float x, float y)
    {
        float u = x + .06f, v = y - .02f;
        float arms = 1 - MathF.Sqrt(Math.Abs(u)/.59f) - MathF.Sqrt(Math.Abs(v)/.87f);
        return Math.Max(AccentCut(arms), Math.Max(
            AccentCut(.080f - AccentRadius(x-.48f,y+.44f)),
            AccentCut(.052f - AccentRadius(x+.43f,y-.37f))));
    }

    private static float Ghosts(float x, float y)
    {
        static float Ghost(float u, float v, float radius)
        {
            float d = AccentRadius(u,v)/radius;
            float rim = Math.Clamp(1 - Math.Abs(d-.82f)/.18f, 0, 1);
            return .16f*Math.Clamp((1-d)*5,0,1) + .63f*rim;
        }
        return Math.Max(Ghost(x+.26f,y+.18f,.50f), .85f*Ghost(x-.47f,y-.32f,.21f));
    }

    private static float Fan(float x, float y)
    {
        // Three staggered vanishing points, with a little negative space at their tips.
        static float Ray(float u, float v, float begin, float end, float fromY, float toY, float width)
        {
            float t = (u-begin)/(end-begin);
            if (t < 0 || t > 1) return 0;
            return AccentCut(width*(1-t) - Math.Abs(v - (fromY + (toY-fromY)*t)));
        }
        return Math.Max(Ray(x,y,-.73f,.66f,-.48f,-.06f,.078f),
            Math.Max(Ray(x,y,-.87f,.81f,-.04f,.015f,.055f), Ray(x,y,-.68f,.49f,.45f,.10f,.085f)));
    }

    private static float DotFade(float x, float y)
    {
        const float colPitch = .285f, rowPitch = .245f;
        int row = (int)MathF.Round(y/rowPitch);
        float cy = row*rowPitch, stagger = (row & 1)*colPitch*.5f;
        float cx = MathF.Round((x-stagger)/colPitch)*colPitch + stagger;
        float envelope = Math.Clamp(1 - AccentRadius(cx/.93f,cy/.70f), 0, 1);
        if (envelope <= 0) return 0;
        return AccentCut(.024f+.090f*envelope - AccentRadius(x-cx,y-cy));
    }

    private static float Confetti(float x, float y)
    {
        static float Slip(float u, float v, float cs, float sn, float w, float h)
        {
            float a = u*cs+v*sn, b = v*cs-u*sn;
            return AccentCut(Math.Min(w-Math.Abs(a+.25f*b),h-Math.Abs(b)));
        }
        return Math.Max(Slip(x+.36f,y+.31f,.86f,.50f,.23f,.085f),
            Math.Max(.68f*Slip(x-.42f,y+.08f,.42f,-.91f,.17f,.063f),
                .9f*Slip(x+.06f,y-.46f,.69f,-.72f,.11f,.11f)));
    }

    private static float Glass(float x, float y)
    {
        float along = .60f*x-.80f*y, across = .80f*x+.60f*y;
        float fade = Math.Clamp((.91f-Math.Abs(along))/.28f,0,1);
        return fade*Math.Max(.92f*AccentCut(.14f-Math.Abs(across+.12f)),
            .70f*AccentCut(.043f-Math.Abs(across-.18f)));
    }

    private static float Stitch(float x, float y)
    {
        float dx = Math.Max(0, Math.Abs(x)-.30f);
        return AccentCut(.075f - AccentRadius(dx, Math.Abs(y)-.21f));
    }
}
