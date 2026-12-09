// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal readonly record struct GradientStop(ushort R, ushort G, ushort B, ushort A = ushort.MaxValue);

    /// <summary>Apply a two-stop, endpoint-clamped linear gradient to this layer's native
    /// samples. Coordinates are in image pixels, with the center of pixel (0,0) at (0.5,0.5).
    /// Crossfade stops in premultiplied form so transparent-stop RGB never bleeds.
    /// Apply selection to the gradient alpha, then source-over the existing layer.
    /// </summary>
    internal HighDepthPng WithLinearGradient(GradientStop first, GradientStop last,
        double fromX, double fromY, double toX, double toY, PrecisionSelection? selection = null, bool linearSrgb = false)
    {
        const int Full = ushort.MaxValue;
        const uint KeyedTransparency = 0x74524E53, SignificantBits = 0x73424954;
        bool validX = CoordinateValid(fromX) && CoordinateValid(toX);
        bool validY = CoordinateValid(fromY) && CoordinateValid(toY);
        if (!validX || !validY)
            throw new ArgumentOutOfRangeException(nameof(fromX), "Gradient endpoints must be finite image coordinates.");
        if (selection != null && (selection.Width != Width || selection.Height != Height))
            throw new ArgumentException("The precision selection must match the layer dimensions.", nameof(selection));
        if (linearSrgb && (!SupportsLinearSrgb || colorChunks.ContainsKey(0x63494350) ||
                           colorChunks.ContainsKey(0x6D444356) || colorChunks.ContainsKey(0x634C4C49)))
            throw new ArgumentException("Linear gradient requires a supported sRGB color encoding.", nameof(linearSrgb));
        bool gray = IsGrayscale;
        if (gray && ((first.A != 0 && !Gray(first)) || (last.A != 0 && !Gray(last))))
            throw new ArgumentException("Use equal red, green and blue values on a grayscale precision layer.");

        double dx = toX - fromX, dy = toY - fromY, lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 1e-12 || (first.A == 0 && last.A == 0) || selection?.IsEmpty == true) return this;

        bool keyed = colorChunks.ContainsKey(KeyedTransparency);
        int colorCount = gray ? 1 : 3, stride = channels + (keyed ? 1 : 0);
        PrecisionTileRaster.Editor? result = null;
        double Decode(ushort value) => linearSrgb ? SrgbCurve.Linear[value] : value / (double)Full;
        var c0 = (R: Decode(first.R), G: Decode(first.G), B: Decode(first.B));
        var c1 = (R: Decode(last.R), G: Decode(last.G), B: Decode(last.B));

        for (int y = 0; y < Height; y++)
        {
            double row = (y + .5 - fromY) * dy;
            for (int x = 0; x < Width; x++)
            {
                ushort clip = selection?.GetCoverage(x, y) ?? Full;
                if (clip == 0) continue;
                double t = Math.Clamp(((x + .5 - fromX) * dx + row) / lengthSquared, 0, 1);
                double w0 = first.A * (1 - t), w1 = last.A * t, stopAlpha = w0 + w1;
                if (stopAlpha <= 0) continue;
                // Geometry, stop alpha, and selection use the same 16-bit
                // quantization in paint and print, with deliberate round-half-up.
                int ink = (int)Math.Round(stopAlpha * clip / Full, MidpointRounding.AwayFromZero);
                if (ink == 0) continue;

                var original = Pixel(x, y);
                long priorWeight = (long)original.A * (Full - ink);
                long paintWeight = (long)ink * Full;
                long total = priorWeight + paintWeight;
                ushort a = (ushort)((total + Full / 2) / Full);
                ushort r = Blend(original.R, c0.R, c1.R);
                ushort g = gray ? r : Blend(original.G, c0.G, c1.G);
                ushort b = gray ? r : Blend(original.B, c0.B, c1.B);
                if (r == original.R && g == original.G && b == original.B && a == original.A) continue;
                result ??= keyed ? ResolveGradientTransparency(colorCount) : samples.Edit();
                result.Set(x, y, 0, r);
                if (!gray)
                {
                    result.Set(x, y, 1, g);
                    result.Set(x, y, 2, b);
                }
                if (stride > colorCount) result.Set(x, y, colorCount, a);

                ushort Blend(ushort old, double start, double end)
                {
                    double gradient = (start * w0 + end * w1) / stopAlpha;
                    return SrgbCurve.End((Decode(old) * priorWeight + gradient * paintWeight) / total, linearSrgb);
                }
            }
        }

        if (result == null) return this;
        var metadata = CloneMetadata();
        metadata.Remove(KeyedTransparency);
        metadata.Remove(SignificantBits);
        return new HighDepthPng(Width, Height, keyed ? (gray ? (byte)4 : (byte)6) : colorType, stride, result.Freeze(), metadata);

        static bool CoordinateValid(double value) => double.IsFinite(value) && Math.Abs(value) <= MaxSide * 4d;
        static bool Gray(GradientStop stop) => stop.R == stop.G && stop.G == stop.B;
    }

    private PrecisionTileRaster.Editor ResolveGradientTransparency(int colorCount)
    {
        var raster = PrecisionTileRaster.Blank(Width, Height, colorCount + 1).Edit();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var prior = Pixel(x, y);
                raster.Set(x, y, 0, prior.R);
                if (colorCount == 3)
                {
                    raster.Set(x, y, 1, prior.G);
                    raster.Set(x, y, 2, prior.B);
                }
                raster.Set(x, y, colorCount, prior.A);
            }
        return raster;
    }
}
