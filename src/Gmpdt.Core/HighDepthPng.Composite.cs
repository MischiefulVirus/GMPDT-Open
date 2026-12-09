// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Linq;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal bool SupportsLinearSrgb => !HasProfile &&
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
        foreach (uint key in new uint[] { 0x69434350, 0x73524742, 0x67414D41, 0x6348524D }) // iCCP, sRGB, gAMA, cHRM
        {
            bool found = colorChunks.TryGetValue(key, out var bytes);
            if (found != other.colorChunks.TryGetValue(key, out var theirs) ||
                (found && !bytes.AsSpan().SequenceEqual(theirs))) return false;
        }
        return true;
    }

    internal static HighDepthPng Composite(HighDepthProject.Layer[] layers, bool linearLight)
    {
        var visible = layers.Where(layer => layer.Visible && layer.Opacity > 0).ToArray();
        if (visible.Length == 1 && visible[0].Opacity == ushort.MaxValue && !visible[0].HasEnabledMask)
            return visible[0].Image;
        var first = layers[0].Image;
        bool gray = first.IsGrayscale;
        int stride = gray ? 2 : 4;
        var output = new ushort[first.Width * first.Height * stride];
        var metadata = first.CloneMetadata();
        metadata.Remove(0x74524E53); // transparency now has its own channel
        metadata.Remove(0x73424954); // composite samples do not retain a source sBIT bound
        int p = 0;
        for (int y = 0; y < first.Height; y++)
            for (int x = 0; x < first.Width; x++)
            {
                var c = CompositeAt(visible, x, y, linearLight);
                output[p++] = c.R;
                if (!gray) { output[p++] = c.G; output[p++] = c.B; }
                output[p++] = c.A;
            }
        return new HighDepthPng(first.Width, first.Height, gray ? (byte)4 : (byte)6, stride, output, metadata);
    }

    internal static (ushort R, ushort G, ushort B, ushort A) CompositeAt(HighDepthProject.Layer[] layers, int x, int y, bool linearLight = false)
    {
        const double max = ushort.MaxValue;
        double alpha = 0, r = 0, g = 0, b = 0;
        (ushort R, ushort G, ushort B, ushort A) hidden = default;
        bool recorded = false;
        foreach (var layer in layers)
        {
            if (!layer.Visible || layer.Opacity == 0) continue;
            var c = layer.Image.Pixel(x, y);
            if (!recorded) { hidden = (c.R, c.G, c.B, 0); recorded = true; }
            int sourceAlpha = c.A;
            if (layer.HasEnabledMask && sourceAlpha != 0)
            {
                int coverage = ushort.MaxValue - layer.Mask!.Get(x, y, 0);
                sourceAlpha = (int)(((long)sourceAlpha * coverage + 32767) / ushort.MaxValue);
            }
            double strength = (sourceAlpha / max) * (layer.Opacity / max);
            if (strength <= 0) continue;
            r = Combine(r, c.R);
            g = Combine(g, c.G);
            b = Combine(b, c.B);

            double Combine(double backdrop, ushort incoming)
            {
                double value = linearLight ? SrgbCurve.Linear[incoming] : incoming / max;
                if (alpha <= 0 || layer.Mode == HighDepthProject.Blend.Normal)
                    return value * strength + backdrop * (1 - strength);
                double channel = backdrop / alpha;
                double blended = layer.Mode switch
                {
                    HighDepthProject.Blend.Multiply => channel * value,
                    HighDepthProject.Blend.Screen => 1 - (1 - channel) * (1 - value),
                    HighDepthProject.Blend.Overlay => channel <= 0.5 ? 2 * channel * value : 1 - 2 * (1 - channel) * (1 - value),
                    HighDepthProject.Blend.Darken => Math.Min(channel, value),
                    HighDepthProject.Blend.Lighten => Math.Max(channel, value),
                    _ => value,
                };
                return (value * (1 - alpha) + blended * alpha) * strength + backdrop * (1 - strength);
            }
            alpha = strength + alpha * (1 - strength);
        }
        return alpha > 0 ? (SrgbCurve.End(r / alpha, linearLight), SrgbCurve.End(g / alpha, linearLight),
            SrgbCurve.End(b / alpha, linearLight), SrgbCurve.End(alpha, false)) : hidden;
    }
}
