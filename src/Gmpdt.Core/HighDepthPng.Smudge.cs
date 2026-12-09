// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    /// <summary>
    /// A single native-precision smudge gesture. Pick up visible paint from
    /// the immutable source and carry it along the stroke; never use a swatch
    /// or an 8-bit preview. A caller publishes only the finished changed image.
    /// </summary>
    internal sealed class SmudgeStroke
    {
        private const int Full = ushort.MaxValue, PeakTileSide = 64;
        private readonly HighDepthPng source;
        private readonly ushort strength, pickup;
        private readonly double radius, spacing;
        private readonly PrecisionSelection? selection;
        private readonly PaintStrokeStyle? style;
        private readonly int colorChannels, resultChannels;
        private readonly byte resultColorType;
        private readonly bool promoteTransparencyKey;
        private readonly Dictionary<(int X, int Y), ushort[]> peak = new();
        private PrecisionTileRaster.Editor? pixels;
        private HighDepthPng? published;
        private PixelValue reservoir;
        private double lastX, lastY, lastDabX, lastDabY, remaining;
        private bool started, finished, moved;
        private int changedPixels;

        private readonly record struct PixelValue(ushort R, ushort G, ushort B, ushort A);

        internal SmudgeStroke(HighDepthPng source, ushort strength, double diameter, ushort pickup = ushort.MaxValue,
            PrecisionSelection? selection = null, PaintStrokeStyle? style = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (!double.IsFinite(diameter) || diameter < 1 || diameter > 256)
                throw new ArgumentOutOfRangeException(nameof(diameter));
            if (selection != null && (selection.Width != source.Width || selection.Height != source.Height))
                throw new ArgumentException("The precision selection must match the layer dimensions.", nameof(selection));

            this.source = source.Snapshot();
            this.strength = strength;
            this.pickup = pickup;
            this.selection = selection;
            this.style = style;
            radius = diameter * .5;
            spacing = Math.Max(.65, radius * .25);
            colorChannels = source.IsGrayscale ? 1 : 3;
            promoteTransparencyKey = source.channels == colorChannels && source.colorChunks.ContainsKey(0x74524E53);
            resultChannels = source.channels + (promoteTransparencyKey ? 1 : 0);
            resultColorType = promoteTransparencyKey ? (byte)(source.IsGrayscale ? 4 : 6) : source.colorType;
        }

        internal bool Changed => changedPixels != 0;

        internal HighDepthPng Image
        {
            get
            {
                if (!Changed) return source;
                if (published != null) return published;
                var metadata = source.CloneMetadata();
                metadata.Remove(0x73424954); // sBIT is no longer a meaningful bound.
                if (promoteTransparencyKey) metadata.Remove(0x74524E53);
                return published = new HighDepthPng(source.Width, source.Height, resultColorType, resultChannels,
                    pixels!.Freeze(), metadata);
            }
        }

        internal void AddSample(double x, double y)
        {
            if (finished || strength == 0 || pickup == 0 || !double.IsFinite(x) || !double.IsFinite(y)) return;
            // Permit an edge of the brush to reach the image without allowing a
            // huge out-of-bounds synthetic coordinate to create unbounded dabs.
            x = Math.Clamp(x, -256, source.Width + 256.0);
            y = Math.Clamp(y, -256, source.Height + 256.0);
            if (!started)
            {
                started = true;
                lastX = lastDabX = x;
                lastY = lastDabY = y;
                remaining = spacing;
                reservoir = PickUpAt(x, y);
                return; // A click alone only loads the brush.
            }

            double dx = x - lastX, dy = y - lastY;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance == 0) return;
            moved = true;
            double d = remaining;
            for (; d <= distance; d += spacing)
                TravelDab(lastX + dx * d / distance, lastY + dy * d / distance);
            remaining = d - distance;
            lastX = x;
            lastY = y;
        }

        internal void Finish()
        {
            if (finished) return;
            if (moved && (Math.Abs(lastX - lastDabX) + Math.Abs(lastY - lastDabY) > .000001))
                TravelDab(lastX, lastY);
            finished = true;
        }

        private void TravelDab(double x, double y)
        {
            if (reservoir.A > 0) Deposit(x, y);
            PixelValue sample = PickUpAt(x, y);
            if (sample.A > 0)
            {
                // Empty regions retain the carried paint. Where fresh paint is
                // present, visible alpha limits how much it can recharge.
                ushort exchange = (ushort)(((long)pickup * sample.A + Full / 2) / Full);
                if (reservoir.A == 0) reservoir = sample;
                else if (exchange > 0) reservoir = Mix(reservoir, sample, exchange);
            }
            lastDabX = x;
            lastDabY = y;
        }

        private PixelValue PickUpAt(double x, double y)
        {
            if (x < 0 || y < 0 || x >= source.Width || y >= source.Height) return default;
            long red = 0, green = 0, blue = 0, sumAlpha = 0;
            // Center 4, axial 2, corner 1: a small bounded bristle footprint.
            // Keep the fixed denominator so transparency and partial selection
            // lower the carried alpha, instead of amplifying one tiny sample.
            const int denominator = 16 * Full;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int sx = Math.Clamp((int)Math.Floor(x + dx * radius * .5), 0, source.Width - 1);
                    int sy = Math.Clamp((int)Math.Floor(y + dy * radius * .5), 0, source.Height - 1);
                    uint selected = selection?.GetCoverage(sx, sy) ?? (ushort)Full;
                    if (selected == 0) continue;
                    var pixel = source.Pixel(sx, sy);
                    if (pixel.A == 0) continue;
                    int weight = (dx == 0 ? 2 : 1) * (dy == 0 ? 2 : 1);
                    long opacity = (long)pixel.A * selected * weight;
                    sumAlpha += opacity;
                    red += pixel.R * opacity;
                    green += pixel.G * opacity;
                    blue += pixel.B * opacity;
                }
            if (sumAlpha * 2 < denominator) return default;
            return new PixelValue(RoundRatio(red, sumAlpha), RoundRatio(green, sumAlpha), RoundRatio(blue, sumAlpha),
                RoundRatio(sumAlpha, denominator));
        }

        private void Deposit(double x, double y)
        {
            double edge = radius + .5, limit = edge * edge;
            int left = Math.Max(0, (int)Math.Floor(x - edge)), right = Math.Min(source.Width - 1, (int)Math.Ceiling(x + edge));
            int top = Math.Max(0, (int)Math.Floor(y - edge)), bottom = Math.Min(source.Height - 1, (int)Math.Ceiling(y + edge));
            for (int py = top; py <= bottom; py++)
                for (int px = left; px <= right; px++)
                {
                    double dx = px + .5 - x, dy = py + .5 - y, distance2 = dx * dx + dy * dy;
                    if (distance2 >= limit) continue;
                    double distance = Math.Sqrt(distance2);
                    double shape = style?.CoverageFactor(px, py, radius, distance) ?? Math.Clamp(edge - distance, 0, 1);
                    ushort amount = (ushort)Math.Round(strength * shape);
                    if (selection != null) amount = selection.ApplyToStrength(px, py, amount);
                    if (amount == 0) continue;
                    var key = (px / PeakTileSide, py / PeakTileSide);
                    if (!peak.TryGetValue(key, out var tile)) peak.Add(key, tile = new ushort[PeakTileSide * PeakTileSide]);
                    int index = (py % PeakTileSide) * PeakTileSide + px % PeakTileSide;
                    if (amount <= tile[index]) continue;
                    tile[index] = amount;
                    var raw = source.Pixel(px, py);
                    var original = new PixelValue(raw.R, raw.G, raw.B, raw.A);
                    Write(px, py, original, Mix(original, reservoir, amount));
                }
        }

        /// <summary>Mix on premultiplied weights while storing straight 16-bit channels.</summary>
        private static PixelValue Mix(PixelValue from, PixelValue to, ushort amount)
        {
            long oldWeight = (long)from.A * (Full - amount), newWeight = (long)to.A * amount;
            long weight = oldWeight + newWeight;
            ushort alpha = RoundRatio(weight, Full);
            if (alpha == 0) return new PixelValue(from.R, from.G, from.B, 0);
            return new PixelValue(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B), alpha);

            ushort Channel(ushort a, ushort b) => RoundRatio(a * oldWeight + b * newWeight, weight);
        }

        private static ushort RoundRatio(long numerator, long denominator) => (ushort)((numerator + denominator / 2) / denominator);

        private void Write(int x, int y, PixelValue original, PixelValue next)
        {
            PixelValue current = original;
            if (pixels != null)
            {
                ushort r = pixels.Get(x, y, 0);
                ushort g = colorChannels == 1 ? r : pixels.Get(x, y, 1);
                ushort b = colorChannels == 1 ? r : pixels.Get(x, y, 2);
                ushort a = resultChannels > colorChannels ? pixels.Get(x, y, colorChannels) : (ushort)Full;
                current = new PixelValue(r, g, b, a);
            }
            if (current == next) return;
            var editor = pixels ??= NewEditor();
            if (current == original) changedPixels++;
            if (next == original) changedPixels--;
            editor.Set(x, y, 0, next.R);
            if (colorChannels == 3)
            {
                editor.Set(x, y, 1, next.G);
                editor.Set(x, y, 2, next.B);
            }
            if (resultChannels > colorChannels) editor.Set(x, y, colorChannels, next.A);
            published = null;
        }

        private PrecisionTileRaster.Editor NewEditor()
        {
            if (!promoteTransparencyKey) return source.samples.Edit();

            // PNG transparency keys cannot represent new partial alpha, or a
            // previously transparent key color that is now visible. Promote
            // once, only when a stroke actually changes the image.
            var editor = PrecisionTileRaster.Blank(source.Width, source.Height, resultChannels).Edit();
            for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                {
                    var p = source.Pixel(x, y);
                    editor.Set(x, y, 0, p.R);
                    if (colorChannels == 3)
                    {
                        editor.Set(x, y, 1, p.G);
                        editor.Set(x, y, 2, p.B);
                    }
                    editor.Set(x, y, colorChannels, p.A);
                }
            return editor;
        }
    }
}
