// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal bool IsGrayscale => colorType is 0 or 4;

    /// <summary>A single undoable stroke. No viewport or 8-bit raster is used for blending.</summary>
    internal sealed class PaintStroke
    {
        private const int TileSide = 64;
        private readonly HighDepthPng source;
        private readonly Dictionary<(int X, int Y), ushort[]> coverage = new();
        private readonly (ushort R, ushort G, ushort B) color;
        private readonly ushort opacity;
        private readonly double radius;
        private readonly bool erase;
        private readonly PaintStrokeStyle? style;
        private readonly PrecisionSelection? selection;

        private readonly PrecisionTileRaster.Editor pixels;
        private readonly byte outputType;
        private readonly int stride;
        private readonly Dictionary<uint, byte[]> metadata;
        private HighDepthPng? image;
        internal HighDepthPng Image
        {
            get
            {
                if (image != null) return image;
                var copy = new Dictionary<uint, byte[]>(metadata.Count);
                foreach (var pair in metadata) copy.Add(pair.Key, (byte[])pair.Value.Clone());
                return image = new HighDepthPng(source.Width, source.Height, outputType, stride, pixels.Freeze(), copy);
            }
        }
        internal bool Changed { get; private set; }

        internal PaintStroke(HighDepthPng source, (ushort R, ushort G, ushort B) color,
            ushort opacity, double diameter, bool erase, PrecisionSelection? selection = null, PaintStrokeStyle? style = null)
        {
            if (!double.IsFinite(diameter) || diameter < 1 || diameter > 256)
                throw new ArgumentOutOfRangeException(nameof(diameter));
            if (!erase && source.IsGrayscale && (color.R != color.G || color.G != color.B))
                throw new ArgumentException("Use equal red, green and blue values on a grayscale PNG.");
            if (selection != null && (selection.Width != source.Width || selection.Height != source.Height))
                throw new ArgumentException("The precision selection must match the layer dimensions.", nameof(selection));
            this.source = source.Snapshot();
            this.color = color;
            this.opacity = opacity;
            radius = diameter / 2;
            this.erase = erase;
            this.style = style;
            this.selection = selection;
            metadata = source.CloneMetadata();
            metadata.Remove(0x73424954); // sBIT is no longer a meaningful bound after painting.
            bool hasKey = metadata.Remove(0x74524E53);
            int colors = source.IsGrayscale ? 1 : 3;
            bool addAlpha = (erase || hasKey) && source.channels == colors;
            stride = source.channels + (addAlpha ? 1 : 0);
            outputType = addAlpha ? (byte)(source.IsGrayscale ? 4 : 6) : source.colorType;
            pixels = (addAlpha ? PrecisionTileRaster.Blank(source.Width, source.Height, stride) : source.samples).Edit();
            if (addAlpha)
            {
                Span<ushort> raw = stackalloc ushort[4];
                for (int y = 0; y < source.Height; y++)
                    for (int x = 0; x < source.Width; x++)
                    {
                        source.samples.CopyPixelTo(x, y, raw);
                        for (int c = 0; c < colors; c++) pixels.Set(x, y, c, raw[c]);
                        pixels.Set(x, y, colors, hasKey ? source.Pixel(x, y).A : ushort.MaxValue);
                    }
            }
        }

        internal void DrawSegment(double ax, double ay, double bx, double by) =>
            DrawSegment(ax, ay, bx, by, (1, 1), (1, 1));

        internal void DrawSegment(double ax, double ay, double bx, double by,
            (double Width, double Opacity) from, (double Width, double Opacity) to)
        {
            if (opacity == 0 || !double.IsFinite(ax) || !double.IsFinite(ay) ||
                !double.IsFinite(bx) || !double.IsFinite(by)) return;
            double fromRadius = Math.Max(.25, radius * FiniteUnit(from.Width));
            double toRadius = Math.Max(.25, radius * FiniteUnit(to.Width));
            double fromOpacity = opacity * FiniteUnit(from.Opacity);
            double toOpacity = opacity * FiniteUnit(to.Opacity);
            if (fromOpacity <= 0 && toOpacity <= 0) return;
            double dx = bx - ax, dy = by - ay;
            double length = Math.Sqrt(dx * dx + dy * dy);
            // Walk small capsule sections so a long diagonal never scans an entire giant bounding box.
            // Width and opacity interpolate in the original image-space segment, not preview pixels.
            int sections = Math.Max(1, (int)Math.Ceiling(length / Math.Max(radius, 8)));
            for (int i = 0; i < sections; i++)
            {
                double first = i / (double)sections, last = (i + 1) / (double)sections;
                PaintCapsule(ax + dx * i / sections, ay + dy * i / sections,
                    ax + dx * (i + 1) / sections, ay + dy * (i + 1) / sections,
                    Lerp(fromRadius, toRadius, first), Lerp(fromRadius, toRadius, last),
                    Lerp(fromOpacity, toOpacity, first), Lerp(fromOpacity, toOpacity, last),
                    includeStartCap: i == 0, includeEndCap: i == sections - 1);
            }
        }

        private static double FiniteUnit(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1;
        private static double Lerp(double from, double to, double at) => from + (to - from) * at;

        private void PaintCapsule(double ax, double ay, double bx, double by,
            double fromRadius, double toRadius, double fromOpacity, double toOpacity,
            bool includeStartCap, bool includeEndCap)
        {
            double dx = bx - ax, dy = by - ay, length2 = dx * dx + dy * dy;
            double edge = Math.Max(fromRadius, toRadius) + 0.5;
            int left = Math.Max(0, (int)Math.Floor(Math.Min(ax, bx) - edge));
            int top = Math.Max(0, (int)Math.Floor(Math.Min(ay, by) - edge));
            int right = Math.Min(source.Width - 1, (int)Math.Ceiling(Math.Max(ax, bx) + edge));
            int bottom = Math.Min(source.Height - 1, (int)Math.Ceiling(Math.Max(ay, by) + edge));
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    double rx = x + 0.5 - ax, ry = y + 0.5 - ay;
                    double projected = length2 == 0 ? 1 : (rx * dx + ry * dy) / length2;
                    // Sections only bound renderer work. Internal sections must not create
                    // end caps, or a higher-pressure next section paints backward into this one.
                    if ((!includeStartCap && projected < 0) || (!includeEndCap && projected > 1)) continue;
                    double t = Math.Clamp(projected, 0, 1);
                    double ox = rx - t * dx, oy = ry - t * dy;
                    double localRadius = Lerp(fromRadius, toRadius, t);
                    double localOpacity = Lerp(fromOpacity, toOpacity, t);
                    double distance = Math.Sqrt(ox * ox + oy * oy);
                    double shape = style?.CoverageFactor(x, y, localRadius, distance) ?? Math.Clamp(localRadius + .5 - distance, 0, 1);
                    ushort strength = (ushort)Math.Round(localOpacity * shape);
                    if (selection != null) strength = selection.ApplyToStrength(x, y, strength);
                    if (strength == 0) continue;
                    var tileKey = (x / TileSide, y / TileSide);
                    if (!coverage.TryGetValue(tileKey, out var tile)) coverage.Add(tileKey, tile = new ushort[TileSide * TileSide]);
                    int local = (x % TileSide) + (y % TileSide) * TileSide;
                    if (strength <= tile[local]) continue;
                    tile[local] = strength;
                    PaintPixel(x, y, strength);
                }
        }

        private void PaintPixel(int x, int y, ushort strength)
        {
            long max = ushort.MaxValue;
            var original = source.Pixel(x, y);
            bool gray = source.IsGrayscale;
            int colors = gray ? 1 : 3;
            long oldWeight = (long)original.A * (max - strength);
            long newWeight = erase ? 0 : strength * max;
            long total = oldWeight + newWeight;
            ushort alpha = (ushort)((total + max / 2) / max);
            if (!erase && total > 0)
            {
                SetIfChanged(x, y, 0, Blend(original.R, color.R));
                if (!gray)
                {
                    SetIfChanged(x, y, 1, Blend(original.G, color.G));
                    SetIfChanged(x, y, 2, Blend(original.B, color.B));
                }
            }
            if (stride > colors) SetIfChanged(x, y, colors, alpha);

            ushort Blend(ushort prior, ushort painted) =>
                (ushort)((prior * oldWeight + painted * newWeight + total / 2) / total);
        }

        private void SetIfChanged(int x, int y, int channel, ushort value)
        {
            if (pixels.Get(x, y, channel) == value) return;
            pixels.Set(x, y, channel, value);
            image = null;
            Changed = true;
        }
    }
}
