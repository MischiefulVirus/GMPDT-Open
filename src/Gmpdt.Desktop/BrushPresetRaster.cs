// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Imaging = System.Drawing.Imaging;
using SD2D = System.Drawing.Drawing2D;
using SD = System.Drawing;

namespace PaintClone
{
    /// <summary>Portable port of BrushStroke: stamps one preset stroke into a layer bitmap.</summary>
    internal sealed class BrushPresetRaster
    {
        private sealed class Tile
        {
            public readonly byte[] Coverage = new byte[4096];
            public readonly int[] Original = new int[4096];
        }

        internal sealed record RecolorOptions(int TolerancePercent, byte[] Selection, bool PixelClipping,
            int SpacingPercent = 1, SD2D.HatchStyle? Hatch = null, Action<SD.Rectangle> Touch = null);

        internal sealed record AutomationOptions(int SpacingPercent, byte[] Selection, bool Erase, bool AlphaLock);

        private static readonly ConditionalWeakTable<BrushPreset, byte[]> grainTiles = new();

        private readonly SD.Bitmap bitmap;
        private readonly BrushPreset preset;
        private readonly Dictionary<(int, int), Tile> tiles = new();
        private readonly float radius, hardness, spacing, strokeOpacity;
        private readonly bool aa;
        private readonly int color, secondaryColor;
        private readonly RecolorOptions recolor;
        private readonly PenPressureSettings pressure;
        private readonly AutomationOptions automation;
        private readonly int recolorTolerance;
        private readonly int[] recolorPattern;
        private readonly byte[] grainTile;
        private readonly Random random;
        private readonly int width, height;
        private SD.PointF last;
        private float traveled;
        private bool started;
        private float remaining;
        private float lastPressure = 1f;

        internal bool Modified { get; private set; }

        internal BrushPresetRaster(SD.Bitmap target, int width, int height, BrushPreset preset,
            SD.Color primary, SD.Color secondary, double diameter, double hardnessPercent, double opacity, bool antialias,
            RecolorOptions recolor = null, AutomationOptions automation = null, PenPressureSettings pressure = default)
        {
            bitmap = target ?? throw new ArgumentNullException(nameof(target));
            this.recolor = recolor;
            this.automation = automation;
            this.pressure = pressure;
            preset = recolor != null ? BrushPreset.Builtins[0] : preset;
            this.preset = preset ?? throw new ArgumentNullException(nameof(preset));
            this.width = Math.Min(width, target.Width);
            this.height = Math.Min(height, target.Height);
            radius = Math.Max(.25f, (float)diameter / 2);
            hardness = (float)hardnessPercent / 100f;
            spacing = Math.Max(preset.RequiresDabs ? Math.Max(.7f, radius * .11f) : .1f,
                (float)diameter * (recolor?.SpacingPercent ?? automation?.SpacingPercent ?? Math.Max(1, preset.DefaultSpacing)) / 100f);
            strokeOpacity = Math.Clamp((float)opacity, 0, 1);
            aa = antialias;
            color = primary.ToArgb();
            secondaryColor = secondary.ToArgb();
            if (preset.Grain > 0 || preset.DualColor) grainTile = grainTiles.GetValue(preset, MakeGrain);
            random = new Random(preset.Seed);
            if (recolor != null)
            {
                recolorTolerance = (int)(Math.Clamp(recolor.TolerancePercent, 0, 100) * 2.55);
                if (recolor.Hatch is { } hatch)
                {
                    using var pattern = Px.Make(8, 8);
                    using (var g = SD.Graphics.FromImage(pattern))
                    using (var brush = new SD.HatchBrush(hatch, primary, secondary))
                    {
                        g.CompositingMode = SD2D.CompositingMode.SourceCopy;
                        g.FillRectangle(brush, 0, 0, 8, 8);
                    }
                    recolorPattern = Px.Get(pattern);
                }
            }
        }

