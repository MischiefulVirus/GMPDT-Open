using System;
using System.Buffers.Binary;
using System.Linq;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace PaintClone
{
    /// <summary>Opt-in dynamics. Null pressure choices inherit the user's pen settings.</summary>
    public sealed record BrushAdvancedSettings(bool? PressureSize = null, bool? PressureOpacity = null,
        float? PressureCurve = null, float MinimumWidth = .05f, float MinimumOpacity = 0f, float Flow = 1f,
        float EndTaper = 0f, float EndTaperLength = 2.5f, float SpeedWidth = 0f, float SpeedOpacity = 0f,
        float SpeedSpacing = 0f, float ScatterSize = 1f, float ScatterSizeJitter = 0f,
        float Outline = 0f, bool SwapOutlineColors = false, BrushPass[] Passes = null,
        bool NonOverlappingStipple = false, float HueJitter = 0f, BrushPaperTexture PaperTexture = null,
        bool RepeatRibbon = false, float RibbonRepeatScale = 1f, BrushInputCurves InputCurves = null)
    {
        public BrushWetPigment WetPigment { get; init; }
        public BrushInkPool InkPool { get; init; }

        public BrushRibbonMode RibbonMode { get; init; }
        public float RibbonHue { get; init; }
        public float RibbonHueVariation { get; init; }

        internal BrushAdvancedSettings Normalize() => this with
        {
            PressureCurve = PressureCurve is float curve ? Limit(curve, .25f, 4, 1) : null,
            MinimumWidth = Limit(MinimumWidth, .01f, 1, .05f),
            MinimumOpacity = Limit(MinimumOpacity, 0, 1, 0),
            Flow = Limit(Flow, 0, 1, 1),
            EndTaper = Limit(EndTaper, 0, 1, 0),
            EndTaperLength = Limit(EndTaperLength, .25f, 12, 2.5f),
            SpeedWidth = Limit(SpeedWidth, -1, 1, 0), SpeedOpacity = Limit(SpeedOpacity, -1, 1, 0),
            SpeedSpacing = Limit(SpeedSpacing, -1, 1, 0), ScatterSize = Limit(ScatterSize, .1f, 2f, 1),
            ScatterSizeJitter = Limit(ScatterSizeJitter, 0, 1, 0),
            Outline = Limit(Outline, 0, .95f, 0), Passes = BrushPass.Normalize(Passes),
            HueJitter = Limit(HueJitter, 0, 180, 0), PaperTexture = PaperTexture?.Normalize(),
            RibbonRepeatScale = Limit(RibbonRepeatScale, .25f, 4, 1), InputCurves = InputCurves?.Normalize(),
            RibbonMode = Enum.IsDefined(RibbonMode) ? RibbonMode : BrushRibbonMode.FirstTip,
            RibbonHue = Limit(RibbonHue, -180, 180, 0), RibbonHueVariation = Limit(RibbonHueVariation, 0, 180, 0),
            WetPigment = WetPigment?.Normalize(), InkPool = InkPool?.Normalize(),
        };

        internal static bool Equivalent(BrushAdvancedSettings a, BrushAdvancedSettings b)
        {
            if (a == null || b == null) return a == b;
            return (a with { Passes = null, PaperTexture = null }) == (b with { Passes = null, PaperTexture = null }) &&
                BrushPass.Equivalent(a.Passes, b.Passes) &&
                BrushPaperTexture.Equivalent(a.PaperTexture, b.PaperTexture);
        }

        private static float Limit(float value, float min, float max, float fallback) =>
            float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }

    /// <summary>Optional growth as a dry round brush dwells at one point.</summary>
    public sealed record BrushInkPool(float Strength = .6f, int DelayMilliseconds = 150)
    {
        internal BrushInkPool Normalize() => new(float.IsFinite(Strength) ? Math.Clamp(Strength, 0, 1) : .6f,
            Math.Clamp(DelayMilliseconds, 50, 1200));
    }

    /// <summary>How a stroke carries underlying pigment and reloads the selected paint.</summary>
    public sealed record BrushWetPigment(float Pickup = .62f, float Replenishment = .22f,
        float Load = 1f, float Dilution = .2f)
    {
        internal BrushWetPigment Normalize() => new(Limit(Pickup, .62f), Limit(Replenishment, .22f),
            Limit(Load, 1), Limit(Dilution, .2f));

        private static float Limit(float value, float fallback) =>
            float.IsFinite(value) ? Math.Clamp(value, 0, 1) : fallback;
    }

    /// <summary>Five editable, linearly interpolated samples at equally spaced input positions.</summary>
    public sealed record BrushResponseCurve(float Start, float Quarter, float Middle, float ThreeQuarters, float End)
    {
        internal float At(int index) => index switch { 0 => Start, 1 => Quarter, 2 => Middle, 3 => ThreeQuarters, _ => End };

        internal float Evaluate(float input)
        {
            float segment = Math.Clamp(float.IsFinite(input) ? input : 0, 0, 1) * 4;
            int index = Math.Min((int)segment, 3);
            float left = At(index);
            return left + (At(index + 1) - left) * (segment - index);
        }

        internal BrushResponseCurve Normalize(float max) =>
            new(ClampFinite(Start, max), ClampFinite(Quarter, max), ClampFinite(Middle, max),
                ClampFinite(ThreeQuarters, max), ClampFinite(End, max));

        private static float ClampFinite(float value, float maximum) => float.IsFinite(value) ? Math.Clamp(value, 0, maximum) : 1;
    }

    public sealed record BrushInputCurves(BrushResponseCurve PressureSize = null, BrushResponseCurve PressureOpacity = null,
        BrushResponseCurve PressureSpacing = null, BrushResponseCurve SpeedSize = null, BrushResponseCurve SpeedOpacity = null,
        BrushResponseCurve SpeedSpacing = null)
    {
        internal bool HasPressure => PressureSize != null || PressureOpacity != null || PressureSpacing != null;
        internal bool HasSpeed => SpeedSize != null || SpeedOpacity != null || SpeedSpacing != null;
        internal BrushInputCurves Normalize() => !HasPressure && !HasSpeed ? null : new(
            PressureSize?.Normalize(1), PressureOpacity?.Normalize(1), PressureSpacing?.Normalize(2),
            SpeedSize?.Normalize(2), SpeedOpacity?.Normalize(2), SpeedSpacing?.Normalize(2));
    }

    /// <summary>Sanitized SVG geometry only; it never retains or executes an XML document.</summary>
    public sealed record BrushSvgTip(string Path, float X, float Y, float Width, float Height, uint Fill, bool EvenOdd = false)
    {
        internal const int MaxPathCharacters = 16000;
        private static readonly Regex Token = new(@"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][-+]?[0-9]+)?", RegexOptions.CultureInvariant);

        internal void Validate()
        {
            if (Path is not { Length: > 0 and <= MaxPathCharacters } ||
                !Bounded(X) || !Bounded(Y) || !Bounded(Width) || !Bounded(Height) ||
                Width < .01f || Height < .01f) throw new InvalidDataException("Invalid SVG tip coordinates.");
            int offset = 0, count = 0;
            foreach (Match match in Token.Matches(Path))
            {
                CheckSeparators(Path.AsSpan(offset, match.Index - offset));
                var value = Path.AsSpan(match.Index, match.Length);
                if (++count > 2048 || (count == 1 && !value.Equals("M", StringComparison.Ordinal) && !value.Equals("m", StringComparison.Ordinal)) ||
                    (!char.IsAsciiLetter(value[0]) && (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !Bounded(number))))
                    throw new InvalidDataException("Invalid or excessively complex SVG tip path.");
                offset = match.Index + match.Length;
            }
            CheckSeparators(Path.AsSpan(offset));
            if (count < 4) throw new InvalidDataException("The SVG tip needs a path.");
        }

        private static bool Bounded(float value) => float.IsFinite(value) && MathF.Abs(value) <= 100000;
        private static void CheckSeparators(ReadOnlySpan<char> text)
        {
            foreach (char c in text)
                if (c is not (' ' or '\t' or '\n' or '\r' or ',')) throw new InvalidDataException("Invalid SVG path data.");
        }
    }

    public enum BrushTextureBlend { Mask, Multiply, Overlay }

    /// <summary>Local paper texture, tiled in document pixels under the brush pigment.</summary>
    public sealed record BrushPaperTexture(BrushMaterial Tile, float Scale = 1f, float Strength = 1f,
        float MinimumDepth = 0f, BrushTextureBlend Blend = BrushTextureBlend.Mask, bool RandomOffset = false)
    {
        internal BrushPaperTexture Normalize()
        {
            BrushMaterial.Validate(new[] { Tile });
            return this with
            {
                Scale = Limit(Scale, .25f, 20, 1), Strength = Limit(Strength, 0, 1, 1),
                MinimumDepth = Limit(MinimumDepth, 0, 1, 0),
                Blend = Enum.IsDefined(typeof(BrushTextureBlend), Blend) ? Blend : BrushTextureBlend.Mask,
            };
        }

        internal static bool Equivalent(BrushPaperTexture a, BrushPaperTexture b)
        {
            if (a == null || b == null) return a == b;
            if ((a with { Tile = null }) != (b with { Tile = null })) return false;
            if (a.Tile == null || b.Tile == null) return a.Tile == b.Tile;
            return a.Tile.Width == b.Tile.Width && a.Tile.Height == b.Tile.Height &&
                a.Tile.Tint == b.Tile.Tint && a.Tile.VectorTip == b.Tile.VectorTip && a.Tile.Rgba.AsSpan().SequenceEqual(b.Tile.Rgba);
        }

        private static float Limit(float value, float min, float max, float fallback) =>
            float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }

    public enum BrushPassBlend { Normal, Multiply, Screen, Overlay, Darken, Lighten }
    public enum BrushPassMask { Paint, KeepOverlap, CutOverlap }

    /// <summary>Optional paint pass with its own material and a fixed offset in full brush diameters.</summary>
    public sealed record BrushPass(float Width = .5f, float OffsetX = 0, float OffsetY = 0, float Opacity = 1f,
        bool Secondary = true, BrushPassBlend Blend = BrushPassBlend.Normal, bool ClipToBase = false)
    {
        public BrushMaterial Tip { get; init; }
        public BrushPassMask Mask { get; init; }
        /// <summary>Percentage of this pass's diameter per dab. Zero uses the base brush's spacing.</summary>
        public float SpacingPercent { get; init; }
        public float Rotation { get; init; }
        public bool FollowStroke { get; init; }
        public bool UseOwnTexture { get; init; }
        public BrushPaperTexture Texture { get; init; }
        internal bool HasIndependentDabs => SpacingPercent > 0 || Tip != null;

        internal static BrushPass[] Normalize(BrushPass[] passes)
        {
            if (passes is not { Length: > 0 }) return null;
            if (passes.Length > 2 || Array.Exists(passes, p => p == null))
                throw new InvalidDataException("A brush can contain up to two additional paint passes.");
            return passes.Select(p => p with
            {
                Width = Limit(p.Width, .1f, 2, .5f), OffsetX = Limit(p.OffsetX, -2, 2, 0),
                OffsetY = Limit(p.OffsetY, -2, 2, 0), Opacity = Limit(p.Opacity, 0, 1, 1),
                Blend = Enum.IsDefined(typeof(BrushPassBlend), p.Blend) ? p.Blend : BrushPassBlend.Normal,
                Tip = p.Tip == null ? null : BrushMaterial.Validate(new[] { p.Tip })[0],
                Mask = Enum.IsDefined(p.Mask) ? p.Mask : BrushPassMask.Paint,
                SpacingPercent = p.SpacingPercent > 0 ? Limit(p.SpacingPercent, 1, 400, 0) : 0,
                Rotation = Limit(p.Rotation, -360, 360, 0),
                Texture = p.Texture?.Normalize(),
            }).ToArray();
        }

        internal static bool Equivalent(BrushPass[] a, BrushPass[] b)
        {
            if ((a?.Length ?? 0) != (b?.Length ?? 0)) return false;
            for (int i = 0; i < (a?.Length ?? 0); i++)
            {
                var first = a[i];
                var other = b[i];
                if (first == null || other == null) { if (first != other) return false; continue; }
                if ((first with { Tip = null, Texture = null }) != (other with { Tip = null, Texture = null }) ||
                    !BrushPaperTexture.Equivalent(first.Texture, other.Texture)) return false;
                var x = first.Tip;
                var y = other.Tip;
                if (x == null || y == null) { if (x != y) return false; continue; }
                if (x.Width != y.Width || x.Height != y.Height || x.Tint != y.Tint || x.VectorTip != y.VectorTip ||
                    !x.Rgba.AsSpan().SequenceEqual(y.Rgba)) return false;
            }
            return true;
        }

        private static float Limit(float value, float min, float max, float fallback) =>
            float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }

    public enum BrushMaterialOrder { Sequential, SeededRandom }
    public enum BrushRibbonMode { FirstTip, RepeatAll, DrawOne }

    /// <summary>A small row-major RGBA brush tip: original colors or tinted by the primary swatch.</summary>
    public sealed record BrushMaterial(int Width, int Height, byte[] Rgba, bool Tint = false, BrushSvgTip VectorTip = null)
    {
        public const int MaxSize = 128;
        public const int MaxCount = 8;

        internal static BrushMaterial[] Validate(BrushMaterial[] materials)
        {
            if (materials == null || materials.Length == 0) return null;
            if (materials.Length > MaxCount)
                throw new InvalidDataException($"A brush can contain at most {MaxCount} materials.");
            foreach (var material in materials)
            {
                if (material == null || material.Width is < 1 or > MaxSize || material.Height is < 1 or > MaxSize ||
                    material.Rgba?.Length != material.Width * material.Height * 4)
                    throw new InvalidDataException($"Brush materials must contain exact RGBA pixels and fit within {MaxSize} × {MaxSize}.");
                material.VectorTip?.Validate();
            }
            return materials;
        }

        internal static BrushMaterial FromImage(string path, bool tint = false)
        {
            using var file = File.OpenRead(path);
            if (file.Length > 8 * 1024 * 1024)
                throw new InvalidDataException("The tip image is larger than 8 MiB.");
            Span<byte> header = stackalloc byte[26];
            int count = file.ReadAtLeast(header, header.Length, false);
            int width, height;
            if (count >= 24 && header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
                header.Slice(12, 4).SequenceEqual("IHDR"u8))
            {
                width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
                height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
            }
            else if (count >= 10 && (header[..6].SequenceEqual("GIF87a"u8) || header[..6].SequenceEqual("GIF89a"u8)))
            {
                width = BinaryPrimitives.ReadUInt16LittleEndian(header[6..8]);
                height = BinaryPrimitives.ReadUInt16LittleEndian(header[8..10]);
            }
            else if (count >= 26 && header[..2].SequenceEqual("BM"u8) && BinaryPrimitives.ReadUInt32LittleEndian(header[14..18]) >= 40)
            {
                width = BinaryPrimitives.ReadInt32LittleEndian(header[18..22]);
                int signedHeight = BinaryPrimitives.ReadInt32LittleEndian(header[22..26]);
                height = signedHeight == int.MinValue ? 0 : Math.Abs(signedHeight);
            }
            else throw new InvalidDataException("Choose a PNG, GIF or BMP tip image.");
            CheckTipBounds(width, height);
            file.Position = 0;
            using var original = Image.FromStream(file);
            CheckTipBounds(original.Width, original.Height);
            return FromImage(original, tint);
        }

        private static void CheckTipBounds(int width, int height)
        {
            if (width is < 1 or > 4096 || height is < 1 or > 4096)
                throw new InvalidDataException("A tip image must fit within 4096 × 4096 before scaling.");
        }

        internal static BrushMaterial FromImage(Image original, bool tint = false)
        {
            float ratio = Math.Min(1, (float)MaxSize / Math.Max(original.Width, original.Height));
            int width = Math.Max(1, (int)(original.Width * ratio)), height = Math.Max(1, (int)(original.Height * ratio));
            using var tip = Px.Make(width, height);
            using (var g = Graphics.FromImage(tip))
            {
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.DrawImage(original, new Rectangle(0, 0, width, height));
            }
            int[] pixels = Px.Get(tip);
            var rgba = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
            {
                int c = pixels[i], j = i * 4;
                rgba[j] = (byte)(c >> 16); rgba[j + 1] = (byte)(c >> 8);
                rgba[j + 2] = (byte)c; rgba[j + 3] = (byte)(c >> 24);
            }
            return new BrushMaterial(width, height, rgba, tint);
        }
    }
    public sealed record BrushPreset(string Name, int Seed = 9421, float Grain = 0, float Scatter = 0,
        float Rotation = 0, float RotationJitter = 0, bool FollowStroke = false,
        float TextureScale = 1, float WetMix = 0, float Taper = 0, bool DualColor = false,
        float Stabilization = .35f, int TipWidth = 0, int TipHeight = 0, byte[] Tip = null,
        int DefaultHardness = -1, float DefaultSize = 0, int DefaultSpacing = 0, float Opacity = 1,
        BrushAdvancedSettings Advanced = null, BrushMaterial[] Materials = null,
        BrushMaterialOrder MaterialOrder = BrushMaterialOrder.Sequential)
    {
        // GMPDT numeric brush formulas. Legacy WinForms does not execute procedural presets.
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string ProceduralScript { get; init; }

        public static readonly BrushPreset[] Builtins =
        {
            new BrushPreset("Round", DefaultHardness: 75),
            new BrushPreset("Fine Inker", Taper: .56f, Stabilization: .60f, DefaultHardness: 100, DefaultSize: 3),
            new BrushPreset("Bold Manga Pen", Taper: .82f, Stabilization: .52f, DefaultHardness: 99, DefaultSize: 9),
            new BrushPreset("Felt Liner", Grain: .08f, Taper: .13f, DefaultHardness: 93, DefaultSize: 6),
            new BrushPreset("Monoline Pen", Stabilization: .68f, DefaultHardness: 100, DefaultSize: 4),
            new BrushPreset("Rough Storyboard", Grain: .27f, Taper: .45f, Stabilization: .20f, DefaultHardness: 73, DefaultSize: 7),
            new BrushPreset("Cel Fill", Stabilization: .30f, DefaultHardness: 100, DefaultSize: 28),
            new BrushPreset("Cel Shadow Edge", Taper: .38f, Stabilization: .55f, DefaultHardness: 96, DefaultSize: 16),
            new BrushPreset("Soft Airbrush", Stabilization: .42f, DefaultHardness: 6, DefaultSize: 78, Opacity: .30f),
            new BrushPreset("Blush Shader", DefaultHardness: 20, DefaultSize: 54, Opacity: .24f),
            new BrushPreset("Hair Highlight", Taper: .60f, Stabilization: .60f, FollowStroke: true, DefaultHardness: 86, DefaultSize: 13)
                .WithTip(BrushTipLibrary.Shape.Nib, .33f, .24f),
            new BrushPreset("Rim Light", Taper: .72f, Stabilization: .60f, DefaultHardness: 80, DefaultSize: 5),
            new BrushPreset("Screentone Dust", DefaultSize: 21, DefaultSpacing: 58, RotationJitter: 45)
                .WithTip(BrushTipLibrary.Shape.DotCluster),
            new BrushPreset("Mapping Pen", Taper: .24f, Stabilization: .5f, DefaultHardness: 100, DefaultSize: 2),
            new BrushPreset("G-Pen Nib", Taper: .65f, FollowStroke: true, DefaultSize: 11)
                .WithTip(BrushTipLibrary.Shape.Nib, .50f),
            new BrushPreset("Oblique Calligraphy", Rotation: -36, DefaultSize: 18)
                .WithTip(BrushTipLibrary.Shape.Flat, .37f),
            new BrushPreset("Square Cel Block", DefaultSize: 34, FollowStroke: true)
                .WithTip(BrushTipLibrary.Shape.Flat, .80f),
            new BrushPreset("Flat Shadow Chisel", Rotation: 28, DefaultSize: 24)
                .WithTip(BrushTipLibrary.Shape.Flat, .43f, .18f),
            new BrushPreset("Soft Round Glaze", DefaultSize: 42, DefaultHardness: 37, Opacity: .42f),
            new BrushPreset("Hard Overlay Glaze", DefaultSize: 28, DefaultHardness: 95, Opacity: .49f),
            new BrushPreset("Opacity Wash", DefaultSize: 90, DefaultHardness: 58, Opacity: .16f),
            new BrushPreset("Layout Pencil", Grain: .30f, DefaultSize: 4, DefaultHardness: 68, Opacity: .56f),
            new BrushPreset("Broad Graphite Side", Grain: .41f, Rotation: -20, DefaultSize: 22, Opacity: .74f)
                .WithTip(BrushTipLibrary.Shape.Chalk, .46f, .37f),
            new BrushPreset("Dry Ink Rake", Grain: .15f, FollowStroke: true, DefaultSize: 26, DefaultSpacing: 9)
                .WithTip(BrushTipLibrary.Shape.Rake, .59f, .38f),
            new BrushPreset("Chalk Block", Grain: .37f, DefaultSize: 29, Opacity: .70f)
                .WithTip(BrushTipLibrary.Shape.Chalk, .84f, .30f),
            new BrushPreset("Parallel Speed Lines", FollowStroke: true, DefaultSize: 18, DefaultSpacing: 7)
                .WithTip(BrushTipLibrary.Shape.Rake, .89f, .46f),
            new BrushPreset("Petal Stamp", DefaultSize: 38, DefaultSpacing: 115, RotationJitter: 28)
                .WithTip(BrushTipLibrary.Shape.Petal, .9f),
            new BrushPreset("Sparkle Stamp", DefaultSize: 26, DefaultSpacing: 135, RotationJitter: 15)
                .WithTip(BrushTipLibrary.Shape.Cross),
            new BrushPreset("Ink Stipple", DefaultSize: 17, DefaultSpacing: 80, RotationJitter: 180)
                .WithTip(BrushTipLibrary.Shape.DotCluster, .75f, .18f),
            new BrushPreset("Watercolor", Grain: .40f, WetMix: .55f, Taper: .45f, DualColor: true,
                Advanced: new BrushAdvancedSettings { WetPigment = new BrushWetPigment() }),
            new BrushPreset("Oil bristle", Grain: .48f, Scatter: .09f, FollowStroke: true, WetMix: .28f),
            new BrushPreset("Alcohol marker", Grain: .13f, WetMix: .17f, Taper: .25f),
            new BrushPreset("Graphite", Grain: .64f, TextureScale: .7f, Taper: .45f),
            new BrushPreset("Crayon", Grain: .72f, TextureScale: 1.8f, Scatter: .13f),
            new BrushPreset("Spray", Grain: .87f, Scatter: .9f, RotationJitter: 180)
        };

        internal bool RequiresDabs => Tip != null || Materials is { Length: > 0 } || Scatter > 0
            || Advanced is { Flow: < 1 } or { NonOverlappingStipple: true } or { HueJitter: > 0 };
        internal static BrushPreset Load(string path)
        {
            if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("Brush file is too large.");
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                using var original = new Bitmap(path);
                float ratio = Math.Min(1, 256f / Math.Max(original.Width, original.Height));
                int w = Math.Max(1, (int)(original.Width * ratio)), h = Math.Max(1, (int)(original.Height * ratio));
                using var tip = Px.Make(w, h);
                using (var g = Graphics.FromImage(tip))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImage(original, new Rectangle(0, 0, w, h));
                }
                var pixels = Px.Get(tip);
                var values = new byte[pixels.Length];
                bool hasTransparency = Array.Exists(pixels, p => p >>> 24 != 255);
                for (int i = 0; i < pixels.Length; i++)
                {
                    int p = pixels[i];
                    values[i] = hasTransparency ? (byte)(p >>> 24) :
                        (byte)(255 - (299 * ((p >> 16) & 255) + 587 * ((p >> 8) & 255) + 114 * (p & 255)) / 1000);
                }
                return new BrushPreset(Path.GetFileNameWithoutExtension(path), TipWidth: w, TipHeight: h, Tip: values);
            }
            var brush = JsonSerializer.Deserialize<BrushPreset>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Invalid brush preset.");
            if (string.IsNullOrWhiteSpace(brush.Name) || brush.Tip is { } tipData &&
                (brush.TipWidth is < 1 or > 256 || brush.TipHeight is < 1 or > 256 ||
                 tipData.Length != brush.TipWidth * brush.TipHeight))
                throw new InvalidDataException("Invalid brush name or brush tip dimensions.");
            return brush with
            {
                Grain = Clamp(brush.Grain, 0, 1), Scatter = Clamp(brush.Scatter, 0, 3),
                Rotation = Clamp(brush.Rotation, -360, 360), RotationJitter = Clamp(brush.RotationJitter, 0, 360),
                TextureScale = Clamp(brush.TextureScale, .2f, 20), WetMix = Clamp(brush.WetMix, 0, 1),
                Taper = Clamp(brush.Taper, 0, 1), Stabilization = Clamp(brush.Stabilization, 0, .95f),
                DefaultHardness = Math.Clamp(brush.DefaultHardness, -1, 100), DefaultSize = Clamp(brush.DefaultSize, 0, 500),
                DefaultSpacing = Math.Clamp(brush.DefaultSpacing, 0, 400), Opacity = Clamp(brush.Opacity, 0, 1),
                Advanced = brush.Advanced?.Normalize(), Materials = BrushMaterial.Validate(brush.Materials),
                MaterialOrder = Enum.IsDefined(typeof(BrushMaterialOrder), brush.MaterialOrder)
                    ? brush.MaterialOrder : BrushMaterialOrder.Sequential
            };
        }

        private static float Clamp(float value, float min, float max) => Math.Clamp(float.IsFinite(value) ? value : 0, min, max);

        internal void Save(string path)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
