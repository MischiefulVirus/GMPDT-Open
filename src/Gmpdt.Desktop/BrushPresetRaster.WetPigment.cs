// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using Imaging = System.Drawing.Imaging;
using SD = System.Drawing;

namespace PaintClone;

internal sealed partial class BrushPresetRaster
{
    private readonly WetPigmentState wetPigment;
    private readonly byte[] pigmentSelection;
    private bool RequiresPresetDabs => preset.RequiresDabs || wetPigment != null;

    private sealed class WetPigmentState(BrushWetPigment options)
    {
        private const float Empty = 1f / 4096;
        private float fresh = options.Load;
        private Vector3 damp;
        private float carried;
        private bool hasPrevious;
        private SD.PointF previous;
        private int carriedColor;
        private int carriedFraction;

        public float Pickup => options.Pickup;
        public float DepositedOpacity => (fresh + carried) * (1 - .9f * options.Dilution);

        public void Reset()
        {
            fresh = options.Load;
            damp = default;
            carried = 0;
            hasPrevious = false;
            carriedColor = carriedFraction = 0;
        }

        public void Advance(SD.PointF center, float diameter, Vector3 underlying, float alpha)
        {
            float dx = center.X - previous.X, dy = center.Y - previous.Y;
            // Interpret the sliders per quarter diameter, not per input
            // event or per dab, to keep spacing and coarse input predictable.
            float span = hasPrevious ? MathF.Sqrt(dx * dx + dy * dy) * 4 / Math.Max(1, diameter) : 1;
            if (!float.IsFinite(span)) span = 1;
            span = Math.Clamp(span, 0, 16);

            float reload = Rate(options.Replenishment, span);
            fresh += (options.Load - fresh) * reload;
            carried *= 1 - reload;

            float exchange = Rate(options.Pickup, span) * alpha;
            float remaining = carried * (1 - exchange);
            carried = remaining + exchange;
            if (carried >= Empty) damp = (damp * remaining + underlying * exchange) / carried;
            else carried = 0;
            fresh *= 1 - exchange;

            carriedFraction = carried > 0 ? Math.Clamp((int)(255 * carried / (fresh + carried) + .5f), 0, 255) : 0;
            carriedColor = ((int)(damp.X + .5f) << 16) | ((int)(damp.Y + .5f) << 8) | (int)(damp.Z + .5f);
            previous = center;
            hasPrevious = true;
        }

        public int MixWith(int foreground) => carriedFraction == 0 ? foreground :
            (foreground & unchecked((int)0xFF000000)) | (Px.Lerp(foreground, carriedColor, carriedFraction) & 0xFFFFFF);

        private static float Rate(float setting, float span) => span <= 0 || setting <= 0
            ? 0 : setting >= 1 ? 1 : 1 - MathF.Pow(1 - setting, span);
    }

    private unsafe void SampleWetPigment(WetPigmentState state, Imaging.BitmapData data,
        SD.Rectangle region, SD.PointF center, float localRadius)
    {
        // Nine bristle taps (center weighted twice) give inexpensive alpha-aware
        // pickup across a painted boundary. Opaque pigment is the only input:
        // transparent pixels, even ones containing hidden RGB, carry no paint.
        Vector3 weighted = default;
        float totalAlpha = 0;
        if (state.Pickup > 0)
        {
            for (int yi = -1; yi <= 1; yi++)
                for (int xi = -1; xi <= 1; xi++)
                {
                    int x = (int)MathF.Floor(center.X + xi * localRadius * .5f);
                    int y = (int)MathF.Floor(center.Y + yi * localRadius * .5f);
                    if (!region.Contains(x, y)) continue;
                    float weight = xi == 0 && yi == 0 ? 2 : 1;
                    if (pigmentSelection != null) weight *= pigmentSelection[y * width + x] / 255f;
                    if (weight <= 0) continue;
                    int index = (y & 63) * 64 + (x & 63);
                    // Don't sample the pigment we just laid down in this same
                    // stroke. Reading pre-stroke pixels also makes taper replay
                    // produce the same reservoir from the same input path.
                    int pixel = tiles.TryGetValue((x >> 6, y >> 6), out var tile) && tile.Coverage[index] > 0
                        ? tile.Original[index]
                        : ((int*)((byte*)data.Scan0 + (long)(y - region.Y) * data.Stride))[x - region.X];
                    float a = (pixel >>> 24) * weight / 255f;
                    totalAlpha += a;
                    weighted += new Vector3((pixel >> 16) & 255, (pixel >> 8) & 255, pixel & 255) * a;
                }
        }
        state.Advance(center, radius * 2,
            totalAlpha > 0 ? weighted / totalAlpha : default, Math.Clamp(totalAlpha / 10, 0, 1));
    }
}
