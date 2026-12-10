// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Imaging = System.Drawing.Imaging;
using SD2D = System.Drawing.Drawing2D;
using SD = System.Drawing;

namespace PaintClone
{
    /// <summary>Portable port of BrushStroke: stamps one preset stroke into a layer bitmap.</summary>
    internal sealed partial class BrushPresetRaster
    {
        private sealed class Tile
        {
            public readonly byte[] Coverage = new byte[4096];
            public readonly int[] Original = new int[4096];
            public byte[] Flow, Fill;
            public int[][] Components;
        }

        // Store only accepted dab centers; check nearby cells using the largest
        // accepted radius. A conservative circle also covers rotated image tips
        // and non-clipped overlay offsets, so no two accepted dabs can touch.
        private sealed class StippleIndex
        {
            private const int MaxDabs = 100_000;
            private readonly float cellSize, minimumGap;
            private readonly Dictionary<(int, int), List<(SD.PointF Center, float Radius)>> cells = new();
            private float maxRadius;
            private int count;

            internal StippleIndex(float brushRadius)
            {
                cellSize = Math.Max(1, brushRadius * 2);
                // Merely tangent footprints can occupy adjacent raster columns and
                // read as a continuous line. Reserve a visible image-space gap.
                minimumGap = Math.Clamp(brushRadius * .1f, 1, 3);
            }

            internal void Clear()
            {
                cells.Clear();
                maxRadius = 0;
                count = 0;
            }

            internal bool TryAdd(SD.PointF center, float radius)
            {
                if (count >= MaxDabs) return false;
                float reach = radius + maxRadius + minimumGap;
                int left = Cell(center.X - reach), top = Cell(center.Y - reach);
                int right = Cell(center.X + reach), bottom = Cell(center.Y + reach);
                for (int y = top; y <= bottom; y++)
                    for (int x = left; x <= right; x++)
                        if (cells.TryGetValue((x, y), out var existing))
                            foreach (var dot in existing)
                            {
                                float dx = dot.Center.X - center.X, dy = dot.Center.Y - center.Y;
                                float separation = radius + dot.Radius + minimumGap;
                                if (dx * dx + dy * dy <= separation * separation) return false;
                            }
                var key = (Cell(center.X), Cell(center.Y));
                if (!cells.TryGetValue(key, out var bin)) cells.Add(key, bin = new());
                bin.Add((center, radius));
                maxRadius = Math.Max(maxRadius, radius);
                count++;
                return true;
            }

            private int Cell(float coordinate) => (int)MathF.Floor(coordinate / cellSize);
        }

        internal sealed record RecolorOptions(int TolerancePercent, byte[] Selection, bool PixelClipping,
            int SpacingPercent = 1, SD2D.HatchStyle? Hatch = null, Action<SD.Rectangle> Touch = null);

        internal sealed record AutomationOptions(int SpacingPercent, byte[] Selection, bool Erase, bool AlphaLock);

        private static readonly ConditionalWeakTable<BrushPreset, byte[]> grainTiles = new();

