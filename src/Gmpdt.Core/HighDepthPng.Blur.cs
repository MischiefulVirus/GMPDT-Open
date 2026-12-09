// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading.Tasks;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    /// <summary>Blur samples can come from outside a selection; coverage gates only destination writes.</summary>
    internal HighDepthPng WithGaussianBlur(int radius, bool linearSrgb, Func<int, int, ushort>? selection = null)
    {
        if (radius is < 1 or > 16)
            throw new ArgumentException("Precision Gaussian radius must be from 1 to 16 pixels.");
        if (linearSrgb && !SupportsLinearSrgb)
            throw new ArgumentException("Linear sRGB is unavailable for this color encoding.");

        var selected = selection == null ? null : CaptureEffectCoverage(selection);
        if (selection != null && selected == null) return this;
        int left = selected?.Left ?? 0, top = selected?.Top ?? 0;
        int right = selected?.Right ?? Width, bottom = selected?.Bottom ?? Height;
        int areaWidth = right - left;
        // The vertical pass needs horizontal samples through a halo, but only
        // across columns that receive output. Horizontal kernel taps still use full image bounds.
        int scratchTop = Math.Max(0, top - radius), scratchBottom = Math.Min(Height, bottom + radius);
        int colors = IsGrayscale ? 1 : 3;
        bool keyed = colorChunks.ContainsKey(0x74524E53);
        bool alpha = channels > colors || keyed;
        int outputChannels = colors + (alpha ? 1 : 0);
        int scratchChannels = colors + 1;
        var weights = new double[radius * 2 + 1];
        double sigma = Math.Max(.5, radius / 2d), sum = 0;
        for (int offset = -radius; offset <= radius; offset++) sum += weights[offset + radius] =
            Math.Exp(-offset * offset / (2 * sigma * sigma));
        for (int i = 0; i < weights.Length; i++) weights[i] /= sum;

        // Premultiply only in the working buffer. Transparent colors cannot bleed
        // into a visible fringe, and neither pass rounds through an 8-bit image.
        var scratch = new float[areaWidth * (scratchBottom - scratchTop) * scratchChannels];
        var result = new ushort[areaWidth * (bottom - top) * outputChannels];
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 8) };
        Parallel.For(scratchTop, scratchBottom, parallel, y =>
        {
            int p = (y - scratchTop) * areaWidth * scratchChannels;
            for (int x = left; x < right; x++, p += scratchChannels)
            {
                double a = 0, r = 0, g = 0, b = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    var pixel = Pixel(Math.Clamp(x + k, 0, Width - 1), y);
                    double weight = pixel.A / 65535d * weights[k + radius];
                    a += weight;
                    r += Decode(pixel.R) * weight;
                    if (colors > 1) { g += Decode(pixel.G) * weight; b += Decode(pixel.B) * weight; }
                }
                scratch[p] = (float)r;
                if (colors > 1) { scratch[p + 1] = (float)g; scratch[p + 2] = (float)b; }
                scratch[p + colors] = (float)a;
            }
        });
        Parallel.For(top, bottom, parallel, y =>
        {
            int p = (y - top) * areaWidth * outputChannels;
            for (int x = left; x < right; x++, p += outputChannels)
            {
                if (selected != null && selected.Weights.Get(x, y, 0) == 0) continue;
                double a = 0, r = 0, g = 0, b = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int q = ((Math.Clamp(y + k, 0, Height - 1) - scratchTop) * areaWidth + (x - left)) * scratchChannels;
                    double weight = weights[k + radius];
                    r += scratch[q] * weight;
                    if (colors > 1) { g += scratch[q + 1] * weight; b += scratch[q + 2] * weight; }
                    a += scratch[q + colors] * weight;
                }
                if (a > 0)
                {
                    result[p] = SrgbCurve.End(r / a, linearSrgb);
                    if (colors > 1)
                    {
                        result[p + 1] = SrgbCurve.End(g / a, linearSrgb);
                        result[p + 2] = SrgbCurve.End(b / a, linearSrgb);
                    }
                }
                else // Retain explicitly hidden source samples where the whole filter footprint is clear.
                    for (int c = 0; c < colors; c++) result[p + c] = samples.Get(x, y, c);
                if (alpha) result[p + colors] = SrgbCurve.End(a, false);
            }
        });
        if (selected != null)
            return ApplyEffectCoverage(selected, (x, y) =>
            {
                int p = ((y - top) * areaWidth + (x - left)) * outputChannels;
                return (result[p], colors == 1 ? result[p] : result[p + 1], colors == 1 ? result[p] : result[p + 2],
                    alpha ? result[p + colors] : ushort.MaxValue);
            }, blendAlpha: true, linearSrgb: linearSrgb);

        var metadata = CloneMetadata();
        metadata.Remove(0x74524E53);
        metadata.Remove(0x73424954);
        byte outputType = keyed ? (byte)(IsGrayscale ? 4 : 6) : colorType;
        return new HighDepthPng(Width, Height, outputType, outputChannels, result, metadata);

        double Decode(ushort sample) => linearSrgb ? SrgbCurve.Linear[sample] : sample / 65535d;
    }
}
