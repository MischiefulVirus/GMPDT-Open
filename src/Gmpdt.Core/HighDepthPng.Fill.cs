// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal enum FillMode { Replace, SourceOver }

    /// <summary>
    /// Fill the four-connected region that matches the original seed in straight RGBA16.
    /// Zero selection is a traversal barrier. Partial coverage attenuates the write.
    /// </summary>
    internal HighDepthPng FloodFill(int seedX, int seedY, (ushort R, ushort G, ushort B, ushort A) color,
        ushort tolerance = 0, FillMode mode = FillMode.Replace, PrecisionSelection? selection = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckColorSeed(seedX, seedY);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (selection != null && (selection.Width != Width || selection.Height != Height))
            throw new ArgumentException("The precision selection must match the layer dimensions.", nameof(selection));
        bool gray = IsGrayscale;
        if (gray && (color.R != color.G || color.G != color.B))
            throw new ArgumentException("Use equal red, green and blue values on a grayscale PNG.", nameof(color));
        if (selection?.GetCoverage(seedX, seedY) == 0 || (mode == FillMode.SourceOver && color.A == 0))
            return this;

        const int full = ushort.MaxValue;
        var seed = Pixel(seedX, seedY);
        if (tolerance == 0 && mode == FillMode.Replace && seed == color) return this;
        int colorChannels = gray ? 1 : 3;
        bool hasKey = colorChunks.ContainsKey(0x74524E53);
        bool addAlpha = channels == colorChannels && (hasKey || mode == FillMode.Replace && color.A < full);
        int outputChannels = channels + (addAlpha ? 1 : 0);
        byte outputType = addAlpha ? (byte)(gray ? 4 : 6) : colorType;
        PrecisionTileRaster.Editor? edits = null;

        VisitMatchingRegion(seedX, seedY, seed, tolerance, true, selection,
            (x, y, original, strength) =>
            {
                var after = FillPixel(original, color, strength, mode);
                if (after == original) return;
                edits ??= addAlpha ? CopyWithExplicitAlpha() : samples.Edit();
                edits.Set(x, y, 0, after.R);
                if (!gray)
                {
                    edits.Set(x, y, 1, after.G);
                    edits.Set(x, y, 2, after.B);
                }
                if (outputChannels > colorChannels) edits.Set(x, y, outputChannels - 1, after.A);
            }, cancellationToken);
        if (edits == null) return this;
        var metadata = CloneMetadata();
        if (addAlpha) metadata.Remove(0x74524E53); // exact stored alpha now replaces the key
        metadata.Remove(0x73424954); // old sBIT may not describe new arbitrary 16-bit samples
        return new HighDepthPng(Width, Height, outputType, outputChannels, edits.Freeze(), metadata);

        PrecisionTileRaster.Editor CopyWithExplicitAlpha()
        {
            var result = PrecisionTileRaster.Blank(Width, Height, outputChannels).Edit();
            Span<ushort> raw = stackalloc ushort[4];
            for (int y = 0; y < Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int x = 0; x < Width; x++)
                {
                    samples.CopyPixelTo(x, y, raw);
                    for (int c = 0; c < colorChannels; c++) result.Set(x, y, c, raw[c]);
                    result.Set(x, y, colorChannels, hasKey ? Pixel(x, y).A : ushort.MaxValue);
                }
            }
            return result;
        }
    }

    private static (ushort R, ushort G, ushort B, ushort A) FillPixel(
        (ushort R, ushort G, ushort B, ushort A) original,
        (ushort R, ushort G, ushort B, ushort A) color, ushort strength, FillMode mode)
    {
        const long full = ushort.MaxValue;
        if (mode == FillMode.Replace && strength == full) return color;

        long a, b;
        if (mode == FillMode.SourceOver)
        {
            long effective = (color.A * (long)strength + full / 2) / full;
            if (effective == 0) return original;
            a = original.A * (full - effective);
            b = effective * full;
        }
        else
        {
            // Premultiplied replacement interpolation prevents hidden RGB framing
            // a partially covered edge. If both alphas are zero, keep the intended RGB.
            a = original.A * (full - strength);
            b = color.A * (long)strength;
        }
        long sum = a + b;
        ushort Mix(ushort before, ushort after) => sum == 0
            ? (ushort)((before * (full - strength) + after * (long)strength + full / 2) / full)
            : (ushort)((before * a + after * b + sum / 2) / sum);
        return (Mix(original.R, color.R), Mix(original.G, color.G), Mix(original.B, color.B),
            (ushort)((sum + full / 2) / full));
    }
}
