// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Linq;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    private const uint CodingIndependentColor = 0x63494350; // cICP
    private const uint MasteringDisplay = 0x6D444356;        // mDCV
    private const uint ContentLightLevel = 0x634C4C49;       // cLLI
    private static readonly uint[] ColorEncodingChunks =
        { 0x69434350, 0x73524742, 0x67414D41, 0x6348524D, CodingIndependentColor, MasteringDisplay, ContentLightLevel };

    // Preserve HDR metadata, but do not assume its samples use the sRGB transfer curve.
    internal bool SupportsLinearSrgb => !HasProfile &&
        !colorChunks.ContainsKey(CodingIndependentColor) && !colorChunks.ContainsKey(MasteringDisplay) &&
        !colorChunks.ContainsKey(ContentLightLevel) &&
        (colorChunks.ContainsKey(0x73524742) ||
         (!colorChunks.ContainsKey(0x6348524D) && !colorChunks.ContainsKey(0x67414D41)));

    internal static class SrgbCurve
    {
        internal static readonly double[] Linear = MakeLinear();

        private static double[] MakeLinear()
        {
            var values = new double[65536];
            for (int i = 0; i < values.Length; i++)
            {
                double v = i / 65535d;
                values[i] = v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return values;
        }

        internal static ushort End(double v, bool linear)
        {
            v = Math.Clamp(v, 0, 1);
            if (linear) v = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            return (ushort)Math.Round(v * 65535, MidpointRounding.AwayFromZero);
        }
    }

    internal bool SameColorEncoding(HighDepthPng other)
    {
        if (IsGrayscale != other.IsGrayscale) return false;
        foreach (uint key in ColorEncodingChunks)
        {
            bool found = colorChunks.TryGetValue(key, out var bytes);
            if (found != other.colorChunks.TryGetValue(key, out var theirs) ||
                (found && !bytes.AsSpan().SequenceEqual(theirs))) return false;
        }
        return true;
    }

    internal static HighDepthPng Composite(HighDepthProject.Layer[] layers, bool linearLight)
    {
        bool hasClipping = layers.Any(layer => layer.Clipped);
        // Hidden layers still define where their clipping groups begin and end.
        var visible = hasClipping ? layers : layers.Where(layer => layer.Visible && layer.Opacity > 0).ToArray();
        if (!hasClipping && visible.Length == 1 && visible[0].Opacity == ushort.MaxValue && !visible[0].HasEnabledMask)
            return visible[0].Image;
        var first = layers[0].Image;
        bool gray = first.IsGrayscale;
        int stride = gray ? 2 : 4;
        var metadata = first.CloneMetadata();
        metadata.Remove(0x74524E53); // transparency now has its own channel
        metadata.Remove(0x73424954); // composite samples do not retain a source sBIT bound
        var output = PrecisionTileRaster.FromTiles(first.Width, first.Height, stride, (left, top, width, height, tile) =>
        {
            int p = 0;
            for (int y = top; y < top + height; y++)
                for (int x = left; x < left + width; x++)
                {
                    var c = CompositeAt(visible, x, y, linearLight);
                    tile[p++] = c.R;
                    if (!gray) { tile[p++] = c.G; tile[p++] = c.B; }
                    tile[p++] = c.A;
                }
        });
        return new HighDepthPng(first.Width, first.Height, gray ? (byte)4 : (byte)6, stride, output, metadata);
    }

    // Keep the unrounded premultiplied channels between passes. A cached
    // 16-bit straight-color composite would round twice and alter the preview.
    internal readonly record struct CompositePixelState(double Alpha, double R, double G, double B,
        (ushort R, ushort G, ushort B, ushort A) Hidden, bool Recorded)
    {
        internal (ushort R, ushort G, ushort B, ushort A) Finish(bool linearLight) =>
            Alpha > 0 ? (SrgbCurve.End(R / Alpha, linearLight), SrgbCurve.End(G / Alpha, linearLight),
                SrgbCurve.End(B / Alpha, linearLight), SrgbCurve.End(Alpha, false)) : Hidden;
    }

    internal static (ushort R, ushort G, ushort B, ushort A) CompositeAt(HighDepthProject.Layer[] layers, int x, int y, bool linearLight = false) =>
        AccumulateCompositeAt(layers, x, y, linearLight).Finish(linearLight);

    // A split is only valid at a clipping-group boundary.
    internal static CompositePixelState AccumulateCompositeAt(ReadOnlySpan<HighDepthProject.Layer> layers,
        int x, int y, bool linearLight, CompositePixelState initial = default)
    {
        const double max = ushort.MaxValue;
        var (alpha, r, g, b, hidden, recorded) = initial;
        for (int i = 0; i < layers.Length;)
        {
            var basis = layers[i++];
            // A clip moved below every base is dormant rather than painted independently.
            if (basis.Clipped) continue;
            int first = i;
            while (i < layers.Length && layers[i].Clipped) i++;
            if (!basis.Visible || basis.Opacity == 0) continue;

            var c = basis.Image.Pixel(x, y);
            if (!recorded) { hidden = (c.R, c.G, c.B, 0); recorded = true; }
            double strength = SourceStrength(basis, c.A, x, y);
            if (strength <= 0) continue;
            double rr = Decode(c.R), gg = Decode(c.G), bb = Decode(c.B);

            // Isolate the clipping group. Its members tint the straight group
            // color but do not add any coverage, even over partially opaque bases.
            for (int k = first; k < i; k++)
            {
                var clip = layers[k];
                if (!clip.Visible || clip.Opacity == 0) continue;
                var foreground = clip.Image.Pixel(x, y);
                double amount = SourceStrength(clip, foreground.A, x, y);
                if (amount <= 0) continue;
                rr = Tint(rr, Decode(foreground.R), amount, clip.Mode);
                gg = Tint(gg, Decode(foreground.G), amount, clip.Mode);
                bb = Tint(bb, Decode(foreground.B), amount, clip.Mode);
            }

            r = Combine(r, rr);
            g = Combine(g, gg);
            b = Combine(b, bb);
            alpha = strength + alpha * (1 - strength);

            double Decode(ushort value) => linearLight ? SrgbCurve.Linear[value] : value / max;
            double Combine(double backdrop, double incoming)
            {
                if (alpha <= 0 || basis.Mode == HighDepthProject.Blend.Normal)
                    return incoming * strength + backdrop * (1 - strength);
                double blended = BlendChannel(backdrop / alpha, incoming, basis.Mode);
                return (incoming * (1 - alpha) + blended * alpha) * strength + backdrop * (1 - strength);
            }
        }
        return new(alpha, r, g, b, hidden, recorded);
    }

    private static double SourceStrength(HighDepthProject.Layer layer, ushort alpha, int x, int y)
    {
        const double max = ushort.MaxValue;
        int sourceAlpha = alpha;
        if (layer.HasEnabledMask && sourceAlpha != 0)
        {
            int coverage = ushort.MaxValue - layer.Mask!.Get(x, y, 0);
            sourceAlpha = (int)(((long)sourceAlpha * coverage + 32767) / ushort.MaxValue);
        }
        return (sourceAlpha / max) * (layer.Opacity / max);
    }

    private static double Tint(double backdrop, double foreground, double strength, HighDepthProject.Blend mode) =>
        BlendChannel(backdrop, foreground, mode) * strength + backdrop * (1 - strength);

    private static double BlendChannel(double backdrop, double foreground, HighDepthProject.Blend mode) => mode switch
    {
        HighDepthProject.Blend.Multiply => backdrop * foreground,
        HighDepthProject.Blend.Screen => 1 - (1 - backdrop) * (1 - foreground),
        HighDepthProject.Blend.Overlay => backdrop <= .5 ? 2 * backdrop * foreground : 1 - 2 * (1 - backdrop) * (1 - foreground),
        HighDepthProject.Blend.Darken => Math.Min(backdrop, foreground),
        HighDepthProject.Blend.Lighten => Math.Max(backdrop, foreground),
        _ => foreground,
    };
}