        private readonly SD.Bitmap bitmap;
        private readonly BrushPreset preset;
        private readonly BrushAdvancedSettings advanced;
        private readonly BrushProceduralProgram scriptProgram;
        private readonly BrushPass[] passes;
        private readonly PassRaster[] passRasters;
        private readonly bool speedEnabled, usesFlow, usesOutline, usesRawPressure;
        private readonly BrushInputCurves curves;
        private readonly BrushMaterial[] renderMaterials;
        private readonly float flow, minimumWidth, minimumOpacity;
        private List<StrokeReplaySample> taperSamples;
        private float replayEnd = -1;
        private float lastSpeed;
        private int materialCursor;
        private const int MaxTaperSamples = 4096, MaxTaperTiles = 2048;
        private readonly Dictionary<(int, int), Tile> tiles = new();
        private readonly float radius, hardness, spacing, strokeOpacity;
        private readonly bool aa;
        private readonly int color, secondaryColor;
        private readonly RecolorOptions recolor;
        private readonly Action<SD.Rectangle> touch;
        private readonly PenPressureSettings pressure;
        private readonly AutomationOptions automation;
        private readonly int recolorTolerance;
        private readonly int[] recolorPattern;
        private readonly byte[] grainTile;
        private Random random;
        private Random hueRandom;
        private readonly StippleIndex stipple;
        private readonly BrushPaperTexture paper;
        private readonly BrushMaterial ribbonMaterial;
        private readonly BrushRibbonTape ribbonTape;
        private readonly BrushTipDirection tipDirection;
        private double ribbonArc;
        private int paperOffsetX, paperOffsetY;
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
            bool usePresetPressure = false, bool allowEndTaper = true, byte[] pigmentSelection = null,
            Action<SD.Rectangle> touch = null)
        {
            bitmap = target ?? throw new ArgumentNullException(nameof(target));
            this.recolor = recolor;
            this.touch = touch ?? recolor?.Touch;
            this.automation = automation;
            preset = recolor != null ? BrushPreset.Builtins[0] : preset;
            this.preset = preset ?? throw new ArgumentNullException(nameof(preset));
            advanced = preset.Advanced?.Normalize();
            scriptProgram = BrushProceduralProgram.For(preset);
            curves = advanced?.InputCurves;
            usesRawPressure = usePresetPressure && curves?.HasPressure == true;
            renderMaterials = preset.Materials;
            if (renderMaterials?.Any(material => material.VectorTip != null) == true)
            {
                int tipSize = (int)Math.Clamp(Math.Ceiling(diameter * 2), BrushMaterial.MaxSize, 512);
                renderMaterials = renderMaterials.Select(material => SvgBrushTipImport.RenderForStroke(material, tipSize)).ToArray();
            }
            if (recolor == null && automation?.Erase != true)
            {
                passes = advanced?.Passes;
                if (advanced?.PaperTexture is { Strength: > 0 } texture) paper = texture;
                if (advanced?.RepeatRibbon == true && renderMaterials is { Length: > 0 } materials)
                {
                    ribbonMaterial = materials[0];
                    if (advanced.RibbonMode != BrushRibbonMode.FirstTip || advanced.RibbonHue != 0 || advanced.RibbonHueVariation != 0)
                        ribbonTape = new BrushRibbonTape(materials, advanced.RibbonMode, preset.MaterialOrder,
                            Math.Max(.5, diameter), advanced.RibbonRepeatScale, preset.Seed, advanced.RibbonHue, advanced.RibbonHueVariation);
                }
                passRasters = PreparePassRasters(passes, diameter, ribbonMaterial == null && advanced?.NonOverlappingStipple == true);
                if (ribbonMaterial == null && advanced?.WetPigment is { } wet)
                {
                    wetPigment = new WetPigmentState(wet);
                    this.pigmentSelection = pigmentSelection ?? automation?.Selection;
                }
            }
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
            speedEnabled = advanced != null && (advanced.SpeedWidth != 0 || advanced.SpeedSpacing != 0 || advanced.SpeedOpacity != 0 || curves?.HasSpeed == true);
            if (allowEndTaper && advanced is { EndTaper: > 0 })
                taperSamples = new List<StrokeReplaySample>();
            this.width = Math.Min(width, target.Width);
            this.height = Math.Min(height, target.Height);
            radius = Math.Max(.25f, (float)diameter / 2);
            // Smooth the orientation of aligned image tips only. Pixel Pencil, ordinary
            // round brushes, fixed-angle tips and procedural/oriented ribbons keep their paths.
            if (preset.FollowStroke && (preset.Tip != null || renderMaterials is { Length: > 0 }) &&
                scriptProgram == null && ribbonMaterial == null && preset.Scatter == 0 && preset.RotationJitter == 0)
                tipDirection = new BrushTipDirection(radius * 2);
            hardness = (float)hardnessPercent / 100f;
            spacing = Math.Max(RequiresPresetDabs ? Math.Max(.7f, radius * .11f) : .1f,
                (float)diameter * (recolor?.SpacingPercent ?? automation?.SpacingPercent ?? Math.Max(1, preset.DefaultSpacing)) / 100f);
            strokeOpacity = Math.Clamp((float)opacity, 0, 1);
            aa = antialias;
            color = primary.ToArgb();
            secondaryColor = secondary.ToArgb();
            if (preset.Grain > 0 || preset.DualColor) grainTile = grainTiles.GetValue(preset, MakeGrain);
            random = new Random(preset.Seed);
            if (advanced is { HueJitter: > 0 }) hueRandom = CreateHueRandom();
            if (advanced is { NonOverlappingStipple: true }) stipple = new StippleIndex(radius);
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

        internal bool UsesSpeed => speedEnabled || scriptProgram != null;

        internal void Add(SD.PointF point, float rawPressure = 1f, float speed = 0)
        {
            if (passRasters == null) { AddBase(point, rawPressure, speed); return; }
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) return;
            bool first = !started;
            if (first) BeginBrushPasses(point);
            var previous = last;
            float priorDistance = traveled;
            AddBase(point, rawPressure, speed);
            ScheduleBrushPasses(point, previous, priorDistance, first, MapInputPressure(rawPressure),
                float.IsFinite(speed) ? Math.Clamp(speed, 0, 1) : 0);
        }