        internal void Add(SD.PointF point, float rawPressure = 1f)
        {
            if (pressure.Enabled)
            {
                AddPressureSample(point, pressure.Map(rawPressure));
                return;
            }
            float dx = point.X - last.X, dy = point.Y - last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            // Near-adjacent tips are rasterized as one swept footprint so large brushes stay fast.
            if (!started)
                Stamp(point, 0, 0);
            else if (!preset.RequiresDabs && spacing <= Math.Max(0.8f, radius * 0.04f))
                Paint(last, point, RadiusAt(traveled + distance), 0);
            else if (distance >= remaining)
            {
                for (float d = remaining; d <= distance; d += spacing)
                {
                    var p = new SD.PointF(last.X + dx * d / distance, last.Y + dy * d / distance);
                    Stamp(p, MathF.Atan2(dy, dx), traveled + d);
                }
                remaining = spacing - ((distance - remaining) % spacing);
            }
            else remaining -= distance;
            if (!started) remaining = spacing;
            if (started) traveled += distance;
            last = point;
            started = true;
        }

        // Start a sweep with the previous sample's width/opacity and interpolate
        // along its length, even if the compositor coalesces pen movement events.
        private void AddPressureSample(SD.PointF point, float sample)
        {
            float dx = point.X - last.X, dy = point.Y - last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            bool sweep = !preset.RequiresDabs && spacing <= Math.Max(.8f, radius * .04f);
            if (!started)
            {
                Stamp(point, 0, 0, sample);
                remaining = SpacingAt(sample);
            }
            else if (sweep)
            {
                Paint(last, point, RadiusAt(traveled) * SizeAt(lastPressure), 0,
                    RadiusAt(traveled + distance) * SizeAt(sample), OpacityAt(lastPressure), OpacityAt(sample));
            }
            else if (distance > 0)
            {
                float heading = MathF.Atan2(dy, dx);
                float d = remaining;
                for (; d <= distance; )
                {
                    float t = d / distance;
                    float atPressure = lastPressure + (sample - lastPressure) * t;
                    Stamp(new SD.PointF(last.X + dx * t, last.Y + dy * t), heading, traveled + d, atPressure);
                    d += SpacingAt(atPressure);
                }
                remaining = d - distance;
            }
            else if (sample > lastPressure)
            {
                // Pressure may change before the nib moves. Do not require a new
                // coordinate to make a stationary press darker or wider.
                Stamp(point, 0, traveled, sample);
            }
            if (started) traveled += distance;
            last = point;
            lastPressure = sample;
            started = true;
        }

        private float SizeAt(float value) => pressure.Size ? .05f + .95f * value : 1f;
        private float OpacityAt(float value) => pressure.Opacity ? value : 1f;
        private float SpacingAt(float value) => Math.Max(preset.RequiresDabs ? .7f : .1f, spacing * SizeAt(value));

        private float RadiusAt(float distance) =>
            radius * (1 - preset.Taper * (1 - Math.Min(1, distance / (radius * 5))));

        private void Stamp(SD.PointF p, float heading, float distance, float sample = 1f)
        {
            if (preset.Scatter > 0)
            {
                float angle = random.NextSingle() * MathF.PI * 2;
                float length = preset.Scatter * radius * SizeAt(sample) * random.NextSingle();
                p = new SD.PointF(p.X + MathF.Cos(angle) * length, p.Y + MathF.Sin(angle) * length);
            }
            float rotation = (preset.Rotation + (2 * random.NextSingle() - 1) * preset.RotationJitter) * MathF.PI / 180;
            if (preset.FollowStroke) rotation += heading;
            Paint(p, p, RadiusAt(distance) * SizeAt(sample), rotation, opacityA: OpacityAt(sample), opacityB: OpacityAt(sample));
        }

