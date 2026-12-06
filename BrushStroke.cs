using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace PaintClone
{
    sealed class PaintBrush : Tool
    {
        private readonly bool erase, recolor;
        private BrushStroke[] strokes;
        private RulerStroke ruler;
        private MouseButtons button;
        private PointF filtered;

        public PaintBrush(MainForm f, string name, bool erase, bool recolor = false) : base(f, name)
        {
            this.erase = erase;
            this.recolor = recolor;
            Flags = recolor ? "WABT" : "WAB";
        }

        public override void Down(MouseEventArgs e, PointF p)
        {
            if (strokes != null) return;
            button = e.Button;
            filtered = p;
            ruler = new RulerStroke(O, D, p);
            strokes = new BrushStroke[ruler.Passes];
            for (int i = 0; i < strokes.Length; i++) strokes[i] = new BrushStroke(D, O, Main(e), Alt(e), erase, recolor);
            C.Capture = true;
            Add(p);
            C.Invalidate();
        }

        public override void Move(MouseEventArgs e, PointF p)
        {
            if (strokes == null || (e.Button & button) == 0) return;
            if (!strokes[0].IsFor(D)) { strokes = null; return; }
            filtered = O.BrushSmoothing
                ? new PointF(filtered.X + (p.X - filtered.X) * (1 - O.Brush.Stabilization), filtered.Y + (p.Y - filtered.Y) * (1 - O.Brush.Stabilization))
                : p;
            Add(filtered);
            C.Invalidate();
        }

        public override void Up(MouseEventArgs e, PointF p)
        {
            if (strokes == null || e.Button != button) return;
            if (strokes[0].IsFor(D)) Add(p);
            CaptureLost();
        }

        private void Add(PointF p)
        {
            for (int i = 0; i < strokes.Length; i++)
            {
                var mapped = ruler.Point(p, i);
                if (i == 0 || mapped != ruler.Point(p, 0)) strokes[i].Add(mapped);
            }
        }

        public override void CaptureLost()
        {
            var current = strokes;
            strokes = null;
            if (current != null && current[0].IsFor(D) && Array.Exists(current, row => row.Modified))
                D.Commit(Name, preserveLayerAlpha: false, brushRegionsTracked: true);
            if (C.Capture) C.Capture = false;
        }
    }

    internal sealed class BrushStroke
    {
        static readonly ConditionalWeakTable<BrushPreset, byte[]> grainTiles = new();
        private sealed class Tile
        {
            public readonly byte[] Coverage = new byte[4096];
            public readonly int[] Original = new int[4096];
        }

        private readonly Document doc;
        private readonly Layer layer;
        private readonly Dictionary<(int, int), Tile> tiles = new Dictionary<(int, int), Tile>();
        private readonly float radius, hardness, spacing;
        private readonly bool aa, erase, recolor, pixelClipping;
        private readonly int color, target, tolerance, blend;
        private readonly BrushPreset preset;
        private readonly byte[] grainTile;
        private readonly Random random;
        private float traveled;
        private readonly int[] pattern;
        private PointF last;
        private bool started;
        private float remaining;
        internal bool Modified { get; private set; }

        internal BrushStroke(Document doc, Opts options, Color first, Color second, bool erase, bool recolor)
        {
            this.doc = doc;
            layer = doc.Active;
            radius = Math.Max(0.25f, options.Width / 2);
            preset = erase || recolor ? BrushPreset.Builtins[0] : options.Brush;
            if (preset.Grain > 0 || preset.DualColor) grainTile = grainTiles.GetValue(preset, MakeGrain);
            random = new Random(preset.Seed);
            hardness = options.Hardness / 100f;
            spacing = Math.Max(preset.RequiresDabs ? Math.Max(.7f, radius * .11f) : .1f, options.Width * options.Spacing / 100f);
            aa = options.AA;
            pixelClipping = options.PixelClipping;
            this.erase = erase;
            this.recolor = recolor;
            color = first.ToArgb();
            target = second.ToArgb();
            tolerance = (int)(options.Tol * 2.55);
            blend = options.BrushBlend;

            if (!erase && options.BrushPattern >= 0)
            {
                using var bitmap = Px.Make(8, 8);
                using (var g = Graphics.FromImage(bitmap))
                using (var brush = new HatchBrush((HatchStyle)options.BrushPattern, first, second))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.FillRectangle(brush, 0, 0, 8, 8);
                }
                pattern = Px.Get(bitmap);
            }
        }

        internal bool IsFor(Document document) => doc == document && doc.Active == layer;

        internal void Add(PointF point)
        {
            float dx = point.X - last.X, dy = point.Y - last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            // Near-adjacent brush tips form a continuous stroke. Rasterize its swept
            // footprint once so small spacing stays fast with very large brushes.
            if (!started)
                Stamp(point, 0, 0);
            else if (!preset.RequiresDabs && spacing <= Math.Max(0.8f, radius * 0.04f))
                Paint(last, point, RadiusAt(traveled + distance), 0);
            else if (distance >= remaining)
            {
                for (float d = remaining; d <= distance; d += spacing)
                {
                    var p = new PointF(last.X + dx * d / distance, last.Y + dy * d / distance);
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

        private float RadiusAt(float distance) =>
            radius * (1 - preset.Taper * (1 - Math.Min(1, distance / (radius * 5))));

        private void Stamp(PointF p, float heading, float distance)
        {
            if (preset.Scatter > 0)
            {
                float angle = random.NextSingle() * MathF.PI * 2;
                float length = preset.Scatter * radius * random.NextSingle();
                p = new PointF(p.X + MathF.Cos(angle) * length, p.Y + MathF.Sin(angle) * length);
            }
            float rotation = (preset.Rotation + (2 * random.NextSingle() - 1) * preset.RotationJitter) * MathF.PI / 180;
            if (preset.FollowStroke) rotation += heading;
            Paint(p, p, RadiusAt(distance), rotation);
        }

        private unsafe void Paint(PointF a, PointF b, float localRadius, float angle)
        {
            float reach = Math.Max(.25f, localRadius) * (preset.Tip == null ? 1 : 1.42f) + (aa ? 0.5f : 0);
            float reachSquared = reach * reach;
            float inverseDiameter = 0.5f / Math.Max(.25f, localRadius);
            float cs = MathF.Cos(angle), sn = MathF.Sin(angle);
            float fade = Math.Max(1f, (1 - hardness) * localRadius + 0.5f);
            int x0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.X, b.X) - reach));
            int y0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.Y, b.Y) - reach));
            int x1 = Math.Min(doc.W, (int)MathF.Ceiling(Math.Max(a.X, b.X) + reach));
            int y1 = Math.Min(doc.H, (int)MathF.Ceiling(Math.Max(a.Y, b.Y) + reach));
            if (x1 <= x0 || y1 <= y0) return;

            var region = Rectangle.FromLTRB(x0, y0, x1, y1);
            bool changed = false;
            var data = layer.Bmp.LockBits(region, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            float dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
            var mask = doc.Mask;
            try
            {
                for (int y = y0; y < y1; y++)
                {
                    var row = (int*)(data.Scan0 + (y - y0) * data.Stride);
                    Tile tile = null;
                    int previousTile = -1;
                    float py = y + 0.5f - a.Y;
                    for (int x = x0; x < x1; x++)
                    {
                        float px = x + 0.5f - a.X;
                        float t = len == 0 ? 0 : Math.Clamp((px * dx + py * dy) / len, 0, 1);
                        float u = px - t * dx, v = py - t * dy, d = u * u + v * v;
                        if (d >= reachSquared) continue;
                        int selection = mask == null ? 255 : mask[y * doc.W + x];
                        if (pixelClipping) selection = selection >= 128 ? 255 : 0;
                        if (selection == 0) continue;
                        int coverage;
                        if (preset.Tip != null)
                        {
                            float nx = (.5f + (u * cs + v * sn) * inverseDiameter) * preset.TipWidth;
                            float ny = (.5f + (-u * sn + v * cs) * inverseDiameter) * preset.TipHeight;
                            if (nx < 0 || ny < 0 || nx >= preset.TipWidth || ny >= preset.TipHeight) continue;
                            coverage = aa ? SampleTip(nx - .5f, ny - .5f) : preset.Tip[(int)ny * preset.TipWidth + (int)nx];
                        }
                        else coverage = aa ? (int)(Math.Min(1, (reach - MathF.Sqrt(d)) / fade) * 255 + 0.5f) : 255;
                        float noise = Grain(x, y);
                        if (preset.Grain > 0) coverage = (int)(coverage * (1 - preset.Grain * noise));
                        coverage = (coverage * selection + 127) / 255;
                        if (preset.Opacity < 1) coverage = (int)(coverage * preset.Opacity + .5f);
                        if (coverage == 0) continue;

                        int tileX = x >> 6;
                        if (tileX != previousTile)
                        {
                            var key = (tileX, y >> 6);
                            if (!tiles.TryGetValue(key, out tile)) tiles.Add(key, tile = new Tile());
                            previousTile = tileX;
                        }
                        int i = (y & 63) * 64 + (x & 63), col = x - x0;
                        if (coverage <= tile.Coverage[i]) continue;
                        if (tile.Coverage[i] == 0) tile.Original[i] = row[col];
                        int original = tile.Original[i];
                        if (recolor && (!Near(original, target, tolerance) || (original >>> 24) == 0)) continue;
                        tile.Coverage[i] = (byte)coverage;
                        int source = pattern == null ? color : pattern[(y & 7) * 8 + (x & 7)];
                        if (preset.DualColor) source = Px.Lerp(source, target, (int)(noise * 170));
                        if (preset.WetMix > 0 && (original >>> 24) > 0)
                        {
                            int mixing = (int)(preset.WetMix * (original >>> 24));
                            source = (source & unchecked((int)0xFF000000)) | (Px.Lerp(source, original, mixing) & 0xFFFFFF);
                        }
                        int result = erase ? (original & 0xFFFFFF) | (((original >>> 24) * (255 - coverage) / 255) << 24)
                            : recolor ? Px.Lerp(original, (original & unchecked((int)0xFF000000)) | (source & 0xFFFFFF), coverage)
                            : blend == -1 ? Px.Lerp(original, source, coverage)
                            : Blend(original, source, coverage, (BlendMode)blend);
                        if (layer.Settings.AlphaLock) result = Px.WithOriginalAlpha(original, result);
                        if (row[col] == result) continue;
                        row[col] = result;
                        changed = true;
                    }
                }
            }
            finally { layer.Bmp.UnlockBits(data); }
            if (changed)
            {
                Modified = true;
                doc.Touch(region);
            }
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
                s = s*s*(3-2*s); t = t*t*(3-2*t);
                float a = Hash(u, v), b = Hash(u + 1, v), c = Hash(u, v + 1), d = Hash(u + 1, v + 1);
                return (a + (b-a)*s)*(1-t)+(c+(d-c)*s)*t;

                float Hash(int sx, int sy)
                {
                    uint hash = unchecked((uint)((sx & wrap) * 73856093 ^ (sy & wrap) * 19349663 ^ brush.Seed ^ cell));
                    hash = unchecked((hash ^ hash >> 13) * 1274126177u);
                    return ((hash ^ hash >> 16) & 65535) / 65535f;
                }
            }
        }

        private static bool Near(int a, int b, int tolerance)
        {
            for (int shift = 0; shift <= 16; shift += 8)
                if (Math.Abs(((a >> shift) & 255) - ((b >> shift) & 255)) > tolerance) return false;
            return true;
        }

        private static int Blend(int destination, int source, int coverage, BlendMode mode)
        {
            int alpha = ((source >>> 24) * coverage + 127) / 255;
            if (mode == BlendMode.Normal || (destination >>> 24) == 0 || alpha == 0)
                return Px.Over(destination, (source & 0xFFFFFF) | (alpha << 24));
            return LayerBlending.Composite(destination, (source & 0xFFFFFF) | (alpha << 24), 1f, mode);
        }
    }
}