        private void AddBase(SD.PointF point, float rawPressure, float speed)
        {
            if ((ribbonMaterial != null || scriptProgram != null) && (!float.IsFinite(point.X) || !float.IsFinite(point.Y))) return;
            if (!started && paper is { RandomOffset: true })
            {
                // Separate from geometry and hue streams. Same first point and preset
                // produce the same shift after re-opening or replaying the stroke.
                int x = float.IsFinite(point.X) ? (int)(point.X * 8) : 0;
                int y = float.IsFinite(point.Y) ? (int)(point.Y * 8) : 0;
                uint hash = unchecked((uint)(preset.Seed ^ (x * 73856093) ^ (y * 19349663)));
                hash ^= hash >> 16; hash *= 0x7FEB352Du; hash ^= hash >> 15; hash *= 0x846CA68Bu; hash ^= hash >> 16;
                paperOffsetX = (int)(hash & 65535u) % paper.Tile.Width;
                paperOffsetY = (int)(hash >> 16) % paper.Tile.Height;
            }
            if (taperSamples != null)
            {
                RecordStrokeSample(new StrokeReplaySample(point, rawPressure, speed));
            }
            if (ribbonMaterial != null)
            {
                AddRibbonSample(point, MapInputPressure(rawPressure),
                    float.IsFinite(speed) ? Math.Clamp(speed, 0f, 1f) : 0);
                return;
            }
            if (started && tipDirection != null) tipDirection.BeginSegment(last, point, traveled);
            if (pressure.Enabled || usesRawPressure || UsesSpeed || replayEnd >= 0)
            {
                AddDynamicSample(point, MapInputPressure(rawPressure),
                    float.IsFinite(speed) ? Math.Clamp(speed, 0f, 1f) : 0);
                return;
            }
            float dx = point.X - last.X, dy = point.Y - last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            // Near-adjacent tips are rasterized as one swept footprint so large brushes stay fast.
            if (!started)
                Stamp(point, 0, 0);
            else if (!RequiresPresetDabs && spacing <= Math.Max(0.8f, radius * 0.04f))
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
            if (hueRandom != null) hueRandom = CreateHueRandom();
            stipple?.Clear();
            wetPigment?.Reset();
            tipDirection?.Reset();
            materialCursor = 0;
            replayEnd = traveled;
            started = false; last = default; traveled = 0; remaining = 0; ribbonArc = 0;
            lastPressure = 1; lastSpeed = 0;
            try
            {
                foreach (var sample in samples)
                {
                    if (sample.DwellMilliseconds > 0) ApplyInkDwell(sample.DwellMilliseconds);
                    else Add(sample.Point, sample.Pressure, sample.Speed);
                }
            }
            finally { replayEnd = -1; }
        }