        private unsafe void Paint(SD.PointF a, SD.PointF b, float localRadius, float angle,
            float endRadius = -1, float opacityA = 1, float opacityB = 1)
        {
            if (width <= 0 || height <= 0) return;
            bool variableRadius = endRadius >= 0 && localRadius != endRadius;
            float reach = Math.Max(.25f, Math.Max(localRadius, endRadius)) *
                (preset.Tip == null ? 1 : 1.42f) + (aa ? .5f : 0);
            if (opacityA <= 0 && opacityB <= 0) return;
            float reachSquared = reach * reach;
            float inverseDiameter = 0.5f / Math.Max(.25f, localRadius);
            float cs = MathF.Cos(angle), sn = MathF.Sin(angle);
            float fade = Math.Max(1f, (1 - hardness) * localRadius + 0.5f);
            int x0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.X, b.X) - reach));
            int y0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.Y, b.Y) - reach));
            int x1 = Math.Min(width, (int)MathF.Ceiling(Math.Max(a.X, b.X) + reach));
            int y1 = Math.Min(height, (int)MathF.Ceiling(Math.Max(a.Y, b.Y) + reach));
            if (x1 <= x0 || y1 <= y0) return;

            var region = new SD.Rectangle(x0, y0, x1 - x0, y1 - y0);
            bool changed = false;
            var data = bitmap.LockBits(region, Imaging.ImageLockMode.ReadWrite, Imaging.PixelFormat.Format32bppArgb);
            float dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
            try
            {
                for (int y = y0; y < y1; y++)
                {
                    var row = (int*)((byte*)data.Scan0 + (long)(y - y0) * data.Stride);
                    Tile tile = null;
                    int previousTile = -1;
                    float py = y + 0.5f - a.Y;
                    for (int x = x0; x < x1; x++)
                    {
                        float px = x + 0.5f - a.X;
                        float t = len == 0 ? 1 : Math.Clamp((px * dx + py * dy) / len, 0, 1);
                        float u = px - t * dx, v = py - t * dy, d = u * u + v * v;
                        if (d >= reachSquared) continue;
                        float pixelReach = reach, pixelFade = fade;
                        if (variableRadius)
                        {
                            float pixelRadius = localRadius + (endRadius - localRadius) * t;
                            pixelReach = Math.Max(.25f, pixelRadius) + (aa ? .5f : 0);
                            if (d >= pixelReach * pixelReach) continue;
                            pixelFade = Math.Max(1f, (1 - hardness) * pixelRadius + .5f);
                        }
                        int selection = 255;
                        if ((recolor?.Selection ?? automation?.Selection) is { } mask)
                        {
                            selection = mask[y * width + x];
                            if (recolor?.PixelClipping == true) selection = selection >= 128 ? 255 : 0;
                            if (selection == 0) continue;
                        }
                        int coverage;
                        if (preset.Tip != null)
                        {
                            float nx = (.5f + (u * cs + v * sn) * inverseDiameter) * preset.TipWidth;
                            float ny = (.5f + (-u * sn + v * cs) * inverseDiameter) * preset.TipHeight;
                            if (nx < 0 || ny < 0 || nx >= preset.TipWidth || ny >= preset.TipHeight) continue;
                            coverage = aa ? SampleTip(nx - .5f, ny - .5f) : preset.Tip[(int)ny * preset.TipWidth + (int)nx];
                        }
                        else coverage = aa ? (int)(Math.Min(1, (pixelReach - MathF.Sqrt(d)) / pixelFade) * 255 + 0.5f) : 255;
                        float noise = Grain(x, y);
                        if (preset.Grain > 0) coverage = (int)(coverage * (1 - preset.Grain * noise));
                        if (recolor != null || automation != null) coverage = (coverage * selection + 127) / 255;
                        if (preset.Opacity < 1) coverage = (int)(coverage * preset.Opacity + .5f);
                        float effectiveOpacity = opacityA == 1 && opacityB == 1 ? strokeOpacity :
                            strokeOpacity * (opacityA + (opacityB - opacityA) * t);
                        if (effectiveOpacity < 1) coverage = (int)(coverage * effectiveOpacity + .5f);
                        if (coverage <= 0) continue;

                        int tileX = x >> 6;
                        if (tileX != previousTile)
                        {
                            var key = (tileX, y >> 6);
                            if (!tiles.TryGetValue(key, out tile)) tiles.Add(key, tile = new Tile());
                            previousTile = tileX;
                        }
                        int i = (y & 63) * 64 + (x & 63), col = x - x0;
                        // A stroke accumulates per-pixel coverage, not per-dab alpha: only the
                        // strongest dab wins and it is always recomputed from the stroke's original.
                        if (coverage <= tile.Coverage[i]) continue;
                        if (tile.Coverage[i] == 0) tile.Original[i] = row[col];
                        int original = tile.Original[i];
                        if (recolor != null && ((original >>> 24) == 0 ||
                            !RecolorMatches(original, secondaryColor, recolorTolerance))) continue;
                        tile.Coverage[i] = (byte)coverage;

                        int source = recolorPattern == null ? color : recolorPattern[(y & 7) * 8 + (x & 7)];
                        if (preset.DualColor) source = Px.Lerp(source, secondaryColor, (int)(noise * 170));
                        if (preset.WetMix > 0 && (original >>> 24) > 0)
                        {
                            int mixing = (int)(preset.WetMix * (original >>> 24));
                            source = (source & unchecked((int)0xFF000000)) | (Px.Lerp(source, original, mixing) & 0xFFFFFF);
                        }
                        // WinForms Recolor lerps RGB from the original matched pixel and
                        // preserves its alpha; brush blend/overwrite does not affect this mode.
                        int result = recolor == null ? Px.Over(original, (source & 0xFFFFFF) | (coverage << 24))
                            : Px.Lerp(original, (original & unchecked((int)0xFF000000)) | (source & 0xFFFFFF), coverage);
                        if (automation?.Erase == true)
                            result = (original & 0xFFFFFF) | (((original >>> 24) * (255 - coverage) / 255) << 24);
                        else if (automation != null)
                            result = Px.Over(original, (source & 0xFFFFFF) | (((source >>> 24) * coverage / 255) << 24));
                        if (automation?.AlphaLock == true) result = Px.WithOriginalAlpha(original, result);
                        if (row[col] == result) continue;
                        row[col] = result;
                        changed = true;
                    }
                }
            }
            finally { bitmap.UnlockBits(data); }
            if (changed)
            {
                Modified = true;
                recolor?.Touch?.Invoke(region);
            }
        }

        private static bool RecolorMatches(int a, int b, int tolerance)
        {
            for (int shift = 0; shift <= 16; shift += 8)
                if (Math.Abs(((a >> shift) & 255) - ((b >> shift) & 255)) > tolerance) return false;
            return true;
        }

        private float Grain(int x, int y)
        {
            if (grainTile == null) return 0;
            int a = (int)(x / preset.TextureScale) & 127, b = (int)(y / preset.TextureScale) & 127;
            return grainTile[b * 128 + a] / 255f;
        }

        private int SampleTip(float x, float y)
        {
            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
            float u = x - x0, v = y - y0;
            float a = At(x0, y0) * (1 - u) + At(x0 + 1, y0) * u;
            float b = At(x0, y0 + 1) * (1 - u) + At(x0 + 1, y0 + 1) * u;
            return (int)(a * (1 - v) + b * v + .5f);

            int At(int sx, int sy) => (uint)sx < (uint)preset.TipWidth && (uint)sy < (uint)preset.TipHeight
                ? preset.Tip[sy * preset.TipWidth + sx] : 0;
        }

        private static byte[] MakeGrain(BrushPreset brush)
        {
            var tile = new byte[128 * 128];
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    tile[y * 128 + x] = (byte)(255 * (.76f * Field(x, y, 8) + .24f * Field(x, y, 2)));
            return tile;

            float Field(int x, int y, int cell)
            {
                int u = x / cell, v = y / cell, wrap = 128 / cell - 1;
                float s = (x % cell) / (float)cell, t = (y % cell) / (float)cell;
                s = s * s * (3 - 2 * s); t = t * t * (3 - 2 * t);
                float a = Hash(u, v), b = Hash(u + 1, v), c = Hash(u, v + 1), d = Hash(u + 1, v + 1);
                return (a + (b - a) * s) * (1 - t) + (c + (d - c) * s) * t;

                float Hash(int sx, int sy)
                {
                    uint hash = unchecked((uint)((sx & wrap) * 73856093 ^ (sy & wrap) * 19349663 ^ brush.Seed ^ cell));
                    hash = unchecked((hash ^ hash >> 13) * 1274126177u);
                    return ((hash ^ hash >> 16) & 65535) / 65535f;
                }
            }
        }

        internal static SD.Bitmap RenderPreview(BrushPreset preset)
        {
            const int w = 185, h = 24;
            var layer = new SD.Bitmap(w, h);
            try
            {
                var raster = new BrushPresetRaster(layer, w, h, preset, SD.Color.Black, SD.Color.Gray,
                    Math.Clamp(preset.DefaultSize, 4, 19), preset.DefaultHardness < 0 ? 75 : preset.DefaultHardness, 1, true);
                for (int x = 10; x < 175; x += 2) raster.Add(new SD.PointF(x, 12 + 3 * (float)Math.Sin(x / 21d)));

                var pixels = Px.Get(layer);
                for (int i = 0; i < pixels.Length; i++) pixels[i] = Px.Over(unchecked((int)0xFFFFFFFF), pixels[i]);
                var result = new SD.Bitmap(w, h);
                Px.Set(result, pixels);
                return result;
            }
            finally { layer.Dispose(); }
        }
    }
}
