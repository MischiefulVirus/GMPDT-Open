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
            public byte[] Flow, Fill;
            public int[][] Components;
        }

        internal sealed record RecolorOptions(int TolerancePercent, byte[] Selection, bool PixelClipping,
            int SpacingPercent = 1, SD2D.HatchStyle? Hatch = null, Action<SD.Rectangle> Touch = null);

        internal sealed record AutomationOptions(int SpacingPercent, byte[] Selection, bool Erase, bool AlphaLock);

        private static readonly ConditionalWeakTable<BrushPreset, byte[]> grainTiles = new();

        private readonly SD.Bitmap bitmap;
        private readonly BrushPreset preset;
        private readonly BrushAdvancedSettings advanced;
        private readonly BrushPass[] passes;
        private readonly bool speedEnabled, usesFlow, usesOutline;
        private readonly float flow, minimumWidth, minimumOpacity;
        private List<(SD.PointF Point, float Pressure, float Speed)> taperSamples;
        private float replayEnd = -1;
        private float lastSpeed;
        private int materialCursor;
        private const int MaxTaperSamples = 4096, MaxTaperTiles = 2048;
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
        private Random random;
        private readonly int width, height;
        private SD.PointF last;
        private float traveled;
        private bool started;
        private float remaining;
        private float lastPressure = 1f;

        internal bool Modified { get; private set; }

        internal BrushPresetRaster(SD.Bitmap target, int width, int height, BrushPreset preset,
            SD.Color primary, SD.Color secondary, double diameter, double hardnessPercent, double opacity, bool antialias,
            RecolorOptions recolor = null, AutomationOptions automation = null, PenPressureSettings pressure = default,
            bool usePresetPressure = false, bool allowEndTaper = true)
        {
            bitmap = target ?? throw new ArgumentNullException(nameof(target));
            this.recolor = recolor;
            this.automation = automation;
            preset = recolor != null ? BrushPreset.Builtins[0] : preset;
            this.preset = preset ?? throw new ArgumentNullException(nameof(preset));
            advanced = preset.Advanced?.Normalize();
            if (recolor == null && automation?.Erase != true) passes = advanced?.Passes;
            this.pressure = usePresetPressure && advanced != null
                ? new PenPressureSettings(advanced.PressureSize ?? pressure.Size, advanced.PressureOpacity ?? pressure.Opacity,
                    advanced.PressureCurve is float exponent ? exponent : pressure.Curve)
                : pressure;
            minimumWidth = advanced?.MinimumWidth ?? .05f;
            minimumOpacity = advanced?.MinimumOpacity ?? 0;
            flow = advanced?.Flow ?? 1;
            usesFlow = flow < 1 && recolor == null;
            usesOutline = advanced is { Outline: > 0 } && preset.Tip == null && !(preset.Materials is { Length: > 0 }) &&
                recolor == null && automation?.Erase != true;
            speedEnabled = advanced != null && (advanced.SpeedWidth != 0 || advanced.SpeedSpacing != 0 || advanced.SpeedOpacity != 0);
            if (allowEndTaper && advanced is { EndTaper: > 0 })
                taperSamples = new List<(SD.PointF Point, float Pressure, float Speed)>();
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

        internal bool UsesSpeed => speedEnabled;

        internal void Add(SD.PointF point, float rawPressure = 1f, float speed = 0)
        {
            if (taperSamples != null)
            {
                if (taperSamples.Count >= MaxTaperSamples || tiles.Count > MaxTaperTiles) taperSamples = null;
                else taperSamples.Add((point, rawPressure, speed));
            }
            if (pressure.Enabled || speedEnabled || replayEnd >= 0)
            {
                AddDynamicSample(point, pressure.Enabled ? pressure.Map(rawPressure) : 1f,
                    float.IsFinite(speed) ? Math.Clamp(speed, 0f, 1f) : 0);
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

        // Replay only opted-in, reasonably bounded strokes. Each occupied pixel in the
        // tile cache carries the exact pre-stroke color, so the tapered pass can replace
        // the provisional stroke without introducing another undo entry.
        internal unsafe void Finish()
        {
            var samples = taperSamples;
            taperSamples = null;
            if (samples is not { Count: >= 2 } || traveled <= .5f || !Modified || tiles.Count > MaxTaperTiles)
                return;

            foreach (var entry in tiles)
            {
                int left = entry.Key.Item1 * 64, top = entry.Key.Item2 * 64;
                var region = SD.Rectangle.FromLTRB(left, top, Math.Min(width, left + 64), Math.Min(height, top + 64));
                var data = bitmap.LockBits(region, Imaging.ImageLockMode.ReadWrite, Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < region.Height; y++)
                    {
                        var row = (int*)((byte*)data.Scan0 + (long)y * data.Stride);
                        for (int x = 0; x < region.Width; x++)
                        {
                            int index = y * 64 + x;
                            if (entry.Value.Coverage[index] != 0) row[x] = entry.Value.Original[index];
                        }
                    }
                }
                finally { bitmap.UnlockBits(data); }
            }

            // Keep Modified true: a live preview was invalidated even if its tapered
            // replacement turns out to be visually empty.
            tiles.Clear();
            random = new Random(preset.Seed);
            materialCursor = 0;
            replayEnd = traveled;
            started = false; last = default; traveled = 0; remaining = 0;
            lastPressure = 1; lastSpeed = 0;
            try
            {
                foreach (var sample in samples) Add(sample.Point, sample.Pressure, sample.Speed);
            }
            finally { replayEnd = -1; }
        }

        // Interpolate coalesced samples; use the original legacy path whenever no
        // dynamic input or finishing pass changes it.
        private void AddDynamicSample(SD.PointF point, float sample, float speed)
        {
            float dx = point.X - last.X, dy = point.Y - last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            bool sweep = !preset.RequiresDabs && spacing <= Math.Max(.8f, radius * .04f) &&
                (!speedEnabled || advanced.SpeedSpacing == 0);
            if (!started)
            {
                Stamp(point, 0, 0, sample, speed);
                remaining = SpacingAt(sample, speed);
            }
            else if (sweep)
            {
                Paint(last, point, RadiusAt(traveled) * SizeAt(lastPressure, lastSpeed), 0,
                    RadiusAt(traveled + distance) * SizeAt(sample, speed),
                    OpacityAt(lastPressure, lastSpeed), OpacityAt(sample, speed));
            }
            else if (distance > 0)
            {
                float heading = MathF.Atan2(dy, dx);
                float d = remaining;
                for (; d <= distance; )
                {
                    float t = d / distance;
                    float p = lastPressure + (sample - lastPressure) * t;
                    float v = lastSpeed + (speed - lastSpeed) * t;
                    Stamp(new SD.PointF(last.X + dx * t, last.Y + dy * t), heading, traveled + d, p, v);
                    d += SpacingAt(p, v);
                }
                remaining = d - distance;
            }
            else if (sample > lastPressure)
            {
                Stamp(point, 0, traveled, sample, speed);
            }
            if (started) traveled += distance;
            last = point; lastPressure = sample; lastSpeed = speed; started = true;
        }

        private float SizeAt(float value, float speed) =>
            (pressure.Size ? minimumWidth + (1 - minimumWidth) * value : 1f)
            * (speedEnabled ? SpeedScale(advanced.SpeedWidth, speed) : 1);
        private float OpacityAt(float value, float speed) => Math.Min(1,
            (pressure.Opacity ? minimumOpacity + (1 - minimumOpacity) * value : 1f)
            * (speedEnabled ? SpeedScale(advanced.SpeedOpacity, speed) : 1));
        private float SpacingAt(float value, float speed) => Math.Max(preset.RequiresDabs ? .7f : .1f,
            spacing * SizeAt(value, speed) * (speedEnabled ? SpeedScale(advanced.SpeedSpacing, speed) : 1));
        private static float SpeedScale(float influence, float speed) => Math.Max(.1f, 1 + influence * speed);

        private float RadiusAt(float distance)
        {
            float value = radius * (1 - preset.Taper * (1 - Math.Min(1, distance / (radius * 5))));
            if (replayEnd >= 0 && advanced is { EndTaper: > 0 })
            {
                float length = Math.Min(replayEnd, Math.Max(1, radius * 2 * advanced.EndTaperLength));
                float tail = Math.Clamp((replayEnd - distance) / length, 0, 1);
                value *= 1 - advanced.EndTaper * (1 - tail * tail * (3 - 2 * tail));
            }
            return value;
        }

        private void Stamp(SD.PointF p, float heading, float distance, float sample = 1f, float speed = 0)
        {
            float size = SizeAt(sample, speed);
            float particleScale = 1;
            if (preset.Scatter > 0)
            {
                float angle = random.NextSingle() * MathF.PI * 2;
                float length = preset.Scatter * radius * size * random.NextSingle();
                p = new SD.PointF(p.X + MathF.Cos(angle) * length, p.Y + MathF.Sin(angle) * length);
                particleScale = advanced?.ScatterSize ?? 1;
                if (advanced is { ScatterSizeJitter: > 0 })
                    particleScale *= 1 - advanced.ScatterSizeJitter * random.NextSingle() * .95f;
            }
            float rotation = (preset.Rotation + (2 * random.NextSingle() - 1) * preset.RotationJitter) * MathF.PI / 180;
            if (preset.FollowStroke) rotation += heading;
            BrushMaterial material = null;
            if (preset.Materials is { Length: > 0 } materials)
                material = materials[preset.MaterialOrder == BrushMaterialOrder.SeededRandom
                    ? random.Next(materials.Length) : materialCursor++ % materials.Length];
            Paint(p, p, RadiusAt(distance) * size * particleScale, rotation,
                opacityA: OpacityAt(sample, speed), opacityB: OpacityAt(sample, speed), material: material);
        }

        private void Paint(SD.PointF a, SD.PointF b, float localRadius, float angle,
            float endRadius = -1, float opacityA = 1, float opacityB = 1, BrushMaterial material = null)
        {
            PaintComponent(a, b, localRadius, angle, endRadius, opacityA, opacityB, material, 0);
            if (passes == null) return;
            float diameter = radius * 2;
            for (int i = 0; i < passes.Length; i++)
            {
                var pass = passes[i];
                if (pass.Opacity <= 0) continue;
                float offsetX = pass.OffsetX * diameter, offsetY = pass.OffsetY * diameter;
                PaintComponent(new SD.PointF(a.X + offsetX, a.Y + offsetY),
                    new SD.PointF(b.X + offsetX, b.Y + offsetY), localRadius * pass.Width, 0,
                    endRadius < 0 ? -1 : endRadius * pass.Width,
                    opacityA * pass.Opacity, opacityB * pass.Opacity, null, i + 1);
            }
        }

        private unsafe void PaintComponent(SD.PointF a, SD.PointF b, float localRadius, float angle,
            float endRadius, float opacityA, float opacityB, BrushMaterial material, int component)
        {
            if (width <= 0 || height <= 0) return;
            bool variableRadius = endRadius >= 0 && localRadius != endRadius;
            bool basePass = component == 0, layered = passes != null;
            bool flowPass = basePass && usesFlow, outlinePass = basePass && usesOutline;
            bool bitmapTip = basePass && (preset.Tip != null || material != null);
            float overallOpacity = layered ? 1 : strokeOpacity;
            float presetOpacity = layered ? 1 : preset.Opacity;
            float reach = Math.Max(.25f, Math.Max(localRadius, endRadius)) * (bitmapTip ? 1.42f : 1) + (aa ? .5f : 0);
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
                        int coverage, stampColor = !basePass && passes[component - 1].Secondary ? secondaryColor : color;
                        if (material != null)
                        {
                            float nx = (.5f + (u * cs + v * sn) * inverseDiameter) * material.Width;
                            float ny = (.5f + (-u * sn + v * cs) * inverseDiameter) * material.Height;
                            if (nx < 0 || ny < 0 || nx >= material.Width || ny >= material.Height) continue;
                            int tint = SampleMaterial(material, nx, ny, aa);
                            coverage = tint >>> 24;
                            if (!material.Tint) stampColor = tint;
                        }
                        else if (bitmapTip)
                        {
                            float nx = (.5f + (u * cs + v * sn) * inverseDiameter) * preset.TipWidth;
                            float ny = (.5f + (-u * sn + v * cs) * inverseDiameter) * preset.TipHeight;
                            if (nx < 0 || ny < 0 || nx >= preset.TipWidth || ny >= preset.TipHeight) continue;
                            coverage = aa ? SampleTip(nx - .5f, ny - .5f) : preset.Tip[(int)ny * preset.TipWidth + (int)nx];
                        }
                        else coverage = aa ? (int)(Math.Min(1, (pixelReach - MathF.Sqrt(d)) / pixelFade) * 255 + 0.5f) : 255;
                        float noise = basePass ? Grain(x, y) : 0;
                        if (basePass && preset.Grain > 0) coverage = (int)(coverage * (1 - preset.Grain * noise));
                        if (recolor != null || automation != null) coverage = (coverage * selection + 127) / 255;
                        float effectiveOpacity = opacityA == 1 && opacityB == 1 ? overallOpacity :
                            overallOpacity * (opacityA + (opacityB - opacityA) * t);
                        if (!flowPass)
                        {
                            if (presetOpacity < 1) coverage = (int)(coverage * presetOpacity + .5f);
                            if (effectiveOpacity < 1) coverage = (int)(coverage * effectiveOpacity + .5f);
                        }
                        if (coverage <= 0) continue;

                        int tileX = x >> 6;
                        if (tileX != previousTile)
                        {
                            var key = (tileX, y >> 6);
                            if (!tiles.TryGetValue(key, out tile)) tiles.Add(key, tile = new Tile());
                            previousTile = tileX;
                        }
                        int i = (y & 63) * 64 + (x & 63), col = x - x0;
                        if (flowPass)
                        {
                            tile.Flow ??= new byte[4096];
                            int currentFlow = tile.Flow[i];
                            int deposited = currentFlow + (int)((255 - currentFlow) * coverage * flow / 255 + .5f);
                            if (deposited == currentFlow) continue;
                            tile.Flow[i] = (byte)deposited;
                            coverage = (int)(deposited * effectiveOpacity * presetOpacity + .5f);
                            if (coverage == 0) continue;
                        }
                        int fill = 0;
                        bool fillChanged = false;
                        if (outlinePass)
                        {
                            tile.Fill ??= new byte[4096];
                            float inner = pixelReach * (1 - advanced.Outline);
                            fill = aa ? (int)(coverage * Math.Clamp((inner - MathF.Sqrt(d)) / pixelFade, 0, 1) + .5f)
                                : d < inner * inner ? coverage : 0;
                            if (fill > tile.Fill[i]) { tile.Fill[i] = (byte)fill; fillChanged = true; }
                        }

                        // Legacy opacity is the maximum dab coverage. Flow, when explicitly
                        // enabled by the preset, builds paint density underneath that opacity cap.
                        int[] componentPixels = null;
                        if (layered)
                        {
                            tile.Components ??= new int[passes.Length + 1][];
                            componentPixels = tile.Components[component] ??= new int[4096];
                        }
                        int previousCoverage = layered ? componentPixels[i] >>> 24 : tile.Coverage[i];
                        if (coverage <= previousCoverage && !fillChanged) continue;
                        if (tile.Coverage[i] == 0) tile.Original[i] = row[col];
                        int original = tile.Original[i];
                        if (recolor != null && ((original >>> 24) == 0 ||
                            !RecolorMatches(original, secondaryColor, recolorTolerance))) continue;
                        coverage = Math.Max(coverage, previousCoverage);
                        tile.Coverage[i] = (byte)Math.Max(coverage, tile.Coverage[i]);

                        int source = recolorPattern == null ? stampColor : recolorPattern[(y & 7) * 8 + (x & 7)];
                        if (outlinePass)
                        {
                            int outside = advanced.SwapOutlineColors ? color : secondaryColor;
                            int inside = advanced.SwapOutlineColors ? secondaryColor : color;
                            source = Px.Lerp(outside, inside, Math.Min(255, tile.Fill[i] * 255 / coverage));
                        }
                        if (basePass && preset.DualColor) source = Px.Lerp(source, secondaryColor, (int)(noise * 170));
                        if (basePass && preset.WetMix > 0 && (original >>> 24) > 0)
                        {
                            int mixing = (int)(preset.WetMix * (original >>> 24));
                            source = (source & unchecked((int)0xFF000000)) | (Px.Lerp(source, original, mixing) & 0xFFFFFF);
                        }
                        // WinForms Recolor lerps RGB from the original matched pixel and
                        // preserves its alpha; brush blend/overwrite does not affect this mode.
                        int result;
                        if (layered)
                        {
                            componentPixels[i] = (source & 0xFFFFFF) | (coverage << 24);
                            int painted = ComposeBrushPasses(tile.Components, i);
                            float alphaScale = strokeOpacity * preset.Opacity *
                                (automation == null ? 1f : (color >>> 24) / 255f);
                            int alpha = (int)((painted >>> 24) * alphaScale + .5f);
                            result = Px.Over(original, (painted & 0xFFFFFF) | (alpha << 24));
                        }
                        else
                        {
                            result = recolor == null ? Px.Over(original, (source & 0xFFFFFF) | (coverage << 24))
                                : Px.Lerp(original, (original & unchecked((int)0xFF000000)) | (source & 0xFFFFFF), coverage);
                            if (automation?.Erase == true)
                                result = (original & 0xFFFFFF) | (((original >>> 24) * (255 - coverage) / 255) << 24);
                            else if (automation != null)
                                result = Px.Over(original, (source & 0xFFFFFF) | (((source >>> 24) * coverage / 255) << 24));
                        }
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

        private int ComposeBrushPasses(int[][] components, int index)
        {
            int result = components[0] == null ? 0 : components[0][index];
            int baseAlpha = result >>> 24;
            for (int i = 0; i < passes.Length; i++)
            {
                var pixels = components[i + 1];
                if (pixels == null || (pixels[index] >>> 24) == 0) continue;
                var pass = passes[i];
                if (pass.ClipToBase && baseAlpha == 0) continue;
                var mode = pass.Blend switch
                {
                    BrushPassBlend.Multiply => BlendMode.Multiply,
                    BrushPassBlend.Screen => BlendMode.Screen,
                    _ => BlendMode.Normal,
                };
                if (pass.ClipToBase)
                {
                    int existingAlpha = result & unchecked((int)0xFF000000);
                    int mixed = LayerBlending.Composite(result | unchecked((int)0xFF000000), pixels[index],
                        baseAlpha / 255f, mode);
                    result = (mixed & 0xFFFFFF) | existingAlpha;
                }
                else result = LayerBlending.Composite(result, pixels[index], 1, mode);
            }
            return result;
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

        private static int SampleMaterial(BrushMaterial material, float x, float y, bool interpolated)
        {
            if (!interpolated) return Pixel((int)x, (int)y);
            x -= .5f; y -= .5f;
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            float u = x - ix, v = y - iy;
            float alpha = 0, red = 0, green = 0, blue = 0;
            Mix(ix, iy, (1 - u) * (1 - v)); Mix(ix + 1, iy, u * (1 - v));
            Mix(ix, iy + 1, (1 - u) * v); Mix(ix + 1, iy + 1, u * v);
            if (alpha <= .5f) return 0;
            return ((int)(alpha + .5f) << 24) | ((int)(red / alpha + .5f) << 16)
                | ((int)(green / alpha + .5f) << 8) | (int)(blue / alpha + .5f);

            void Mix(int sx, int sy, float weight)
            {
                int value = Pixel(sx, sy);
                float a = (value >>> 24) * weight;
                alpha += a; red += ((value >> 16) & 255) * a;
                green += ((value >> 8) & 255) * a; blue += (value & 255) * a;
            }

            int Pixel(int sx, int sy)
            {
                if ((uint)sx >= (uint)material.Width || (uint)sy >= (uint)material.Height) return 0;
                int i = (sy * material.Width + sx) * 4;
                return (material.Rgba[i + 3] << 24) | (material.Rgba[i] << 16) |
                    (material.Rgba[i + 1] << 8) | material.Rgba[i + 2];
            }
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
                    Math.Clamp(preset.DefaultSize, 4, 19), preset.DefaultHardness < 0 ? 75 : preset.DefaultHardness, 1, true,
                    pressure: preset.Advanced == null ? default : PenPressureSettings.Default, usePresetPressure: preset.Advanced != null);
                for (int x = 10; x < 175; x += 2)
                {
                    float response = preset.Advanced == null ? 1f : .25f + .75f * MathF.Sin((x - 10) * MathF.PI / 170);
                    raster.Add(new SD.PointF(x, 12 + 3 * (float)Math.Sin(x / 21d)), response, 1 - response);
                }
                raster.Finish();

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
