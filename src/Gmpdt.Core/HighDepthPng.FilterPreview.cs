// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone;

internal enum PrecisionFilterKind { Levels, GaussianBlur }

internal readonly record struct PrecisionFilterSettings(PrecisionFilterKind Kind, ushort Black, ushort White,
    double Gamma, int Radius)
{
    internal static PrecisionFilterSettings Levels(ushort black, ushort white, double gamma) =>
        new(PrecisionFilterKind.Levels, black, white, gamma, 0);

    internal static PrecisionFilterSettings Blur(int radius) =>
        new(PrecisionFilterKind.GaussianBlur, 0, 65535, 1, radius);

    internal bool IsValid => Kind switch
    {
        PrecisionFilterKind.Levels => Black < White && double.IsFinite(Gamma) && Gamma is >= .1 and <= 10,
        PrecisionFilterKind.GaussianBlur => Radius is >= 1 and <= 16,
        _ => false,
    };

    internal int Halo => Kind == PrecisionFilterKind.GaussianBlur ? Radius : 0;

    internal HighDepthPng Evaluate(HighDepthPng source, bool linear, Func<int, int, ushort>? selection = null)
    {
        if (!IsValid) throw new ArgumentException("Invalid precision filter values.");
        return Kind switch
        {
            PrecisionFilterKind.Levels when Black == 0 && White == 65535 && Gamma == 1 => source,
            PrecisionFilterKind.Levels => source.WithLevels(Black, White, Gamma, selection),
            PrecisionFilterKind.GaussianBlur => source.WithGaussianBlur(Radius, linear, selection),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };
    }
}

internal sealed partial class HighDepthPng
{
    internal const int FilterPreviewMaxWidth = 256, FilterPreviewMaxHeight = 192;

    /// <summary>
    /// Render a true-resolution result region, never a downsampled substitute.
    /// Gaussian source halo includes every original sample the crop can read.
    /// </summary>
    internal HighDepthPng RenderPrecisionFilterCrop(int x, int y, int width, int height, PrecisionFilterSettings settings,
        bool linear, Func<int, int, ushort>? selection = null)
    {
        if (!settings.IsValid) throw new ArgumentException("Invalid precision filter values.", nameof(settings));
        if (width is < 1 or > FilterPreviewMaxWidth || height is < 1 or > FilterPreviewMaxHeight ||
            x < 0 || y < 0 || x > Width - width || y > Height - height)
            throw new ArgumentOutOfRangeException(nameof(width), "The bounded preview crop must fit within the source image.");

        int halo = settings.Halo;
        int left = Math.Max(0, x - halo), top = Math.Max(0, y - halo);
        int right = Math.Min(Width, x + width + halo), bottom = Math.Min(Height, y + height + halo);
        var original = CopyPrecisionFilterCrop(left, top, right - left, bottom - top);
        Func<int, int, ushort>? localSelection = selection == null ? null
            : (sx, sy) => selection(left + sx, top + sy);
        var filtered = settings.Evaluate(original, linear, localSelection);
        return halo == 0 ? filtered : filtered.CopyPrecisionFilterCrop(x - left, y - top, width, height);
    }

    private HighDepthPng CopyPrecisionFilterCrop(int x, int y, int width, int height)
    {
        var pixels = new ushort[checked(width * height * channels)];
        for (int row = 0, i = 0; row < height; row++)
            for (int column = 0; column < width; column++, i += channels)
                samples.CopyPixelTo(x + column, y + row, pixels.AsSpan(i, channels));
        return new HighDepthPng(width, height, colorType, channels, pixels, CloneMetadata());
    }
}
