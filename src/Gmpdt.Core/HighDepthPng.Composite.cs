// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Linq;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal bool SameColorEncoding(HighDepthPng other)
    {
        if (IsGrayscale != other.IsGrayscale) return false;
        foreach (uint key in new uint[] { 0x69434350, 0x73475242, 0x67414D41, 0x6348524D }) // iCCP, sRGB, gAMA, cHRM
        {
            bool found = colorChunks.TryGetValue(key, out var bytes);
            if (found != other.colorChunks.TryGetValue(key, out var theirs) ||
                (found && !bytes.AsSpan().SequenceEqual(theirs))) return false;
        }
        return true;
    }

    internal static HighDepthPng Composite(HighDepthProject.Layer[] layers)
    {
        var visible = layers.Where(layer => layer.Visible && layer.Opacity > 0).ToArray();
        if (visible.Length == 1 && visible[0].Opacity == ushort.MaxValue) return visible[0].Image;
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
                var c = CompositeAt(visible, x, y);
                output[p++] = c.R;
                if (!gray) { output[p++] = c.G; output[p++] = c.B; }
                output[p++] = c.A;
            }
        return new HighDepthPng(first.Width, first.Height, gray ? (byte)4 : (byte)6, stride, output, metadata);
    }

    internal static (ushort R, ushort G, ushort B, ushort A) CompositeAt(HighDepthProject.Layer[] layers, int x, int y)
    {
        const double max = ushort.MaxValue;
        double alpha = 0, r = 0, g = 0, b = 0;
        (ushort R, ushort G, ushort B, ushort A) hidden = default;
        bool recorded = false;
        foreach (var layer in layers)
        {
            if (!layer.Visible || layer.Opacity == 0) continue;
            var c = layer.Image.Pixel(x, y);
            if (!recorded) { hidden = c; recorded = true; }
            double strength = (c.A / max) * (layer.Opacity / max);
            if (strength <= 0) continue;
            r = Combine(r, c.R);
            g = Combine(g, c.G);
            b = Combine(b, c.B);

            double Combine(double backdrop, ushort incoming)
            {
                if (alpha <= 0 || layer.Mode == HighDepthProject.Blend.Normal)
                    return incoming * strength + backdrop * (1 - strength);
                double channel = backdrop / (alpha * max), value = incoming / max;
                double blended = layer.Mode switch
                {
                    HighDepthProject.Blend.Multiply => channel * value,
                    HighDepthProject.Blend.Screen => 1 - (1 - channel) * (1 - value),
                    HighDepthProject.Blend.Overlay => channel <= 0.5 ? 2 * channel * value : 1 - 2 * (1 - channel) * (1 - value),
                    HighDepthProject.Blend.Darken => Math.Min(channel, value),
                    HighDepthProject.Blend.Lighten => Math.Max(channel, value),
                    _ => value,
                };
                return (incoming * (1 - alpha) + blended * max * alpha) * strength + backdrop * (1 - strength);
            }
            alpha = strength + alpha * (1 - strength);
        }
        return alpha > 0 ? (Round(r / alpha), Round(g / alpha), Round(b / alpha), Round(alpha * max)) : hidden;

        static ushort Round(double value) => (ushort)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, ushort.MaxValue);
    }
}