        private void AddRibbonSample(SD.PointF point, float sample, float speed)
        {
            float dx = point.X - last.X, dy = point.Y - last.Y;
            double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
            // Stretch a repeat over the first material's natural aspect ratio at
            // the nominal brush width. Pressure changes width without shifting phase.
            double repeat = Math.Max(.25, 2 * radius * ribbonMaterial.Width / ribbonMaterial.Height * advanced.RibbonRepeatScale);
            // Bound the scanned rectangle of long diagonal input samples. Cap huge
            // input leaps; valid drags across supported canvases fit under this cap.
            if (started && length is > .001 and <= 262144)
            {
                int parts = (int)Math.Ceiling(length / 64);
                float tangentX = (float)(dx / length), tangentY = (float)(dy / length);
                for (int i = 0; i < parts; i++)
                {
                    float t0 = (float)i / parts, t1 = (float)(i + 1) / parts;
                    double arc0 = length * i / parts, arc1 = length * (i + 1) / parts;
                    var a = new SD.PointF(last.X + t0 * dx, last.Y + t0 * dy);
                    var b = new SD.PointF(last.X + t1 * dx, last.Y + t1 * dy);
                    float v0 = lastSpeed + (speed - lastSpeed) * t0, v1 = lastSpeed + (speed - lastSpeed) * t1;
                    float p0 = lastPressure + (sample - lastPressure) * t0, p1 = lastPressure + (sample - lastPressure) * t1;
                    float d0 = traveled + (float)arc0, d1 = traveled + (float)arc1;
                    var s0 = ScriptAt(d0, p0, v0);
                    var s1 = ScriptAt(d1, p1, v1);
                    Paint(a, b, RadiusAt(d0) * SizeAt(p0, v0) * s0.Size, 0,
                        RadiusAt(d1) * SizeAt(p1, v1) * s1.Size, OpacityAt(p0, v0) * s0.Opacity, OpacityAt(p1, v1) * s1.Opacity,
                        ribbonMaterial, ribbonSection: new BrushRibbonSection(ribbonArc + arc0, repeat, tangentX, tangentY, ribbonTape));
                }
                ribbonArc += length;
                traveled += (float)length;
            }
            last = point; lastPressure = sample; lastSpeed = speed; started = true;
        }

