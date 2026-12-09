// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone;

/// <summary>Original comic emphasis rays drawn from the page edge toward a circular subject opening.
/// These are straight, finitely tapered ink strokes, not a warped angular pattern.</summary>
internal static class SeaUrchinEmphasisLines
{
    internal const int MaximumPixels = 16_777_216, MinimumDensity = 8, MaximumDensity = 256;

    internal readonly record struct Options(double CenterX, double CenterY, double Opening, double Taper,
        int Density, double WidthPixels, double LengthVariation, double Opacity, int InkArgb, int Seed)
    {
        internal static Options Default => new(.5, .5, .42, .88, 72, 5.5, .55, .95, unchecked((int)0xFF141414), 903);
    }

    private readonly record struct Ray(double X, double Y, double Tip, double End, double HalfWidth)
    {
        internal bool IsVisible => HalfWidth > 0;
    }

    internal static int[] RenderOverlay(int width, int height, Options options, CancellationToken cancellationToken = default) =>
        RenderCore(null, width, height, options, cancellationToken);

    internal static int[] RenderOver(int[] source, int width, int height, Options options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return RenderCore(source, width, height, options, cancellationToken);
    }

    private static int[] RenderCore(int[]? source, int width, int height, Options options, CancellationToken cancellationToken)
    {
        long pixels = (long)width * height;
        if (width <= 0 || height <= 0 || pixels > MaximumPixels || (source != null && source.Length != pixels))
            throw new ArgumentException("Comic emphasis lines require valid dimensions and at most 16,777,216 pixels.");
        Validate(options);
        cancellationToken.ThrowIfCancellationRequested();

        var output = source == null ? new int[(int)pixels] : (int[])source.Clone();
        int inkAlpha = (int)((uint)options.InkArgb >> 24);
        if (inkAlpha == 0 || options.Opacity == 0) return output;

        double cx = (width - 1) * options.CenterX, cy = (height - 1) * options.CenterY;
        double opening = Math.Min(width, height) * .5 * options.Opening;
        double openingSquared = opening * opening;
        double angles = Math.Tau / options.Density;
        double maxHalfAngle = Math.Tan(angles * .44);
        var rays = new Ray[options.Density];
        for (int i = 0; i < rays.Length; i++)
        {
            // Jitter cannot leave its own sector; capped angular stroke width means
            // any coincident candidate is in the same sector or an immediate neighbor.
            double angle = -Math.PI + angles * (i + .5 + (Noise(options.Seed, i, 0) - .5) * .46);
            double dx = Math.Cos(angle), dy = Math.Sin(angle);
            double ex = ExitDistance(cx, dx, -.5, width - .5);
            double ey = ExitDistance(cy, dy, -.5, height - .5);
            double edge = Math.Min(ex, ey);
            if (edge <= opening + .01) continue;
            double halfWidth = options.WidthPixels * (.36 + .28 * Noise(options.Seed, i, 1));
            double tip = opening + (edge - opening) * (Noise(options.Seed, i, 2) * options.LengthVariation * .88);
            // Give coverage enough room to exit the page rather than displaying a
            // flat clipped stroke cap just inside the canvas boundary.
            rays[i] = new Ray(dx, dy, tip, edge + halfWidth + 1, halfWidth);
        }

        double maximumAlpha = inkAlpha * options.Opacity;
        int rgb = options.InkArgb & 0xFFFFFF;
        if (pixels < 65_536)
        {
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RenderRow(y);
            }
        }
        else
        {
            var parallel = new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 8),
            };
            Parallel.For(0, height, parallel, RenderRow);
        }
        return output;

        void RenderRow(int y)
        {
            double dy = y - cy;
            int i = y * width;
            for (int x = 0; x < width; x++, i++)
            {
                if ((x & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                double dx = x - cx;
                if (dx * dx + dy * dy <= openingSquared) continue;
                int sector = Math.Min(rays.Length - 1, (int)((Math.Atan2(dy, dx) + Math.PI) / angles));
                double coverage = 0;
                for (int offset = -1; offset <= 1; offset++)
                {
                    int index = sector + offset;
                    if (index < 0) index += rays.Length;
                    else if (index >= rays.Length) index -= rays.Length;
                    Ray ray = rays[index];
                    if (!ray.IsVisible) continue;
                    double along = dx * ray.X + dy * ray.Y;
                    if (along <= 0 || along < ray.Tip - .5 || along > ray.End + .5) continue;
                    double progress = Math.Clamp((along - ray.Tip) / (ray.End - ray.Tip), 0, 1);
                    double taper = 1 - options.Taper * (1 - progress);
                    double halfWidth = Math.Min(ray.HalfWidth * taper, along * maxHalfAngle);
                    double cross = Math.Abs(dx * ray.Y - dy * ray.X);
                    double horizontalCoverage = IntervalCoverage(cross, -halfWidth, halfWidth);
                    double longitudinalCoverage = IntervalCoverage(along, ray.Tip, ray.End);
                    coverage = Math.Max(coverage, horizontalCoverage * longitudinalCoverage);
                }

                // One ink application per pixel, even where neighboring ray edges meet.
                int alpha = (int)Math.Round(maximumAlpha * coverage, MidpointRounding.AwayFromZero);
                if (alpha > 0) output[i] = Over(output[i], rgb, alpha);
            }
        }
    }

    private static double ExitDistance(double center, double direction, double low, double high) =>
        direction > 1e-12 ? (high - center) / direction
        : direction < -1e-12 ? (low - center) / direction
        : double.PositiveInfinity;

    private static double IntervalCoverage(double center, double low, double high) =>
        Math.Clamp(Math.Min(center + .5, high) - Math.Max(center - .5, low), 0, 1);

    private static int Over(int background, int rgb, int inkAlpha)
    {
        int backdropAlpha = (int)((uint)background >> 24);
        if (backdropAlpha == 0 || inkAlpha == 255) return (inkAlpha << 24) | rgb;
        int frontWeight = inkAlpha * 255, backWeight = backdropAlpha * (255 - inkAlpha);
        int total = frontWeight + backWeight;
        int resultAlpha = (total + 127) / 255;
        return (resultAlpha << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);

        int Channel(int shift) =>
            (((rgb >> shift) & 255) * frontWeight + ((background >> shift) & 255) * backWeight + total / 2) / total;
    }

    private static double Noise(int seed, int ray, int stream)
    {
        unchecked
        {
            uint value = (uint)seed ^ ((uint)ray + 1) * 0x9E3779B9u ^ ((uint)stream + 1) * 0x85EBCA6Bu;
            value ^= value >> 16; value *= 0x7FEB352Du;
            value ^= value >> 15; value *= 0x846CA68Bu;
            value ^= value >> 16;
            return (value >> 8) * (1d / 16777216);
        }
    }

    private static void Validate(Options options)
    {
        Range(options.CenterX, 0, 1, nameof(options.CenterX));
        Range(options.CenterY, 0, 1, nameof(options.CenterY));
        Range(options.Opening, 0, 1, nameof(options.Opening));
        Range(options.Taper, 0, 1, nameof(options.Taper));
        Range(options.Density, MinimumDensity, MaximumDensity, nameof(options.Density));
        Range(options.WidthPixels, .5, 96, nameof(options.WidthPixels));
        Range(options.LengthVariation, 0, 1, nameof(options.LengthVariation));
        Range(options.Opacity, 0, 1, nameof(options.Opacity));

        static void Range(double value, double minimum, double maximum, string name)
        {
            if (!double.IsFinite(value) || value < minimum || value > maximum)
                throw new ArgumentOutOfRangeException(name, $"Expected a finite value between {minimum} and {maximum}.");
        }
    }
}
