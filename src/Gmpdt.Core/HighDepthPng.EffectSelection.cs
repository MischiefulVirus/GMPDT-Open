// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    private const ushort EffectCoverageFull = ushort.MaxValue;

    private sealed record EffectCoverage(PrecisionTileRaster Weights, int Left, int Top, int Right, int Bottom);

    // Snapshot a caller's coverage once, on a single thread. It is an output mask,
    // not a replacement for the blur kernel's real source samples.
    private EffectCoverage? CaptureEffectCoverage(Func<int, int, ushort> selection)
    {
        int left = Width, top = Height, right = 0, bottom = 0;
        PrecisionTileRaster.Editor? weights = null;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                ushort value = selection(x, y);
                if (value == 0) continue;
                weights ??= PrecisionTileRaster.Blank(Width, Height, 1).Edit();
                weights.Set(x, y, 0, value);
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x + 1);
                bottom = Math.Max(bottom, y + 1);
            }
        return weights == null ? null : new EffectCoverage(weights.Freeze(), left, top, right, bottom);
    }

    private HighDepthPng ApplyEffectCoverage(EffectCoverage coverage,
        Func<int, int, (ushort R, ushort G, ushort B, ushort A)> effectAt,
        bool blendAlpha, bool linearSrgb = false)
    {
        bool keyed = colorChunks.ContainsKey(0x74524E53);
        int colorCount = IsGrayscale ? 1 : 3;
        int stride = channels + (keyed ? 1 : 0);
        PrecisionTileRaster.Editor? editor = null;
        for (int y = coverage.Top; y < coverage.Bottom; y++)
            for (int x = coverage.Left; x < coverage.Right; x++)
            {
                ushort amount = coverage.Weights.Get(x, y, 0);
                if (amount == 0) continue;
                var original = Pixel(x, y);
                var filtered = effectAt(x, y);
                var result = amount == EffectCoverageFull ? filtered
                    : blendAlpha ? MixPremultiplied(original, filtered, amount, linearSrgb)
                    : (MixEffectChannel(original.R, filtered.R, amount),
                        MixEffectChannel(original.G, filtered.G, amount),
                        MixEffectChannel(original.B, filtered.B, amount), original.A);
                if (result == original) continue;
                editor ??= keyed ? ExpandKeyedAlpha(stride) : samples.Edit();
                WriteWorkingPixel(editor, x, y, result, colorCount, stride);
            }

        // Empty or already-matching output owns no new revision and does not lose
        // advisory PNG metadata or unnecessarily expand the original transparent key.
        if (editor == null) return this;
        var metadata = CloneMetadata();
        metadata.Remove(0x73424954); // sBIT no longer describes edited samples.
        if (keyed) metadata.Remove(0x74524E53);
        // The selection is local; color/transfer metadata and global bKGD stay intact.
        return new HighDepthPng(Width, Height, keyed ? (IsGrayscale ? (byte)4 : (byte)6) : colorType,
            stride, editor.Freeze(), metadata);
    }

    private PrecisionTileRaster.Editor ExpandKeyedAlpha(int stride)
    {
        int colors = IsGrayscale ? 1 : 3;
        var editor = PrecisionTileRaster.Blank(Width, Height, stride).Edit();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                WriteWorkingPixel(editor, x, y, Pixel(x, y), colors, stride);
        return editor;
    }

    private static void WriteWorkingPixel(PrecisionTileRaster.Editor pixels, int x, int y,
        (ushort R, ushort G, ushort B, ushort A) value, int colorCount, int stride)
    {
        pixels.Set(x, y, 0, value.R);
        if (colorCount > 1)
        {
            pixels.Set(x, y, 1, value.G);
            pixels.Set(x, y, 2, value.B);
        }
        if (stride > colorCount) pixels.Set(x, y, colorCount, value.A);
    }

    private static ushort MixEffectChannel(ushort original, ushort effect, ushort amount) =>
        (ushort)(((long)original * (EffectCoverageFull - amount) + (long)effect * amount + EffectCoverageFull / 2)
            / EffectCoverageFull);

    private static (ushort R, ushort G, ushort B, ushort A) MixPremultiplied(
        (ushort R, ushort G, ushort B, ushort A) original, (ushort R, ushort G, ushort B, ushort A) filtered,
        ushort coverage, bool linearSrgb)
    {
        long oldWeight = (long)original.A * (EffectCoverageFull - coverage);
        long newWeight = (long)filtered.A * coverage;
        long total = oldWeight + newWeight;
        ushort alpha = (ushort)((total + EffectCoverageFull / 2) / EffectCoverageFull);
        if (alpha == 0) return (original.R, original.G, original.B, 0);

        return (MixColor(original.R, filtered.R), MixColor(original.G, filtered.G), MixColor(original.B, filtered.B), alpha);

        ushort MixColor(ushort before, ushort after) => !linearSrgb
            ? (ushort)((before * oldWeight + after * newWeight + total / 2) / total)
            : SrgbCurve.End((SrgbCurve.Linear[before] * oldWeight + SrgbCurve.Linear[after] * newWeight) / total, true);
    }
}
