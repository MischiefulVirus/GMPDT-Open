// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Drawing;

namespace PaintClone;

internal static class EffectPreviewArgbSampler
{
    internal static Bitmap? TryBorrow(int[] pixels, int width, int height, Rectangle bounds, Size size) =>
        ArgbViewportSampler.TrySample(pixels, width, height, bounds, size);

    internal static Bitmap Sample(int[] pixels, int width, int height, Rectangle bounds, Size size, bool allowBorrow = true)
    {
        if (allowBorrow && TryBorrow(pixels, width, height, bounds, size) is { } sampled)
            return sampled;

        // Compatibility fallback: exactly the original handoff, including
        // Skia sampling semantics. The full result remains Apply's input.
        using var rendered = Px.Make(width, height);
        Px.Set(rendered, pixels);
        return CanvasViewport.Sample(rendered, bounds, size);
    }
}