        // Interpolate coalesced samples; use the original legacy path whenever no
        // dynamic input or finishing pass changes it.
        private void AddDynamicSample(SD.PointF point, float sample, float speed)
        {
            float dx = point.X - last.X, dy = point.Y - last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            bool sweep = !RequiresPresetDabs && spacing <= Math.Max(.8f, radius * .04f) &&
                (!speedEnabled || advanced.SpeedSpacing == 0) && !usesRawPressure && curves?.HasSpeed != true && scriptProgram == null;
            if (!started)
            {
                Stamp(point, 0, 0, sample, speed);
                remaining = SpacingAt(sample, speed, 0);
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
                    d += SpacingAt(p, v, traveled + d);
                }
                remaining = d - distance;
            }
            else if ((sample != lastPressure || speed != lastSpeed) && StationaryMarkGrows(sample, speed))
            {
                Stamp(point, 0, traveled, sample, speed);
            }
            if (started) traveled += distance;
            last = point; lastPressure = sample; lastSpeed = speed; started = true;
        }

        // A response curve (or a script) can turn lighter pressure into a wider or
        // more opaque mark. Repeated identical samples must not accumulate flow.
        private bool StationaryMarkGrows(float sample, float speed)
        {
            var before = ScriptAt(traveled, lastPressure, lastSpeed);
            var after = ScriptAt(traveled, sample, speed);
            return SizeAt(sample, speed) * after.Size > SizeAt(lastPressure, lastSpeed) * before.Size ||
                OpacityAt(sample, speed) * after.Opacity > OpacityAt(lastPressure, lastSpeed) * before.Opacity;
        }

        private bool KeepRawPressure => usesRawPressure || scriptProgram != null;

        private float MapInputPressure(float value) => KeepRawPressure
            ? (float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1f) : pressure.Enabled ? pressure.Map(value) : 1f;

        private float PressureFactor(BrushResponseCurve curve, float value, bool enabled, float floor)
        {
            if (usesRawPressure && curve != null) return floor + (1 - floor) * curve.Evaluate(value);
            return enabled ? floor + (1 - floor) * (KeepRawPressure ? pressure.Map(value) : value) : 1f;
        }

        private float SizeAt(float value, float speed) =>
            PressureFactor(curves?.PressureSize, value, pressure.Size, minimumWidth)
                * (speedEnabled ? SpeedScale(advanced.SpeedWidth, speed, curves?.SpeedSize) : 1);

        private float OpacityAt(float value, float speed) => Math.Min(1,
            PressureFactor(curves?.PressureOpacity, value, pressure.Opacity, minimumOpacity)
            * (speedEnabled ? SpeedScale(advanced.SpeedOpacity, speed, curves?.SpeedOpacity) : 1));

        private BrushProceduralProgram.Outputs ScriptAt(float distance, float sample, float speed) =>
            scriptProgram?.Evaluate(sample, speed, distance / (radius * 2), preset.Seed) ?? BrushProceduralProgram.Outputs.Identity;

        private float SpacingAt(float value, float speed, float distance)
        {
            var script = ScriptAt(distance, value, speed);
            return Math.Max((scriptProgram != null || RequiresPresetDabs) ? .7f : .1f,
                spacing * SizeAt(value, speed) * (speedEnabled ? SpeedScale(advanced.SpeedSpacing, speed, curves?.SpeedSpacing) : 1)
                * (usesRawPressure && curves.PressureSpacing != null ? Math.Max(.1f, curves.PressureSpacing.Evaluate(value)) : 1)
                * script.Size * script.Spacing);
        }

        private static float SpeedScale(float influence, float speed, BrushResponseCurve curve) =>
            Math.Max(.1f, curve != null ? curve.Evaluate(speed) : 1 + influence * speed);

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
            var script = ScriptAt(distance, sample, speed);
            float size = SizeAt(sample, speed) * script.Size;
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
            if (preset.FollowStroke) rotation += tipDirection?.At(distance, heading) ?? heading;
            rotation += script.Angle * MathF.PI / 180;
            BrushMaterial material = null;
            if (renderMaterials is { Length: > 0 } materials)
                material = materials[preset.MaterialOrder == BrushMaterialOrder.SeededRandom
                    ? random.Next(materials.Length) : materialCursor % materials.Length];
            float localRadius = RadiusAt(distance) * size * particleScale;
            float opacity = OpacityAt(sample, speed) * script.Opacity;
            if (stipple != null)
            {
                float paintReach = Math.Max(.25f, localRadius) * (preset.Tip != null || material != null ? 1.42f : 1)
                    + (aa ? .5f : 0);
                if (passes != null)
                    foreach (var pass in passes)
                        if (!pass.ClipToBase && pass.Opacity > 0)
                            paintReach = Math.Max(paintReach, radius * 2 * MathF.Sqrt(pass.OffsetX * pass.OffsetX +
                                pass.OffsetY * pass.OffsetY) + Math.Max(.25f, localRadius * pass.Width) *
                                (pass.Tip == null ? 1 : 1.42f) + (aa ? .5f : 0));
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(paintReach) ||
                    p.X + paintReach <= 0 || p.Y + paintReach <= 0 || p.X - paintReach >= width || p.Y - paintReach >= height ||
                    opacity <= 0 || strokeOpacity <= 0 || preset.Opacity <= 0 || flow <= 0 || !stipple.TryAdd(p, paintReach))
                    return;
            }
            if (material != null && preset.MaterialOrder != BrushMaterialOrder.SeededRandom) materialCursor++;
            float hueShift = hueRandom == null ? 0 : (hueRandom.NextSingle() * 2 - 1) * advanced.HueJitter;
            Paint(p, p, localRadius, rotation, opacityA: opacity, opacityB: opacity, material: material, hueShift: hueShift + script.Hue);
        }

        private Random CreateHueRandom() => new Random(unchecked(preset.Seed ^ (int)0xB19E353Du));

        private void Paint(SD.PointF a, SD.PointF b, float localRadius, float angle,
            float endRadius = -1, float opacityA = 1, float opacityB = 1, BrushMaterial material = null, float hueShift = 0,
            BrushRibbonSection? ribbonSection = null)
        {
            PaintComponent(a, b, localRadius, angle, endRadius, opacityA, opacityB, material, 0, hueShift, ribbonSection);
            if (passes == null) return;
            for (int i = 0; i < passes.Length; i++)
            {
                if (passRasters[i].Independent) continue;
                float heading = passes[i].FollowStroke && (a.X != b.X || a.Y != b.Y) ? MathF.Atan2(b.Y - a.Y, b.X - a.X) :
                    passes[i].FollowStroke && started ? MathF.Atan2(b.Y - last.Y, b.X - last.X) : 0;
                PaintBrushPass(i, a, b, localRadius, endRadius, opacityA, opacityB, heading, hueShift);
            }
        }

        private unsafe void PaintComponent(SD.PointF a, SD.PointF b, float localRadius, float angle,
            float endRadius, float opacityA, float opacityB, BrushMaterial material, int component, float hueShift,
            BrushRibbonSection? ribbonSection = null)
        {
            if (width <= 0 || height <= 0) return;
            bool variableRadius = endRadius >= 0 && localRadius != endRadius;
            bool basePass = component == 0, layered = passes != null;
            bool flowPass = basePass && usesFlow && ribbonSection == null, outlinePass = basePass && usesOutline;
            bool bitmapTip = ribbonSection == null && (material != null || basePass && preset.Tip != null);
            var passRaster = basePass ? null : passRasters[component - 1];
            var componentPaper = passRaster?.Spec.UseOwnTexture == true ? passRaster.Texture : paper;
            bool privateTexture = passRaster?.Spec.UseOwnTexture == true;
            int offsetX = privateTexture ? passRaster.PaperX : paperOffsetX, offsetY = privateTexture ? passRaster.PaperY : paperOffsetY;
            float overallOpacity = layered ? 1 : strokeOpacity;
            float presetOpacity = layered ? 1 : preset.Opacity;
            bool uniformPigment = material == null && (!basePass || !preset.DualColor && !outlinePass) && recolorPattern == null;
            int defaultPigment = !basePass && passes[component - 1].Secondary ? secondaryColor : color;
            if (uniformPigment && hueShift != 0) defaultPigment = RotateHue(defaultPigment, hueShift);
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
                // The source is read before this dab writes anything. Only the base
                // stamp has a reservoir; overlay passes don't become pickup inputs.
                var wet = basePass ? wetPigment : null;
                if (wet != null && strokeOpacity > 0 && preset.Opacity > 0 && flow > 0)
                    SampleWetPigment(wet, data, region, a, Math.Max(.25f, localRadius));
                float wetOpacity = wet?.DepositedOpacity ?? 1;
                if (wetOpacity <= 0) return;
                for (int y = y0; y < y1; y++)
                {
                    int paperRow = componentPaper == null ? 0 : ((int)(y / componentPaper.Scale) + offsetY) % componentPaper.Tile.Height * componentPaper.Tile.Width;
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
                        int coverage, stampColor = defaultPigment;
                        float pixelHueShift = hueShift;
                        if (ribbonSection is { } ribbon)
                        {
                            float pixelRadius = Math.Max(.25f, variableRadius ? localRadius + (endRadius - localRadius) * t : localRadius);
                            BrushMaterial tip = material;
                            float nx, ny;
                            if (ribbon.Tape != null)
                            {
                                if (!ribbon.TrySampleTape(px, py, pixelRadius, out tip, out nx, out ny, out float ribbonHue)) continue;
                                pixelHueShift += ribbonHue;
                            }
                            else
                            {
                                (nx, ny) = ribbon.SampleAt(px, py, pixelRadius, material.Width, material.Height);
                                if (ny < 0 || ny >= material.Height) continue;
                            }
                            int tint = SampleMaterial(tip, nx, ny, aa, wrapX: ribbon.Tape == null, clampX: ribbon.Tape != null);
                            coverage = tint >>> 24;
                            if (aa) coverage = (int)(coverage * Math.Clamp(pixelReach - MathF.Sqrt(d), 0, 1) + .5f);
                            // Material alpha is already represented by coverage. Keep
                            // the selected pigment alpha for the automation branch.
                            if (!tip.Tint) stampColor = (tint & 0xFFFFFF) | (color & unchecked((int)0xFF000000));
                        }
                        else if (material != null)
                        {
                            float nx = (.5f + (u * cs + v * sn) * inverseDiameter) * material.Width;
                            float ny = (.5f + (-u * sn + v * cs) * inverseDiameter) * material.Height;
                            if (nx < 0 || ny < 0 || nx >= material.Width || ny >= material.Height) continue;
                            int tint = SampleMaterial(material, nx, ny, aa);
                            coverage = tint >>> 24;
                            // The tip supplies RGB and coverage, not the foreground's opacity.
                            if (!material.Tint) stampColor = (tint & 0xFFFFFF) | (color & unchecked((int)0xFF000000));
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
                        int paperTexel = componentPaper == null ? 0 : (paperRow + ((int)(x / componentPaper.Scale) + offsetX) % componentPaper.Tile.Width) * 4;
                        if (componentPaper is { Blend: BrushTextureBlend.Mask })
                            coverage = ApplyPaperDepth(coverage, componentPaper, paperTexel);
                        if (recolor != null || automation != null) coverage = (coverage * selection + 127) / 255;
                        float effectiveOpacity = opacityA == 1 && opacityB == 1 ? overallOpacity :
                            overallOpacity * (opacityA + (opacityB - opacityA) * t);
                        effectiveOpacity *= wetOpacity;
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
                        if (!uniformPigment && pixelHueShift != 0) source = RotateHue(source, pixelHueShift);
                        if (wet != null) source = wet.MixWith(source);
                        if (basePass && preset.WetMix > 0 && (original >>> 24) > 0)
                        {
                            int mixing = (int)(preset.WetMix * (original >>> 24));
                            source = (source & unchecked((int)0xFF000000)) | (Px.Lerp(source, original, mixing) & 0xFFFFFF);
                        }
                        // WinForms Recolor lerps RGB from the original matched pixel and
                        // preserves its alpha; brush blend/overwrite does not affect this mode.
                        if (componentPaper != null && componentPaper.Blend != BrushTextureBlend.Mask)
                            source = ApplyPaperColor(source, componentPaper, paperTexel);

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
                touch?.Invoke(region);
            }
        }

        private int ComposeBrushPasses(int[][] components, int index)
        {
            int result = components[0] == null ? 0 : components[0][index];
            int baseAlpha = result >>> 24;
            for (int i = 0; i < passes.Length; i++)
            {
                var pixels = components[i + 1];
                var pass = passes[i];
                int coverage = pixels == null ? 0 : pixels[index] >>> 24;
                if (pass.Mask != BrushPassMask.Paint)
                {
                    // Mask only the already-composited components of this stroke, never existing canvas paint.
                    int retained = pass.Mask == BrushPassMask.KeepOverlap
                        ? Math.Min(255, 255 - (int)(pass.Opacity * 255 + .5f) + coverage)
                        : 255 - coverage;
                    int alpha = ((result >>> 24) * retained + 127) / 255;
                    result = alpha == 0 ? 0 : (result & 0xFFFFFF) | (alpha << 24);
                    continue;
                }
                if (coverage == 0 || passes[i].ClipToBase && baseAlpha == 0) continue;
                var mode = pass.Blend switch
                {
                    BrushPassBlend.Multiply => BlendMode.Multiply,
                    BrushPassBlend.Screen => BlendMode.Screen,
                    BrushPassBlend.Overlay => BlendMode.Overlay,
                    BrushPassBlend.Darken => BlendMode.Darken,
                    BrushPassBlend.Lighten => BlendMode.Lighten,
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

        private static int ApplyPaperDepth(int coverage, BrushPaperTexture paper, int index)
        {
            var texel = paper.Tile.Rgba;
            float weight = paper.Strength * (texel[index + 3] / 255f);
            float light = (texel[index] * .2126f + texel[index + 1] * .7152f + texel[index + 2] * .0722f) / 255f;
            float depth = paper.MinimumDepth + (1 - paper.MinimumDepth) * light;
            return Math.Clamp((int)(coverage * (1 - weight * (1 - depth)) + .5f), 0, 255);
        }

        private static int ApplyPaperColor(int pigment, BrushPaperTexture paper, int index)
        {
            var texel = paper.Tile.Rgba;
            float weight = paper.Strength * (texel[index + 3] / 255f);
            return (pigment & unchecked((int)0xFF000000)) |
                (Mix((pigment >> 16) & 255, texel[index]) << 16) |
                (Mix((pigment >> 8) & 255, texel[index + 1]) << 8) | Mix(pigment & 255, texel[index + 2]);

            int Mix(int original, int surface)
            {
                float composite = paper.Blend switch
                {
                    BrushTextureBlend.Multiply => original * surface / 255f,
                    BrushTextureBlend.Overlay when original < 128 => 2 * original * surface / 255f,
                    BrushTextureBlend.Overlay => 255 - 2 * (255 - original) * (255 - surface) / 255f,
                    _ => original,
                };
                return Math.Clamp((int)(original + (composite - original) * weight + .5f), 0, 255);
            }
        }

        // Hue-only HSV rotation performed on pigment, before wet mixing with
        // the canvas. The input alpha, maximum channel, and saturation stay fixed.
        internal static int RotateHue(int argb, float degrees)
        {
            int red = (argb >> 16) & 255, green = (argb >> 8) & 255, blue = argb & 255;
            int high = Math.Max(red, Math.Max(green, blue)), low = Math.Min(red, Math.Min(green, blue));
            float chroma = high - low;
            if (chroma == 0 || degrees == 0 || !float.IsFinite(degrees)) return argb;
            float hue = (high == red ? (green - blue) / chroma :
                high == green ? 2 + (blue - red) / chroma : 4 + (red - green) / chroma) + degrees / 60f;
            hue %= 6;
            if (hue < 0) hue += 6;
            int sector = Math.Clamp((int)hue, 0, 5);
            int middle = Math.Clamp(low + (int)(chroma * (1 - MathF.Abs(hue % 2 - 1)) + .5f), low, high);
            var rgb = sector switch
            {
                0 => (high, middle, low), 1 => (middle, high, low), 2 => (low, high, middle),
                3 => (low, middle, high), 4 => (middle, low, high), _ => (high, low, middle),
            };
            return (argb & unchecked((int)0xFF000000)) | (rgb.Item1 << 16) | (rgb.Item2 << 8) | rgb.Item3;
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

        private static int SampleMaterial(BrushMaterial material, float x, float y, bool interpolated, bool wrapX = false, bool clampX = false)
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
                if (wrapX) sx = (sx % material.Width + material.Width) % material.Width;
                else if (clampX) sx = Math.Clamp(sx, 0, material.Width - 1);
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
