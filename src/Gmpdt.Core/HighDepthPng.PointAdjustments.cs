// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    private const ushort FullPointSample = ushort.MaxValue;

    internal bool SupportsLinearExposure => SupportsLinearSrgb && !colorChunks.ContainsKey(0x63494350) // cICP
        && !colorChunks.ContainsKey(0x6D444356) && !colorChunks.ContainsKey(0x634C4C49); // mDCV, cLLI

    internal HighDepthPng WithInvertedColors(Func<int, int, ushort>? selection = null) => AdjustPointColors((r, g, b) =>
        ((ushort)(FullPointSample - r), (ushort)(FullPointSample - g), (ushort)(FullPointSample - b)), selection);

    /// <summary>Scale HSL chroma around its encoded lightness while maintaining the hue.
    /// No chroma is manufactured for grayscale or equal-component pixels.</summary>
    internal HighDepthPng WithSaturation(double percent, Func<int, int, ushort>? selection = null)
    {
        if (!double.IsFinite(percent) || percent < 0 || percent > 200)
            throw new ArgumentException("Precision saturation must be from 0 to 200 percent.", nameof(percent));
        if (percent == 100 || IsGrayscale) return this;
        return AdjustPointColors((r, g, b) =>
        {
            int low = Math.Min(r, Math.Min(g, b)), high = Math.Max(r, Math.Max(g, b));
            int chroma = high - low;
            if (chroma == 0) return (r, g, b);
            int sum = high + low;
            double lightness = sum * .5;
            double maximumChroma = FullPointSample - Math.Abs(sum - FullPointSample);
            double ratio = Math.Min(maximumChroma, chroma * percent / 100) / chroma;
            return (Sample(lightness + (r - lightness) * ratio),
                Sample(lightness + (g - lightness) * ratio), Sample(lightness + (b - lightness) * ratio));
        }, selection);
    }

    /// <summary>Apply a stop multiplier in encoded sample space, or convert through the
    /// supported sRGB transfer curve for linear-light exposure. Other profiles are not converted.</summary>
    internal HighDepthPng WithExposure(double stops, bool linearSrgb = false, Func<int, int, ushort>? selection = null)
    {
        if (!double.IsFinite(stops) || stops < -8 || stops > 8)
            throw new ArgumentException("Precision exposure must be from −8 to +8 stops.", nameof(stops));
        if (linearSrgb && !SupportsLinearExposure)
            throw new ArgumentException("Linear exposure requires a supported sRGB color encoding.", nameof(linearSrgb));
        if (stops == 0) return this;

        double gain = Math.Pow(2, stops);
        var lookup = new ushort[FullPointSample + 1];
        for (int value = 0; value < lookup.Length; value++)
            lookup[value] = linearSrgb ? SrgbCurve.End(SrgbCurve.Linear[value] * gain, true) : Sample(value * gain);
        return AdjustPointColors((r, g, b) => (lookup[r], lookup[g], lookup[b]), selection);
    }

    private HighDepthPng AdjustPointColors(Func<ushort, ushort, ushort, (ushort R, ushort G, ushort B)> map,
        Func<int, int, ushort>? selection)
    {
        const uint keyedTransparency = 0x74524E53; // tRNS
        const uint significantBits = 0x73424954;    // sBIT
        const uint backgroundColor = 0x624B4744;    // bKGD
        bool gray = IsGrayscale;
        int colorCount = gray ? 1 : 3;
        bool keyed = colorChunks.TryGetValue(keyedTransparency, out var transparent);
        int stride = channels + (keyed ? 1 : 0);
        ushort kr = keyed ? BinaryPrimitives.ReadUInt16BigEndian(transparent) : (ushort)0;
        ushort kg = keyed && !gray ? BinaryPrimitives.ReadUInt16BigEndian(transparent.AsSpan(2)) : kr;
        ushort kb = keyed && !gray ? BinaryPrimitives.ReadUInt16BigEndian(transparent.AsSpan(4)) : kr;
        var changedPixels = (keyed ? PrecisionTileRaster.Blank(Width, Height, stride) : samples).Edit();
        bool changed = false;

        Span<ushort> raw = stackalloc ushort[4];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                samples.CopyPixelTo(x, y, raw);
                ushort r = raw[0], g = gray ? r : raw[1], b = gray ? r : raw[2];
                bool hidden = keyed ? (r == kr && g == kg && b == kb) : channels > colorCount && raw[colorCount] == 0;
                ushort coverage = hidden ? (ushort)0 : selection?.Invoke(x, y) ?? FullPointSample;
                var adjusted = coverage == 0 ? (R: r, G: g, B: b) : map(r, g, b);
                if (coverage is > 0 and < FullPointSample)
                    adjusted = (Mix(r, adjusted.R, coverage), Mix(g, adjusted.G, coverage), Mix(b, adjusted.B, coverage));
                bool editsColor = adjusted.R != r || adjusted.G != g || adjusted.B != b;
                changed |= editsColor;

                if (!editsColor && !keyed) continue;
                changedPixels.Set(x, y, 0, adjusted.R);
                if (!gray)
                {
                    changedPixels.Set(x, y, 1, adjusted.G);
                    changedPixels.Set(x, y, 2, adjusted.B);
                }
                // Resolve key against the original channels, never against the adjusted RGB.
                if (keyed) changedPixels.Set(x, y, colorCount, hidden ? (ushort)0 : FullPointSample);
            }

        var metadata = CloneMetadata();
        bool changedBackground = false;
        if (selection == null && metadata.TryGetValue(backgroundColor, out var background))
        {
            ushort r = BinaryPrimitives.ReadUInt16BigEndian(background);
            ushort g = gray ? r : BinaryPrimitives.ReadUInt16BigEndian(background.AsSpan(2));
            ushort b = gray ? r : BinaryPrimitives.ReadUInt16BigEndian(background.AsSpan(4));
            var adjusted = map(r, g, b);
            changedBackground = adjusted.R != r || adjusted.G != g || adjusted.B != b;
            if (changedBackground)
            {
                BinaryPrimitives.WriteUInt16BigEndian(background, adjusted.R);
                if (!gray)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(background.AsSpan(2), adjusted.G);
                    BinaryPrimitives.WriteUInt16BigEndian(background.AsSpan(4), adjusted.B);
                }
            }
        }

        if (!changed)
            return changedBackground ? new HighDepthPng(Width, Height, colorType, channels, samples, metadata) : this;

        metadata.Remove(significantBits);
        if (keyed) metadata.Remove(keyedTransparency);
        return new HighDepthPng(Width, Height, keyed ? (gray ? (byte)4 : (byte)6) : colorType,
            stride, changedPixels.Freeze(), metadata);
    }

    private static ushort Mix(ushort original, ushort adjusted, ushort coverage) =>
        (ushort)(((long)original * (FullPointSample - coverage) + (long)adjusted * coverage + FullPointSample / 2) / FullPointSample);

    private static ushort Sample(double value) =>
        (ushort)Math.Round(Math.Clamp(value, 0, FullPointSample), MidpointRounding.AwayFromZero);
}
