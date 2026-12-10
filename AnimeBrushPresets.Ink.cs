namespace PaintClone;

internal static partial class AnimeBrushPresets
{
    private static (BrushPreset Preset, string UseCase)[] Ink() =>
    [
        (new BrushPreset("Cheek Contour", Taper: .46f, Stabilization: .54f, DefaultSize: 5,
            DefaultHardness: 95, DefaultSpacing: 7,
            Advanced: new(PressureSize: true, PressureOpacity: false, MinimumWidth: .33f,
                EndTaper: .54f, EndTaperLength: 1.3f,
                InputCurves: new(PressureSize: new(.34f, .49f, .68f, .88f, 1f)))),
            "Trace the cheek and jaw with a smooth line that lightens at the chin without fading to gray."),

        (new BrushPreset("Lid Wing", Rotation: 90, Taper: .06f, Stabilization: .29f,
            DefaultSize: 12, DefaultHardness: 100, DefaultSpacing: 5,
            Advanced: new(PressureSize: true, PressureOpacity: false, MinimumWidth: .20f,
                EndTaper: .93f, EndTaperLength: 2.4f))
            .WithTip(BrushTipLibrary.Shape.Nib, .46f, .13f),
            "Draw the broad upper lid across the eye, then flick upward for a pointed outer wing."),

        (new BrushPreset("Lower Lash Tick", Taper: 0, Stabilization: .08f, DefaultSize: 4,
            DefaultHardness: 100, DefaultSpacing: 6,
            Advanced: new(PressureSize: true, PressureOpacity: false, MinimumWidth: .45f,
                EndTaper: .88f, EndTaperLength: .8f)),
            "Pull short strokes out from the lower lid for individual lashes with a firm root and fine point."),

        (new BrushPreset("Loose Hair Wisp", Taper: .63f, Stabilization: .34f, DefaultSize: 4,
            DefaultHardness: 87, DefaultSpacing: 6,
            Advanced: new(PressureSize: true, PressureOpacity: false, MinimumWidth: .17f,
                SpeedWidth: -.26f, EndTaper: .98f, EndTaperLength: 5.5f)),
            "Sweep a long flyaway beyond the main hair mass and let the end narrow to a single strand."),

        (new BrushPreset("Costume Seam Liner", Stabilization: .23f, DefaultSize: 2,
            DefaultHardness: 100, DefaultSpacing: 8,
            Advanced: new(PressureSize: false, PressureOpacity: false, MinimumWidth: 1f, MinimumOpacity: 1f)),
            "Rule the seams on a school blazer or the edges of a hair clip at one consistent weight."),

        (new BrushPreset("Sprite Silhouette Ink", FollowStroke: true, Taper: .11f, Stabilization: .45f,
            DefaultSize: 14, DefaultHardness: 100, DefaultSpacing: 5,
            Advanced: new(PressureSize: true, PressureOpacity: false, MinimumWidth: .62f,
                EndTaper: .18f, EndTaperLength: .8f))
            .WithTip(BrushTipLibrary.Shape.Flat, .77f, .14f),
            "Ink the sprite's outer silhouette with a broad, nearly uniform edge that stays readable against a busy backdrop."),

        (new BrushPreset("Cleanup Pencil", Grain: .35f, TextureScale: .64f, Stabilization: .17f,
            Taper: .13f, DefaultSize: 7, DefaultHardness: 76, DefaultSpacing: 8, Opacity: .66f,
            Advanced: new(PressureSize: true, PressureOpacity: true, MinimumWidth: .45f,
                MinimumOpacity: .30f, Flow: .8f))
            .WithTip(BrushTipLibrary.Shape.Chalk, .79f, .48f),
            "Test a corrected cheek or collar over the rough sketch, pressing harder to pick out the contour worth inking.")
    ];
}
