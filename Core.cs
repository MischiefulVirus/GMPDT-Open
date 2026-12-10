using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone
{
    public enum BlendMode { Normal, Multiply, Additive, ColorBurn, ColorDodge, Overlay, Difference, Negation, Lighten, Darken, Screen, Xor, Reflect, Glow, LinearBurn, DarkerColor, LighterColor, SoftLight,
        VividLight, LinearLight, PinLight, HardMix, Divide, Hue, Saturation, Color, Luminosity }
    public enum SelMode { Replace, Add, Subtract, Intersect, Xor }

    // ---------------------------------------------------------------- pixel helpers
    public static class Px
    {
        public static Bitmap Make(int w, int h)
        {
            var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            try { b.SetResolution(96, 96); return b; }
            catch { b.Dispose(); throw; }
        }

        public static int[] Get(Bitmap b)
        {
            var a = new int[b.Width * b.Height];
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(d.Scan0, a, 0, a.Length); }
            finally { b.UnlockBits(d); }
            return a;
        }

        public static void Set(Bitmap b, int[] a)
        {
            int count = Math.Min(a.Length, b.Width * b.Height);
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(a, 0, d.Scan0, count); }
            finally { b.UnlockBits(d); }
        }

        public static unsafe Bitmap Clone(Bitmap b)
        {
            var n = Make(b.Width, b.Height);
            var area = new Rectangle(Point.Empty, b.Size);
            try
            {
                var source = b.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var target = n.LockBits(area, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int bytes = area.Width * 4;
                        for (int y = 0; y < area.Height; y++)
                            Buffer.MemoryCopy((byte*)source.Scan0 + (long)y * source.Stride,
                                (byte*)target.Scan0 + (long)y * target.Stride, bytes, bytes);
                    }
                    finally { n.UnlockBits(target); }
                }
                finally { b.UnlockBits(source); }
                return n;
            }
            catch { n.Dispose(); throw; }
        }

        /// <summary>Normal alpha-over compositing of non-premultiplied ARGB.</summary>
        public static int Over(int d, int s)
        {
            int sa = (s >> 24) & 255; if (sa == 0) return d; if (sa == 255) return s;
            int da = (d >> 24) & 255; if (da == 0) return s;
            float fs = sa / 255f, fd = da / 255f, ra = fs + fd * (1 - fs);
            int Ch(int sh) { float c = ((((s >> sh) & 255) * fs) + (((d >> sh) & 255) * fd * (1 - fs))) / ra; return Math.Min(255, (int)(c + 0.5f)); }
            return ((int)(ra * 255 + 0.5f) << 24) | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
        }

        /// <summary>Per-channel lerp a→b with t in 0..255.</summary>
        public static int WithOriginalAlpha(int original, int updated)
        {
            int alpha = original & unchecked((int)0xFF000000);
            // A fully transparent pixel and a fully erased pixel retain their hidden RGB.
            return alpha == 0 || (updated >>> 24) == 0 ? original : alpha | (updated & 0xFFFFFF);
        }

        public static int Lerp(int a, int b, int t)
        {
            int r = 0;
            for (int sh = 0; sh < 32; sh += 8)
            {
                int ca = (a >> sh) & 255, cb = (b >> sh) & 255;
                r |= ((ca * (255 - t) + cb * t) / 255) << sh;
            }
            return r;
        }

        public static byte[] Flood(int[] px, int w, int h, int sx, int sy, int tol, bool contiguous)
        {
            var mask = new byte[w * h];
            if (sx < 0 || sy < 0 || sx >= w || sy >= h) return mask;
            int seed = px[sy * w + sx], th = (int)(tol * 2.55);
            bool Match(int c) =>
                Math.Abs(((c >> 24) & 255) - ((seed >> 24) & 255)) <= th &&
                Math.Abs(((c >> 16) & 255) - ((seed >> 16) & 255)) <= th &&
                Math.Abs(((c >> 8) & 255) - ((seed >> 8) & 255)) <= th &&
                Math.Abs((c & 255) - (seed & 255)) <= th;
            if (!contiguous)
            {
                for (int i = 0; i < px.Length; i++) if (Match(px[i])) mask[i] = 255;
                return mask;
            }
            var st = new Stack<int>();
            st.Push(sy * w + sx); mask[sy * w + sx] = 255;
            while (st.Count > 0)
            {
                int i = st.Pop(), x = i % w, y = i / w;
                if (x > 0 && mask[i - 1] == 0 && Match(px[i - 1])) { mask[i - 1] = 255; st.Push(i - 1); }
                if (x < w - 1 && mask[i + 1] == 0 && Match(px[i + 1])) { mask[i + 1] = 255; st.Push(i + 1); }
                if (y > 0 && mask[i - w] == 0 && Match(px[i - w])) { mask[i - w] = 255; st.Push(i - w); }
                if (y < h - 1 && mask[i + w] == 0 && Match(px[i + w])) { mask[i + w] = 255; st.Push(i + w); }
            }
            return mask;
        }

        public static byte[] Shift(byte[] m, int w, int h, int dx, int dy)
        {
            var n = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                int ny = y + dy; if (ny < 0 || ny >= h) continue;
                for (int x = 0; x < w; x++)
                {
                    int nx = x + dx; if (nx < 0 || nx >= w) continue;
                    n[ny * w + nx] = m[y * w + x];
                }
            }
            return n;
        }
    }

    // ---------------------------------------------------------------- layers & snapshots
    public class Layer
    {
        public Bitmap Bmp; public string Name = "Layer"; public bool Visible = true; public float Opacity = 1f;
        public BlendMode Blend = BlendMode.Normal; public Bitmap Frozen; public bool Dirty = true;
        internal LayerSettings Settings = new LayerSettings();
        internal CompactInkRaster Ink;
        private static long nextEditIdentity;
        internal long EditIdentity = Interlocked.Increment(ref nextEditIdentity);
        // Canvas-sized alpha coverage; values are replaced before editing so history can share them.
        internal byte[] RasterMask;
        internal bool RasterMaskEnabled = true;
        internal bool HasEnabledRasterMask => RasterMaskEnabled && RasterMask?.Length == (long)Bmp.Width * Bmp.Height;
        internal bool HasClippedCoverage => Settings.ClippedCoverage is ClippedCoverage.Mask or ClippedCoverage.Stencil;
        internal bool IsClipped => Settings.Clipped || HasClippedCoverage;
        // Returns how much of the group's current alpha to keep at this coordinate.
        internal int ClippedCoverageKeep(int pixel, int strength)
        {
            int coverage = CompactInkRaster.LightCoverage(pixel);
            int amount = Settings.ClippedCoverage == ClippedCoverage.Mask ? coverage : 255 - coverage;
            return 255 - (strength * amount + 127) / 255;
        }

        internal byte MaskCoverageAt(int index) => HasEnabledRasterMask ? RasterMask[index] : (byte)255;

        internal Bitmap CopyMaskedPixels()
        {
            if (!HasEnabledRasterMask) return Px.Clone(Bmp);
            var result = Px.Make(Bmp.Width, Bmp.Height);
            try
            {
                var pixels = Px.Get(Bmp);
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = MultiplyMaskAlpha(pixels[i], RasterMask[i]);
                Px.Set(result, pixels);
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        internal static int MultiplyMaskAlpha(int pixel, byte coverage) =>
            (pixel & 0xFFFFFF) | ((((pixel >>> 24) * coverage + 127) / 255) << 24);

        internal Layer View(Bitmap bitmap, Rectangle? sourceWindow = null)
        {
            var layer = new Layer(bitmap, Name)
            {
                Visible = Visible, Opacity = Opacity, Blend = Blend, Settings = Settings,
                RasterMask = RasterMask, RasterMaskEnabled = RasterMaskEnabled
            };
            if (RasterMask == null || sourceWindow == null) return layer;
            Rectangle bounds = sourceWindow.Value;
            Rectangle entire = new Rectangle(Point.Empty, Bmp.Size);
            if (bounds == entire && bitmap.Size == Bmp.Size) return layer;
            int width = bitmap.Width, height = bitmap.Height;
            var sample = new byte[checked(width * height)];
            int bw = Bmp.Width, bh = Bmp.Height;
            for (int y = 0; y < height; y++)
            {
                int sy = bounds.Y + (int)(((long)y * 2 + 1) * bounds.Height / (2L * height));
                for (int x = 0; x < width; x++)
                {
                    int sx = bounds.X + (int)(((long)x * 2 + 1) * bounds.Width / (2L * width));
                    sample[y * width + x] = (uint)sx < (uint)bw && (uint)sy < (uint)bh ? RasterMask[sy * bw + sx] : (byte)255;
                }
            }
            layer.RasterMask = sample;
            return layer;
        }
        public Layer(int w, int h, string name) { Bmp = Px.Make(w, h); Name = name; }
        public Layer(Bitmap b, string name) { Bmp = b; Name = name; }
        public Bitmap Freeze() { if (Frozen == null || Dirty) { Frozen = Px.Clone(Bmp); Dirty = false; } return Frozen; }
    }

    public class LState { public Bitmap Img; public string Name; public bool Vis; public float Op; public BlendMode Bl; internal LayerSettings Settings; internal long EditIdentity; internal byte[] RasterMask; internal bool RasterMaskEnabled; internal CompactInkRaster Ink; }
    public class Snapshot { public long Revision; public string Name; public int W, H, Cur; public List<LState> Ls; public byte[] Mask; internal CmykPrintProfile PrintProfile; }

    // ---------------------------------------------------------------- document
    public class Document : IDisposable
    {
        public int W, H, Cur;
        public List<Layer> Layers = new List<Layer>();
        public byte[] Mask;                       // null = nothing selected
        public string FilePath, Name = "Untitled";
        public event Action Changed;
        public List<Snapshot> Hist = new List<Snapshot>();
        public int HI = -1;
        internal EditTimelapse Timelapse { get; } = new();
        internal CmykPrintProfile PrintProfile { get; set; }
        internal long DisplayRevision { get; private set; }
        // The navigator and other readers can consume compRegion before the canvas paints.
        // Keep the pending surface transfer independent of the composite cache.
        private long displayRegionStart;
        private Rectangle? displayRegion;
        internal void InvalidateComposite()
        {
            compDirty = true;
            compRegion = null;
            displayRegionStart = ++DisplayRevision;
            displayRegion = null;
        }
        long nextRevision, savedRevision = -1;
        public void MarkSaved() => savedRevision = Hist[HI].Revision;
        Bitmap comp; bool compDirty = true;
        Rectangle? compRegion;
        byte[] olFor; GraphicsPath ol;

        public Document(int w, int h) { W = w; H = h; }
        public Document(int w, int h, bool white)
        {
            W = w; H = h;
            try
            {
                Layers.Add(new Layer(w, h, "Background"));
                if (white) using (var g = Graphics.FromImage(Active.Bmp)) g.Clear(Color.White);
                Commit("New Image");
                MarkSaved();
            }
            catch (Exception error) when (error is ArgumentException or OutOfMemoryException or ExternalException)
            {
                Dispose();
                throw new InvalidOperationException(
                    $"Windows could not allocate a {w:N0} × {h:N0} canvas. Close images you no longer need or choose smaller dimensions.", error);
            }
        }
        public Document(Bitmap b, string name) : this(b, name, "Open Image") { MarkSaved(); }

        // Clipboard and drag payloads have no backing file. Give them a first
        // undo snapshot without marking that snapshot as saved.
        internal Document(Bitmap b, string name, string initialEdit)
        {
            W = b.Width; H = b.Height; Name = name;
            Layers.Add(new Layer(b, "Background")); Commit(initialEdit);
        }

        public Layer Active { get { return Layers[Cur]; } }
        public bool HasSel { get { return Mask != null; } }
        public bool Dirty => HI >= 0 && Hist[HI].Revision != savedRevision;
        public void Touch() { Active.Dirty = true; InvalidateComposite(); }
        internal void Touch(Rectangle region)
        {
            Active.Dirty = true;
            InvalidateComposite(region);
        }
        internal void InvalidateComposite(Rectangle region)
        {
            region.Intersect(new Rectangle(0, 0, W, H));
            if (region.Width <= 0 || region.Height <= 0) return;
            DisplayRevision++;
            displayRegion = displayRegion is { } pending ? Rectangle.Union(pending, region) : region;
            if (!compDirty)
                compRegion = compRegion.HasValue ? Rectangle.Union(compRegion.Value, region) : region;
        }

        internal Rectangle? DisplayRegionSince(long previousRevision) =>
            previousRevision >= displayRegionStart && Layers.All(IsIndependentRaster) ? displayRegion : null;

        internal void AcknowledgeDisplayRevision(long revision)
        {
            if (revision != DisplayRevision) return;
            displayRegionStart = revision;
            displayRegion = null;
        }
        public void TouchAll()
        {
            foreach (var layer in Layers)
            {
                layer.Dirty = true;
                if (layer.Settings.Text != null || layer.Settings.Shape != null || layer.Settings.ComicPanels != null || layer.Settings.VectorInk != null) layer.Settings = layer.Settings with { Text = null, Shape = null, ComicPanels = null, VectorInk = null };
            }
            InvalidateComposite();
        }

        // ---- compositing
        public Bitmap Composite()
        {
            if (Layers.Count == 1 && IsIndependentRaster(Layers[0]) && Layers[0].Blend == BlendMode.Normal &&
                Layers[0].Visible && Layers[0].Opacity >= .999f && !Layers[0].HasEnabledRasterMask)
            {
                comp?.Dispose();
                comp = null;
                compDirty = true;
                compRegion = null;
                return Layers[0].Bmp;
            }
            if (comp == null || compDirty || comp.Width != W || comp.Height != H)
                RebuildComposite();
            else if (compRegion is Rectangle region)
            {
                if (!Layers.All(IsIndependentRaster)) RebuildComposite();
                else
                {
                    using (var graphics = Graphics.FromImage(comp))
                    {
                        graphics.CompositingMode = CompositingMode.SourceCopy;
                        graphics.FillRectangle(Brushes.Transparent, region);
                    }
                    foreach (var layer in Layers)
                        if (layer.Visible && layer.Opacity > 0) DrawLayer(comp, layer, region);
                    compRegion = null;
                }
            }
            return comp;
        }

        internal bool HasDraftLayers => Layers.Any(layer => layer.Settings.Draft);

        /// <summary>A caller-owned raster for delivery, never the live editing surface.</summary>
        internal Bitmap CopyExportComposite()
        {
            if (!HasDraftLayers) return Px.Clone(Composite());
            // Preserve clipping-group boundaries; removing a draft basis from the
            // list would attach its clipped children to unrelated artwork.
            return Compose(Layers.Select(layer =>
            {
                if (!layer.Settings.Draft) return layer;
                var hidden = layer.View(layer.Bmp);
                hidden.Visible = false;
                return hidden;
            }), W, H);
        }

        static bool IsIndependentRaster(Layer layer) =>
            !layer.IsClipped && layer.Settings.Adjustment == null && !layer.Settings.HasLayerEffects;

        void RebuildComposite()
        {
            var updated = Compose(Layers, W, H);
            comp?.Dispose();
            comp = updated;
            compDirty = false;
            compRegion = null;
        }

        public static Bitmap Compose(IEnumerable<Layer> layers, int w, int h)
        {
            var stack = layers as IReadOnlyList<Layer> ?? layers.ToArray();
            var result = Px.Make(w, h);
            try
            {
                for (int i = 0; i < stack.Count;)
                {
                    var basis = stack[i++];
                    if (basis.IsClipped) continue;
                    int end = i;
                    while (end < stack.Count && stack[end].IsClipped) end++;
                    if (basis.Visible && basis.Opacity > 0)
                    {
                        if (basis.Settings.Adjustment != null)
                            ApplyAdjustment(result, basis, w, h, false);
                        else if (!basis.Settings.HasLayerEffects &&
                            (end == i || !Enumerable.Range(i, end - i).Any(k => stack[k].Visible && stack[k].Opacity > 0)))
                            DrawLayer(result, basis, w, h);
                        else
                        {
                            using var prepared = MakeLayerEffect(basis, w, h);
                            using var group = prepared == null ? Px.Clone(basis.Bmp) : null;
                            var isolated = prepared ?? group;
                            for (int k = i; k < end; k++)
                            {
                                var clipped = stack[k];
                                if (!clipped.Visible || clipped.Opacity <= 0) continue;
                                if (clipped.HasClippedCoverage) ApplyClippedCoverage(isolated, clipped);
                                else if (clipped.Settings.Adjustment != null) ApplyAdjustment(isolated, clipped, w, h, true);
                                else
                                {
                                    using var output = MakeLayerEffect(clipped, w, h);
                                    BlendOnto(isolated, output == null ? clipped : clipped.View(output), true);
                                }
                            }
                            DrawLayer(result, basis.View(isolated), w, h);
                        }
                    }
                    i = end;
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private static unsafe void ApplyClippedCoverage(Bitmap isolated, Layer control)
        {
            if (isolated.Size != control.Bmp.Size) return;
            var area = new Rectangle(Point.Empty, isolated.Size);
            int opacity = (int)MathF.Round(Math.Clamp(control.Opacity, 0, 1) * 255);
            if (opacity == 0) return;
            var mask = control.HasEnabledRasterMask ? control.RasterMask : null;
            var source = control.Bmp.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var destination = isolated.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    void ApplyRow(int y)
                    {
                        var input = (int*)((byte*)source.Scan0 + (long)y * source.Stride);
                        var output = (int*)((byte*)destination.Scan0 + (long)y * destination.Stride);
                        int start = y * area.Width;
                        for (int x = 0; x < area.Width; x++)
                        {
                            if ((output[x] >>> 24) == 0) continue;
                            int strength = mask == null ? opacity : (opacity * mask[start + x] + 127) / 255;
                            if (strength == 0) continue;
                            int keep = control.ClippedCoverageKeep(input[x], strength);
                            if (keep < 255) output[x] = Layer.MultiplyMaskAlpha(output[x], (byte)keep);
                        }
                    }
                    if (area.Width * (long)area.Height >= 1024 * 1024) Parallel.For(0, area.Height, ApplyRow);
                    else for (int y = 0; y < area.Height; y++) ApplyRow(y);
                }
                finally { isolated.UnlockBits(destination); }
            }
            finally { control.Bmp.UnlockBits(source); }
        }

        private static Bitmap MakeLayerEffect(Layer layer, int width, int height)
        {
            int[] result;
            if (layer.Settings.EffectStack is { } stack)
            {
                if (!stack.HasEnabledSteps) return null;
                result = stack.Render(Px.Get(layer.Bmp), width, height, copySource: false);
            }
            else
            {
                var settings = layer.Settings.LayerEffect;
                var effect = settings?.Resolve();
                if (effect == null) return null;
                result = Fx.RenderLiveEffect(effect, Px.Get(layer.Bmp), width, height, settings.Values);
                if (result == null) return null;
            }
            var bitmap = Px.Make(width, height);
            try { Px.Set(bitmap, result); return bitmap; }
            catch { bitmap.Dispose(); throw; }
        }

        private static void DrawLayer(Bitmap dest, Layer layer, int w, int h) =>
            DrawLayer(dest, layer, new Rectangle(0, 0, w, h));

        private static void DrawLayer(Bitmap dest, Layer layer, Rectangle region)
        {
            if (layer.Blend != BlendMode.Normal || layer.HasEnabledRasterMask) { BlendOnto(dest, layer, region: region); return; }
            DrawNormalLayer(dest, layer, region);
        }

        private static void DrawNormalLayer(Bitmap dest, Layer layer, Rectangle rect)
        {
            using var g = Graphics.FromImage(dest);
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            if (layer.Opacity >= .999f) g.DrawImage(layer.Bmp, rect, rect, GraphicsUnit.Pixel);
            else
            {
                using var attrs = new ImageAttributes();
                var matrix = new ColorMatrix { Matrix33 = layer.Opacity };
                attrs.SetColorMatrix(matrix);
                g.DrawImage(layer.Bmp, rect, rect.X, rect.Y, rect.Width, rect.Height, GraphicsUnit.Pixel, attrs);
            }
        }

        private static void ApplyAdjustment(Bitmap dest, Layer layer, int w, int h, bool keepAlpha)
        {
            var adjustment = layer.Settings.Adjustment;
            var effect = adjustment.Resolve();
            if (effect == null) return;
            var original = Px.Get(dest);
            var result = Fx.RenderLiveEffect(effect, original, w, h, adjustment.Values);
            if (result == null) return;
            int opacity = (int)(255 * layer.Opacity + .5f);
            var mask = layer.HasEnabledRasterMask ? layer.RasterMask : null;
            for (int i = 0; i < result.Length; i++)
            {
                int coverage = mask == null ? opacity : (opacity * mask[i] + 127) / 255;
                if (coverage == 0 && mask != null) result[i] = original[i];
                else if (layer.Blend != BlendMode.Normal)
                    result[i] = LayerBlending.Composite(original[i], result[i], mask == null ? layer.Opacity : layer.Opacity * mask[i] / 255f, layer.Blend);
                else if (coverage != 255)
                    result[i] = Px.Lerp(original[i], result[i], coverage);
                if (keepAlpha) result[i] = Px.WithOriginalAlpha(original[i], result[i]);
            }
            Px.Set(dest, result);
        }

        internal static float BlendFn(BlendMode m, float b, float s)
        {
            switch (m)
            {
                case BlendMode.Multiply: return b * s;
                case BlendMode.Additive: return Math.Min(1, b + s);
                case BlendMode.ColorBurn: return s <= 0 ? 0 : 1 - Math.Min(1, (1 - b) / s);
                case BlendMode.ColorDodge: return s >= 1 ? 1 : Math.Min(1, b / (1 - s));
                case BlendMode.Overlay: return b < 0.5f ? 2 * b * s : 1 - 2 * (1 - b) * (1 - s);
                case BlendMode.Difference: return Math.Abs(b - s);
                case BlendMode.Negation: return 1 - Math.Abs(1 - b - s);
                case BlendMode.Lighten: return Math.Max(b, s);
                case BlendMode.Darken: return Math.Min(b, s);
                case BlendMode.Reflect: return s >= 1 ? 1 : Math.Min(1, b * b / (1 - s));
                case BlendMode.Glow: return b >= 1 ? 1 : Math.Min(1, s * s / (1 - b));
                case BlendMode.Screen: return b + s - b * s;
                case BlendMode.LinearBurn: return Math.Max(0, b + s - 1);
                case BlendMode.LinearLight: return Math.Clamp(b + 2 * s - 1, 0, 1);
                case BlendMode.PinLight: return s < .5f ? Math.Min(b, 2 * s) : Math.Max(b, 2 * s - 1);
                case BlendMode.VividLight: return s < .5f ? BlendFn(BlendMode.ColorBurn, b, 2*s) : BlendFn(BlendMode.ColorDodge, b, 2*s-1);
                case BlendMode.HardMix: return BlendFn(BlendMode.VividLight, b, s) < .5f ? 0 : 1;
                case BlendMode.Divide: return s <= 0 ? 1 : Math.Min(1, b / s);
                case BlendMode.SoftLight:
                    float d = b <= .25f ? ((16*b - 12)*b + 4)*b : MathF.Sqrt(b);
                    return s <= .5f ? b - (1-2*s)*b*(1-b) : b + (2*s-1)*(d-b);
                case BlendMode.Xor: return (((int)(b * 255)) ^ ((int)(s * 255))) / 255f;
                default: return s;
            }
        }

        private static unsafe void BlendOnto(Bitmap dst, Layer layer, bool keepAlpha = false, Rectangle? region = null)
        {
            var area = region ?? new Rectangle(Point.Empty, dst.Size);
            var source = layer.Bmp.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var dest = dst.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    var mask = layer.HasEnabledRasterMask ? layer.RasterMask : null;
                    int maskStride = layer.Bmp.Width;
                    void BlendRow(int y)
                    {
                        var input = (int*)((byte*)source.Scan0 + (long)y * source.Stride);
                        var output = (int*)((byte*)dest.Scan0 + (long)y * dest.Stride);
                        for (int x = 0; x < area.Width; x++)
                        {
                            int sourcePixel = input[x];
                            if (mask != null)
                                sourcePixel = Layer.MultiplyMaskAlpha(sourcePixel, mask[(area.Y + y) * maskStride + area.X + x]);
                            if ((sourcePixel >>> 24) == 0) continue;
                            int original = output[x];
                            if (!keepAlpha)
                                output[x] = LayerBlending.Composite(original, sourcePixel, layer.Opacity, layer.Blend);
                            else if ((original >>> 24) != 0)
                            {
                                int blended = LayerBlending.Composite(original | unchecked((int)0xFF000000),
                                    sourcePixel, layer.Opacity, layer.Blend);
                                output[x] = Px.WithOriginalAlpha(original, blended);
                            }
                        }
                    }
                    if ((long)area.Width * area.Height >= 1024 * 1024) Parallel.For(0, area.Height, BlendRow);
                    else for (int y = 0; y < area.Height; y++) BlendRow(y);
                }
                finally { dst.UnlockBits(dest); }
            }
            finally { layer.Bmp.UnlockBits(source); }
        }

        // ---- history
        Snapshot Take(string name)
        {
            var s = new Snapshot { Name = name, W = W, H = H, Cur = Cur, Mask = Mask, PrintProfile = PrintProfile, Ls = new List<LState>() };
            foreach (var l in Layers)
            {
                if (l.Ink != null)
                {
                    // Editable text/shape/adjustment explicitly replaces a raster ink layer.
                    if (l.Settings.Text != null || l.Settings.Shape != null || l.Settings.Adjustment != null || l.Settings.ComicPanels != null || l.Settings.VectorInk != null)
                    {
                        l.Ink = null;
                        l.Dirty = true;
                    }
                    else if (l.Dirty)
                    {
                        l.Ink = CompactInkRaster.FromProjection(l.Bmp, l.Ink.Depth,
                            l.HasClippedCoverage ? 0xFFFFFF : l.Ink.InkRgb, reuse: l.Ink,
                            lightness: l.HasClippedCoverage);
                        if (l.Ink.ProjectOnto(l.Bmp)) InvalidateComposite();
                        l.Dirty = false;
                        l.Frozen = null; // The compact snapshot owns coverage, not a 32-bit copy.
                    }
                }
                if (l.HasClippedCoverage)
                {
                    if (l.Ink?.Depth != 8)
                        l.Settings = l.Settings with { Clipped = false, ClippedCoverage = ClippedCoverage.None };
                    else if (!l.Settings.Clipped)
                        l.Settings = l.Settings with { Clipped = true };
                }
                s.Ls.Add(new LState { Img = l.Ink == null ? l.Freeze() : null, Ink = l.Ink, Name = l.Name, Vis = l.Visible, Op = l.Opacity, Bl = l.Blend, Settings = l.Settings, EditIdentity = l.EditIdentity, RasterMask = l.RasterMask, RasterMaskEnabled = l.RasterMaskEnabled });
            }
            return s;
        }

        public void Commit(string name, bool pixels = true, bool selectionOnly = false,
            bool preserveLayerAlpha = true, bool keepText = false, bool brushRegionsTracked = false)
        {
            if (!brushRegionsTracked) InvalidateComposite();
            if (pixels && Cur < Layers.Count)
            {
                var layer = Layers[Cur];
                if (preserveLayerAlpha && layer.Settings.AlphaLock)
                {
                    var frozenInk = layer.Ink;
                    if (frozenInk != null && frozenInk.Fits(layer.Bmp))
                    {
                        var result = Px.Get(layer.Bmp);
                        for (int i = 0; i < result.Length; i++)
                            result[i] = Px.WithOriginalAlpha(frozenInk.PixelAt(i), result[i]);
                        Px.Set(layer.Bmp, result);
                    }
                    else if (layer.Frozen != null && layer.Frozen.Width == W && layer.Frozen.Height == H)
                    {
                        var original = Px.Get(layer.Frozen);
                        var result = Px.Get(layer.Bmp);
                        for (int i = 0; i < result.Length; i++) result[i] = Px.WithOriginalAlpha(original[i], result[i]);
                        Px.Set(layer.Bmp, result);
                    }
                }
                if (!keepText && (layer.Settings.Text != null || layer.Settings.Shape != null || layer.Settings.ComicPanels != null || layer.Settings.VectorInk != null))
                    layer.Settings = layer.Settings with { Text = null, Shape = null, ComicPanels = null, VectorInk = null };
                layer.Dirty = true;
            }
            var discarded = new List<Snapshot>();
            var snapshot = Take(name);
            snapshot.Revision = selectionOnly && HI >= 0 ? Hist[HI].Revision : nextRevision++;
            if (HI < Hist.Count - 1)
            {
                discarded.AddRange(Hist.GetRange(HI + 1, Hist.Count - HI - 1));
                Hist.RemoveRange(HI + 1, Hist.Count - HI - 1);
            }
            Hist.Add(snapshot);
            TrimHistory(discarded);
            HI = Hist.Count - 1;
            if (discarded.Count > 0)
            {
                var retained = new HashSet<Bitmap>();
                foreach (var state in Hist)
                    foreach (var layer in state.Ls) retained.Add(layer.Img);
                foreach (var state in discarded)
                    foreach (var layer in state.Ls)
                        if (layer.Img != null && retained.Add(layer.Img)) layer.Img.Dispose();
            }
            if (!selectionOnly)
            {
                if (snapshot.Revision > 0) Timelapse.RecordEditTime();
                Timelapse.Capture(this);
            }
            Changed?.Invoke();
        }

        void TrimHistory(List<Snapshot> discarded)
        {
            const long bitmapBudget = 1024L * 1024 * 1024;
            var seen = new HashSet<Bitmap>();
            var masksSeen = new HashSet<byte[]>();
            var inkSeen = new HashSet<object>();
            var profilesSeen = new HashSet<CmykPrintProfile>();
            long bytes = 0;
            int oldest = Hist.Count - 1;
            for (; oldest >= 0 && Hist.Count - oldest <= 60; oldest--)
            {
                if (Hist[oldest].PrintProfile is { } profile && profilesSeen.Add(profile)) bytes += profile.Data.Length;
                foreach (var layer in Hist[oldest].Ls)
                {
                    if (layer.Img != null && seen.Add(layer.Img)) bytes += (long)layer.Img.Width * layer.Img.Height * 4;
                    if (layer.Ink is { } ink && inkSeen.Add(ink.StorageIdentity)) bytes += ink.ByteCount;
                    if (layer.RasterMask != null && masksSeen.Add(layer.RasterMask)) bytes += layer.RasterMask.LongLength;
                }
                if (bytes > bitmapBudget && Hist.Count - oldest > 2) break;
            }
            int removeCount = oldest + 1;
            if (removeCount <= 0) return;
            discarded.AddRange(Hist.GetRange(0, removeCount));
            Hist.RemoveRange(0, removeCount);
        }

        public void Dispose()
        {
            var images = new HashSet<Bitmap>();
            foreach (var layer in Layers)
            {
                images.Add(layer.Bmp);
                if (layer.Frozen != null) images.Add(layer.Frozen);
            }
            foreach (var state in Hist)
                foreach (var layer in state.Ls) if (layer.Img != null) images.Add(layer.Img);
            foreach (var img in images) img.Dispose();
            comp?.Dispose();
            ol?.Dispose();
            Layers.Clear();
            Hist.Clear();
            Changed = null;
        }

        void Restore(Snapshot s)
        {
            foreach (var layer in Layers) layer.Bmp.Dispose();
            W = s.W; H = s.H; Mask = s.Mask; PrintProfile = s.PrintProfile; Layers = new List<Layer>();
            foreach (var ls in s.Ls)
                Layers.Add(new Layer(ls.Ink?.Project() ?? Px.Clone(ls.Img), ls.Name) { Ink = ls.Ink, Visible = ls.Vis, Opacity = ls.Op, Blend = ls.Bl, Frozen = ls.Img, Dirty = false, Settings = ls.Settings ?? new LayerSettings(), EditIdentity = ls.EditIdentity, RasterMask = ls.RasterMask, RasterMaskEnabled = ls.RasterMaskEnabled });
            Cur = Math.Max(0, Math.Min(s.Cur, Layers.Count - 1)); InvalidateComposite();
            if (Changed != null) Changed();
        }

        public void Goto(int i)
        {
            if (i < 0 || i >= Hist.Count || i == HI) return;
            bool imageChanged = Hist[i].Revision != Hist[HI].Revision;
            HI = i;
            Restore(Hist[i]);
            if (imageChanged)
            {
                Timelapse.RecordEditTime();
                Timelapse.Capture(this);
            }
        }
        public void Undo() { Goto(HI - 1); }
        public void Redo() { Goto(HI + 1); }

        // ---- selection
        public byte[] MaskFromPath(GraphicsPath p, bool aa)
        {
            using (var b = Px.Make(W, H))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = aa ? SmoothingMode.AntiAlias : SmoothingMode.None;
                    using (var br = new SolidBrush(Color.White)) g.FillPath(br, p);
                }
                var px = Px.Get(b); var m = new byte[px.Length];
                for (int i = 0; i < m.Length; i++) m[i] = (byte)((px[i] >> 24) & 255);
                return m;
            }
        }

        public void SetSelection(byte[] nm, SelMode m)
        {
            if (m == SelMode.Replace || (Mask == null && m != SelMode.Subtract)) { Mask = nm; }
            else
            {
                var old = Mask; var r = new byte[nm.Length];
                for (int i = 0; i < r.Length; i++)
                {
                    int o = old == null ? 255 : old[i], n = nm[i], v;
                    switch (m)
                    {
                        case SelMode.Add: v = Math.Max(o, n); break;
                        case SelMode.Subtract: v = o * (255 - n) / 255; break;
                        case SelMode.Intersect: v = Math.Min(o, n); break;
                        default: v = Math.Abs(o - n); break;
                    }
                    r[i] = (byte)v;
                }
                Mask = r;
            }
            if (Mask != null) { bool any = false; foreach (var b in Mask) if (b > 0) { any = true; break; } if (!any) Mask = null; }
        }

        public void SelectAll() { Mask = new byte[W * H]; for (int i = 0; i < Mask.Length; i++) Mask[i] = 255; }
        public void InvertSelection()
        {
            if (Mask == null) { SelectAll(); return; }
            var n = new byte[Mask.Length]; for (int i = 0; i < n.Length; i++) n[i] = (byte)(255 - Mask[i]);
            Mask = n; bool any = false; foreach (var b in Mask) if (b > 0) { any = true; break; } if (!any) Mask = null;
        }

        public Rectangle SelBounds()
        {
            if (Mask == null) return new Rectangle(0, 0, W, H);
            int x0 = W, y0 = H, x1 = -1, y1 = -1;
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
                    if (Mask[y * W + x] > 0) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
        }

        public GraphicsPath Outline()
        {
            if (Mask == null) return null;
            if (olFor != Mask)
            {
                if (ol != null) ol.Dispose();
                var p = new GraphicsPath(); var m = Mask; int w = W, h = H;
                bool In(int x, int y) { return x >= 0 && y >= 0 && x < w && y < h && m[y * w + x] >= 128; }
                for (int y = 0; y <= h; y++)
                {
                    int x = 0;
                    while (x < w)
                    {
                        if (In(x, y - 1) != In(x, y)) { int s = x; while (x < w && In(x, y - 1) != In(x, y)) x++; p.StartFigure(); p.AddLine(s, y, x, y); }
                        else x++;
                    }
                }
                for (int x = 0; x <= w; x++)
                {
                    int y = 0;
                    while (y < h)
                    {
                        if (In(x - 1, y) != In(x, y)) { int s = y; while (y < h && In(x - 1, y) != In(x, y)) y++; p.StartFigure(); p.AddLine(x, s, x, y); }
                        else y++;
                    }
                }
                ol = p; olFor = Mask;
            }
            return ol;
        }

        /// <summary>Restores pixels outside the selection from a backup (limits painting to the selection).</summary>
        public void ClipRestore(int[] bk, Rectangle r)
        {
            if (Mask == null) return;
            r = Rectangle.Intersect(r, new Rectangle(0, 0, W, H)); if (r.IsEmpty) return;
            var row = new int[r.Width];
            var bitmap = Active.Bmp;
            var bd = bitmap.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < r.Height; y++)
                {
                    IntPtr p = bd.Scan0 + y * bd.Stride;
                    Marshal.Copy(p, row, 0, r.Width);
                    for (int x = 0; x < r.Width; x++)
                    {
                        int i = (r.Y + y) * W + r.X + x, m = Mask[i];
                        if (m == 255) continue;
                        row[x] = m == 0 ? bk[i] : Px.Lerp(bk[i], row[x], m);
                    }
                    Marshal.Copy(row, 0, p, r.Width);
                }
            }
            finally { bitmap.UnlockBits(bd); }
        }

        public int[] ApplyMask(int[] orig, int[] res)
        {
            if (Mask == null) return res;
            for (int i = 0; i < res.Length; i++) { int m = Mask[i]; if (m == 255) continue; res[i] = m == 0 ? orig[i] : Px.Lerp(orig[i], res[i], m); }
            return res;
        }

        // ---- layer operations
        public void AddLayer(bool commit = true)
        {
            var parent = Active.Settings;
            Layers.Insert(Cur + 1, new Layer(W, H, "Layer " + (Layers.Count + 1))
            {
                Settings = new LayerSettings(FolderId: parent.FolderId, FolderName: parent.FolderName)
            });
            Cur++;
            if (commit) Commit("Add New Layer");
        }
        public void DeleteLayer() { if (Layers.Count < 2) return; Active.Bmp.Dispose(); Layers.RemoveAt(Cur); Cur = Math.Max(0, Cur - 1); Commit("Delete Layer"); }
        public void DuplicateLayer()
        {
            var s = Active; var n = new Layer(Px.Clone(s.Bmp), s.Name + " copy") { Visible = s.Visible, Opacity = s.Opacity, Blend = s.Blend, Settings = s.Settings with { FloodReference = false, FloodReferenceFolder = false }, RasterMask = s.RasterMask, RasterMaskEnabled = s.RasterMaskEnabled, Ink = s.Ink };
            Layers.Insert(Cur + 1, n); Cur++; Commit("Duplicate Layer", keepText: true);
        }
        public void MoveLayer(int dir)
        {
            int n = Cur + dir; if (n < 0 || n >= Layers.Count) return;
            if (Layers[n].Settings.FolderId != Layers[Cur].Settings.FolderId) return;
            var t = Layers[Cur]; Layers[Cur] = Layers[n]; Layers[n] = t; Cur = n; Commit(dir > 0 ? "Move Layer Up" : "Move Layer Down", false);
        }
        public void MergeDown()
        {
            if (Cur < 1) return;
            var bottom = Layers[Cur - 1];
            var top = Active;
            // The control may belong to a wider clip chain. Pairwise merging
            // cannot bake it safely; flatten a copy to preserve the rendered result.
            if (top.Settings.Draft != bottom.Settings.Draft || top.HasClippedCoverage || bottom.HasClippedCoverage) return;
            var first = bottom.View(bottom.Bmp);
            first.Settings = first.Settings with { Clipped = false };
            var bmp = Compose(new[] { first, top }, W, H);
            bottom.Bmp.Dispose();
            top.Bmp.Dispose();
            Layers[Cur - 1] = new Layer(bmp, bottom.Name)
            {
                Settings = (bottom.Settings with
                {
                    Adjustment = null, Text = null, Shape = null, ComicPanels = null,
                    VectorInk = null, LayerEffect = null, EffectStack = null
                }).DropArtwork()
            };
            Layers.RemoveAt(Cur);
            Cur--;
            Commit("Merge Layer Down", preserveLayerAlpha: false);
        }
        public void Flatten()
        {
            if (Layers.Count < 2) return;
            var bmp = CopyExportComposite(); foreach (var layer in Layers) layer.Bmp.Dispose(); Layers = new List<Layer> { new Layer(bmp, "Background") }; Cur = 0; Commit("Flatten");
        }
        static byte[] RemappedRasterMask(Layer layer, int nw, int nh, Func<int, int, (int X, int Y)> oldPoint)
        {
            if (layer.RasterMask == null) return null;
            var oldMask = layer.RasterMask;
            int w = layer.Bmp.Width, h = layer.Bmp.Height;
            var result = new byte[checked(nw * nh)];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    var (ox, oy) = oldPoint(x, y);
                    result[y * nw + x] = (uint)ox < (uint)w && (uint)oy < (uint)h ? oldMask[oy * w + ox] : (byte)255;
                }
            return result;
        }

        static void RemapRasterMask(Layer layer, int width, int height, Func<int, int, (int X, int Y)> oldPoint) =>
            layer.RasterMask = RemappedRasterMask(layer, width, height, oldPoint);

        internal static byte[] OffsetRasterMask(Layer layer, int dx, int dy) =>
            RemappedRasterMask(layer, layer.Bmp.Width, layer.Bmp.Height, (x, y) => (x - dx, y - dy));

        static void FlipRasterMask(Layer layer, bool horizontal)
        {
            int w = layer.Bmp.Width, h = layer.Bmp.Height;
            RemapRasterMask(layer, w, h, (x, y) => horizontal ? (w - 1 - x, y) : (x, h - 1 - y));
            if (layer.Settings.HasArtworkFrame)
                layer.Settings = layer.Settings.MapArtwork((x, y) => horizontal ? (w - x, y) : (x, h - y));
        }

        public void FlipLayer(bool horizontal)
        {
            FlipRasterMask(Active, horizontal);
            Active.Bmp.RotateFlip(horizontal ? RotateFlipType.RotateNoneFlipX : RotateFlipType.RotateNoneFlipY);
            Touch(); Commit(horizontal ? "Flip Layer Horizontal" : "Flip Layer Vertical", preserveLayerAlpha: false);
        }

        // ---- image operations
        public void FlipImage(bool horizontal)
        {
            foreach (var l in Layers)
            {
                FlipRasterMask(l, horizontal);
                l.Bmp.RotateFlip(horizontal ? RotateFlipType.RotateNoneFlipX : RotateFlipType.RotateNoneFlipY);
            }
            Mask = null; TouchAll(); Commit(horizontal ? "Flip Horizontal" : "Flip Vertical");
        }
        public void Rotate(int deg)
        {
            var t = deg == 90 ? RotateFlipType.Rotate90FlipNone : deg == 180 ? RotateFlipType.Rotate180FlipNone : RotateFlipType.Rotate270FlipNone;
            foreach (var l in Layers)
            {
                RemapRasterMask(l, deg == 180 ? W : H, deg == 180 ? H : W,
                    (x, y) => deg == 90 ? (y, H - 1 - x) : deg == 180 ? (W - 1 - x, H - 1 - y) : (W - 1 - y, x));
                if (l.Settings.HasArtworkFrame)
                    l.Settings = l.Settings.MapArtwork((x, y) => deg == 90 ? (H - y, x) :
                        deg == 180 ? (W - x, H - y) : (y, W - x));
                l.Bmp.RotateFlip(t);
            }
            if (deg != 180) { int x = W; W = H; H = x; }
            Mask = null; TouchAll(); Commit("Rotate " + (deg == 270 ? "90° Left" : deg == 90 ? "90° Right" : "180°"));
        }
        public void Resize(int nw, int nh, InterpolationMode sampling = InterpolationMode.HighQualityBicubic)
        {
            foreach (var l in Layers)
            {
                var n = Px.Make(nw, nh);
                using (var g = Graphics.FromImage(n))
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode = sampling; g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(l.Bmp, new Rectangle(0, 0, nw, nh), 0, 0, l.Bmp.Width, l.Bmp.Height, GraphicsUnit.Pixel, ia);
                }
                RemapRasterMask(l, nw, nh, (x, y) => ((int)(((long)x * 2 + 1) * W / (2L * nw)), (int)(((long)y * 2 + 1) * H / (2L * nh))));
                if (l.Settings.HasArtworkFrame)
                    l.Settings = l.Settings.MapArtwork((x, y) => (x * nw / W, y * nh / H));
                l.Bmp.Dispose(); l.Bmp = n;
            }
            W = nw; H = nh; Mask = null; TouchAll(); Commit("Resize Image");
        }
        public void CanvasSize(int nw, int nh, int ax, int ay, bool commit = true)
        {
            int ox = (nw - W) * ax / 2, oy = (nh - H) * ay / 2;
            foreach (var l in Layers)
            {
                var n = Px.Make(nw, nh);
                using (var g = Graphics.FromImage(n)) g.DrawImage(l.Bmp, ox, oy, W, H);
                RemapRasterMask(l, nw, nh, (x, y) => (x - ox, y - oy));
                if (l.Settings.HasArtworkFrame)
                    l.Settings = l.Settings.MapArtwork((x, y) => (x + ox, y + oy));
                l.Bmp.Dispose(); l.Bmp = n;
            }
            W = nw; H = nh; Mask = null; TouchAll(); if (commit) Commit("Canvas Size");
        }
        public bool CropToSelection()
        {
            if (Mask == null) return false;
            var r = SelBounds(); if (r.IsEmpty) return false;
            foreach (var l in Layers)
            {
                var n = Px.Make(r.Width, r.Height);
                using (var g = Graphics.FromImage(n)) { g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(l.Bmp, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel); }
                var px = Px.Get(n);
                bool irregular = false;
                for (int y = 0; y < r.Height; y++) for (int x = 0; x < r.Width; x++)
                {
                    if (Mask[(r.Y + y) * W + r.X + x] != 0) continue;
                    px[y * r.Width + x] = 0;
                    irregular = true;
                }
                RemapRasterMask(l, r.Width, r.Height, (x, y) => (x + r.X, y + r.Y));
                if (l.Settings.HasArtworkFrame)
                    l.Settings = irregular ? l.Settings.DropArtwork() :
                        l.Settings.MapArtwork((x, y) => (x - r.X, y - r.Y));
                Px.Set(n, px); l.Bmp.Dispose(); l.Bmp = n;
            }
            W = r.Width; H = r.Height; Mask = null; TouchAll(); Commit("Crop to Selection"); return true;
        }
    }

    // ---------------------------------------------------------------- effects & adjustments
    public class Param { public string Name; public double Min, Max, Def; public bool Int = true; public bool Color; public int ColorSlot; public string[] Choices; }
    public class Effect
    {
        public string Name, Cat, Special; public Param[] Ps = new Param[0];
        public Func<int[], int, int, double[], int[]> Run;
        internal string PluginEffectId, PluginPackageId, PluginKind, Description;
        internal Func<int[], int, int, double[], int, int[]> RunSeeded;
        internal bool SupportsLiveLayers = true;
        internal bool OwnsSelection;
        internal bool DrawsOnEmptyLayer;
        internal string Key => PluginEffectId ?? Name;
    }

    public static partial class Fx
    {
        [ThreadStatic]
        private static CancellationToken renderCancellation;
        [ThreadStatic]
        private static byte[] renderSelection;

        internal static IEnumerable<Effect> AllEffects => Adjust.Concat(Effects).Concat(PluginHost.Effects);

        internal static Effect FindEffect(string name) => AllEffects
            .FirstOrDefault(fx => fx.Run != null && string.Equals(fx.Key, name, StringComparison.OrdinalIgnoreCase));

        internal static CancellationToken RenderCancellation => renderCancellation;

        internal static int[] RenderLiveEffect(Effect effect, int[] source, int width, int height, double[] values)
        {
            if (effect.PluginEffectId == null) return effect.Run(source, width, height, values);
            if (!effect.SupportsLiveLayers || values == null || values.Length != effect.Ps.Length) return null;
            for (int i = 0; i < values.Length; i++)
                if (!IsValidParameter(effect.Ps[i], values[i])) return null;
            try { return RenderEffect(effect, source, width, height, values, null, default); }
            catch (PluginRenderException) { return null; }
        }

        private static int[] FilmGrain(int[] source, int width, int height, double[] values, Random random)
        {
            var result = new int[source.Length];
            double grain = values[0] / 100.0 * 60, vignette = values[1] / 100.0;
            double cx = width / 2.0, cy = height / 2.0, radius = Math.Sqrt(cx * cx + cy * cy);
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int pixel = source[y * width + x];
                double noise = (random.NextDouble() - .5) * grain;
                double t = Math.Min(1, Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius);
                double factor = 1 - vignette * t * t;
                result[y * width + x] = Pk(A(pixel), (R(pixel) + noise) * factor,
                    (G(pixel) + noise) * factor, (B(pixel) + noise) * factor);
            }
            return result;
        }

        internal static bool IsValidParameter(Param parameter, double value) =>
            double.IsFinite(value) && value >= parameter.Min && value <= parameter.Max &&
            (!parameter.Int || value == Math.Truncate(value));

        internal static void CheckRenderCancellation() => renderCancellation.ThrowIfCancellationRequested();

        internal static int[] RenderEffect(Effect effect, int[] source, int width, int height,
            double[] values, byte[] mask, CancellationToken cancellation)
        {
            var previous = renderCancellation;
            var previousSelection = renderSelection;
            renderCancellation = cancellation;
            renderSelection = mask;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                var result = effect.Run(source, width, height, values);
                cancellation.ThrowIfCancellationRequested();
                if (mask != null && !effect.OwnsSelection)
                {
                    for (int i = 0; i < mask.Length; i++)
                    {
                        if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                        if (mask[i] != 255)
                            result[i] = effect.Cat == "Denpa" ? DenpaMixSelection(source[i], result[i], mask[i])
                                : Px.Lerp(source[i], result[i], mask[i]);
                    }
                }
                return result;
            }
            finally
            {
                renderCancellation = previous;
                renderSelection = previousSelection;
            }
        }

        private static void RenderRows(int width, int height, Action<int, int> render)
        {
            var cancellation = renderCancellation;
            if ((long)width * height < 65536 || height < 8)
            {
                cancellation.ThrowIfCancellationRequested();
                render(0, height);
                return;
            }

            const int rowsPerBatch = 8;
            Parallel.For(0, (height + rowsPerBatch - 1) / rowsPerBatch,
                new ParallelOptions { CancellationToken = cancellation }, batch =>
                {
                    int start = batch * rowsPerBatch;
                    var previous = renderCancellation;
                    renderCancellation = cancellation;
                    try { render(start, Math.Min(start + rowsPerBatch, height)); }
                    finally { renderCancellation = previous; }
                });
        }

        const int AM = unchecked((int)0xFF000000);
        static int A(int c) { return (c >> 24) & 255; }
        static int R(int c) { return (c >> 16) & 255; }
        static int G(int c) { return (c >> 8) & 255; }
        static int B(int c) { return c & 255; }
        static int Cl(double v) { return v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5); }
        static int Pk(int a, double r, double g, double b) { return (a << 24) | (Cl(r) << 16) | (Cl(g) << 8) | Cl(b); }
        static int Pk(long a, double r, double g, double b) => Pk((int)a, r, g, b);
        static int Cp(int v, int max) { return v < 0 ? 0 : v >= max ? max - 1 : v; }
        static int[] Map(int[] s, Func<int, int> f) { var d = new int[s.Length]; for (int i = 0; i < s.Length; i++) d[i] = f(s[i]); return d; }
        static double Lm(int c) { return 0.299 * R(c) + 0.587 * G(c) + 0.114 * B(c); }
        static Param P(string n, double min, double max, double def, bool isInt = true) { return new Param { Name = n, Min = min, Max = max, Def = def, Int = isInt }; }

        static void ToHsl(int c, out double h, out double s, out double l)
        {
            double r = R(c) / 255.0, g = G(c) / 255.0, b = B(c) / 255.0;
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)); l = (mx + mn) / 2; double d = mx - mn;
            if (d < 1e-9) { h = 0; s = 0; return; }
            s = l > 0.5 ? d / (2 - mx - mn) : d / (mx + mn);
            if (mx == r) h = (g - b) / d + (g < b ? 6 : 0); else if (mx == g) h = (b - r) / d + 2; else h = (r - g) / d + 4;
            h *= 60;
        }

        public static int FromHsl(double h, double s, double l)
        {
            h = (((h % 360) + 360) % 360) / 360;
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            double Hue(double t)
            {
                if (t < 0) t += 1; if (t > 1) t -= 1;
                if (t < 1.0 / 6) return p + (q - p) * 6 * t; if (t < 0.5) return q;
                if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6; return p;
            }
            return AM | (Cl(Hue(h + 1.0 / 3) * 255) << 16) | (Cl(Hue(h) * 255) << 8) | Cl(Hue(h - 1.0 / 3) * 255);
        }

        public static int[] Blur(int[] s, int w, int h, int r)
        {
            if (r <= 0) return (int[])s.Clone();
            int bw = Math.Max(1, (int)(r * 0.6));
            var accelerated = GpuEffects.TryBlur(s, w, h, bw, BlurKernel.Gaussian);
            return accelerated ?? BlurCpu(s, w, h, bw);
        }

        private static int[] BlurCpu(int[] s, int w, int h, int bw)
        {
            int n = w * h;
            var ch = new float[4][]; for (int c = 0; c < 4; c++) ch[c] = new float[n];
            for (int i = 0; i < n; i++)
            {
                float a = A(s[i]) / 255f; ch[0][i] = A(s[i]); ch[1][i] = R(s[i]) * a; ch[2][i] = G(s[i]) * a; ch[3][i] = B(s[i]) * a;
            }
            var tmp = new float[n];
            for (int c = 0; c < 4; c++)
                for (int pass = 0; pass < 3; pass++)
                {
                    CheckRenderCancellation();
                    var a = ch[c]; float k = 1f / (2 * bw + 1);
                    for (int y = 0; y < h; y++)
                    {
                        int row = y * w; float sum = 0;
                        for (int j = -bw; j <= bw; j++) sum += a[row + Math.Max(0, Math.Min(w - 1, j))];
                        for (int x = 0; x < w; x++) { tmp[row + x] = sum * k; sum += a[row + Math.Min(x + bw + 1, w - 1)] - a[row + Math.Max(x - bw, 0)]; }
                    }
                    for (int x = 0; x < w; x++)
                    {
                        float sum = 0;
                        for (int j = -bw; j <= bw; j++) sum += tmp[Math.Max(0, Math.Min(h - 1, j)) * w + x];
                        for (int y = 0; y < h; y++) { a[y * w + x] = sum * k; sum += tmp[Math.Min(y + bw + 1, h - 1) * w + x] - tmp[Math.Max(y - bw, 0) * w + x]; }
                    }
                }
            var d = new int[n];
            for (int i = 0; i < n; i++)
            {
                double a = ch[0][i]; if (a < 0.5) { d[i] = 0; continue; }
                double af = a / 255.0; d[i] = Pk((int)(a + 0.5), ch[1][i] / af, ch[2][i] / af, ch[3][i] / af);
            }
            return d;
        }

        public static readonly Effect[] Adjust =
        {
            new Effect { Name = "Black and White", Run = (s, w, h, p) => Map(s, c => { double l = Lm(c); return Pk(A(c), l, l, l); }) },
            new Effect { Name = "Sepia", Run = (s, w, h, p) => Map(s, c => { double r = R(c), g = G(c), b = B(c);
                return Pk(A(c), .393 * r + .769 * g + .189 * b, .349 * r + .686 * g + .168 * b, .272 * r + .534 * g + .131 * b); }) },
            new Effect { Name = "Invert Colors", Run = (s, w, h, p) => Map(s, c => (c & AM) | (~c & 0xFFFFFF)) },
            new Effect { Name = "Brightness / Contrast", Ps = new[] { P("Brightness", -100, 100, 0), P("Contrast", -100, 100, 0) },
                Run = (s, w, h, p) => { double br = p[0] * 2.55, ct = p[1] * 2.55, f = (259 * (ct + 255)) / (255 * (259 - ct));
                    return Map(s, c => Pk(A(c), f * (R(c) - 128) + 128 + br, f * (G(c) - 128) + 128 + br, f * (B(c) - 128) + 128 + br)); } },
            new Effect { Name = "Hue / Saturation", Ps = new[] { P("Hue", -180, 180, 0), P("Saturation", 0, 200, 100), P("Lightness", -100, 100, 0) },
                Run = (s, w, h, p) => Map(s, c => { double hh, ss, ll; ToHsl(c, out hh, out ss, out ll);
                    hh += p[0]; ss = Math.Min(1, ss * p[1] / 100); ll = p[2] > 0 ? ll + (1 - ll) * p[2] / 100 : ll * (1 + p[2] / 100);
                    return (c & AM) | (FromHsl(hh, ss, ll) & 0xFFFFFF); }) },
            new Effect { Name = "Levels", Ps = new[] { P("Input black", 0, 254, 0), P("Input white", 1, 255, 255), P("Gamma", 0.1, 5, 1, false) },
                Run = (s, w, h, p) => { var lut = new int[256]; double ib = p[0], iw = Math.Max(ib + 1, p[1]);
                    for (int i = 0; i < 256; i++) lut[i] = Cl(255 * Math.Pow(Math.Max(0, Math.Min(1, (i - ib) / (iw - ib))), 1 / p[2]));
                    return Map(s, c => (c & AM) | (lut[R(c)] << 16) | (lut[G(c)] << 8) | lut[B(c)]); } },
            new Effect { Name = "White Balance", Ps = new[] {
                Choice("Neutral reference", 0, "None (manual)", "Use sample below"),
                Ink("Neutral sample (foreground)", 0x808080, 1),
                P("Temperature (cool / warm)", -100, 100, 0), P("Tint (green / magenta)", -100, 100, 0),
                P("Strength %", 0, 100, 100) }, Run = ApplyPhotoWhiteBalance },
            new Effect { Name = "Posterize", Ps = new[] { P("Levels", 2, 64, 16) },
                Run = (s, w, h, p) => { double n = p[0] - 1; Func<int, int> q = v => Cl(Math.Round(v / 255.0 * n) * 255.0 / n);
                    return Map(s, c => (c & AM) | (q(R(c)) << 16) | (q(G(c)) << 8) | q(B(c))); } },
        };

        static Effect[] CoreEffects() => new[]
        {
            new Effect { Name = "Drop Shadow", Cat = "Object",
                Ps = new[] { P("Offset X", -80, 80, 8), P("Offset Y", -80, 80, 8), P("Blur radius", 0, 40, 9), P("Opacity %", 0, 100, 70) },
                Run = (s, w, h, p) => ObjectShadow(s, w, h, (int)p[0], (int)p[1], (int)p[2], p[3] / 100, false) },
            new Effect { Name = "Inner Shadow", Cat = "Object",
                Ps = new[] { P("Offset X", -80, 80, 5), P("Offset Y", -80, 80, 5), P("Blur radius", 0, 40, 7), P("Opacity %", 0, 100, 65) },
                Run = (s, w, h, p) => ObjectShadow(s, w, h, (int)p[0], (int)p[1], (int)p[2], p[3] / 100, true) },
            new Effect { Name = "Outer Outline", Cat = "Object",
                Ps = new[] { P("Width", 1, 20, 3), P("Gray level", 0, 255, 0), P("Opacity %", 0, 100, 100) },
                Run = (s, w, h, p) => ObjectOutline(s, w, h, (int)p[0], (int)p[1], p[2] / 100) },
            new Effect { Name = "Feather Edges", Cat = "Object", Ps = new[] { P("Radius", 1, 40, 5) },
                Run = (s, w, h, p) => FeatherEdges(s, w, h, (int)p[0]) },
            new Effect { Name = "Alpha to Grayscale", Cat = "Object",
                Run = (s, w, h, p) => Map(s, c => Pk(255, A(c), A(c), A(c))) },
            new Effect { Name = "Grayscale to Alpha", Cat = "Object",
                Run = (s, w, h, p) => Map(s, c => Pk(Cl(Lm(c) * A(c) / 255), 255, 255, 255)) },
            new Effect { Name = "Gaussian Blur", Cat = "Blurs", Ps = new[] { P("Radius", 0, 100, 6) }, Run = (s, w, h, p) => Blur(s, w, h, (int)p[0]) },
            new Effect { Name = "Sharpen", Cat = "Photo", Ps = new[] { P("Amount", 1, 20, 5) },
                Run = (s, w, h, p) => { var bl = Blur(s, w, h, 2); double k = p[0] / 5.0; var d = new int[s.Length];
                    for (int i = 0; i < d.Length; i++) { int c = s[i], b = bl[i]; d[i] = Pk(A(c), R(c) + k * (R(c) - R(b)), G(c) + k * (G(c) - G(b)), B(c) + k * (B(c) - B(b))); } return d; } },
            new Effect { Name = "Vignette", Cat = "Photo", Ps = new[] { P("Amount", 0, 100, 70), P("Radius", 10, 200, 100) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double cx = w / 2.0, cy = h / 2.0, mx = Math.Sqrt(cx * cx + cy * cy) * p[1] / 100;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { double t = Math.Min(1, Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / mx);
                        double f = 1 - p[0] / 100 * t * t; int c = s[y * w + x]; d[y * w + x] = Pk(A(c), R(c) * f, G(c) * f, B(c) * f); } return d; } },
            new Effect { Name = "Pixelate", Cat = "Distort", Ps = new[] { P("Cell size", 1, 100, 8) },
                Run = (s, w, h, p) => { int cs = (int)p[0]; var d = new int[s.Length];
                    for (int by = 0; by < h; by += cs) for (int bx = 0; bx < w; bx += cs) {
                        long a = 0, r = 0, g = 0, b = 0; int n = 0, ye = Math.Min(h, by + cs), xe = Math.Min(w, bx + cs);
                        for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++) { int c = s[y * w + x]; a += A(c); r += R(c); g += G(c); b += B(c); n++; }
                        int avg = Pk((int)(a / n), r / n, g / n, b / n);
                        for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++) d[y * w + x] = avg; }
                    return d; } },
            new Effect { Name = "Add Noise", Cat = "Noise", Ps = new[] { P("Intensity", 0, 100, 40), P("Coverage", 0, 100, 100), P("Seed", 1, 999, 42) },
                Run = (s, w, h, p) => { var rnd = new Random((int)p[2]); Func<double> gauss = () => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
                    return Map(s, c => { if (rnd.NextDouble() * 100 > p[1]) return c; double m = gauss() * p[0];
                        return Pk(A(c), R(c) + m * 0.7 + gauss() * p[0] * 0.3, G(c) + m * 0.7 + gauss() * p[0] * 0.3, B(c) + m * 0.7 + gauss() * p[0] * 0.3); }); } },
            new Effect { Name = "Emboss", Cat = "Stylize", Ps = new[] { P("Angle", 0, 360, 45) },
                Run = (s, w, h, p) => { var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(s[i]);
                    double ang = p[0] * Math.PI / 180; int ox = (int)Math.Round(Math.Cos(ang)), oy = -(int)Math.Round(Math.Sin(ang)); var d = new int[s.Length];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { double v = 128 + L[Cp(y + oy, h) * w + Cp(x + ox, w)] - L[Cp(y - oy, h) * w + Cp(x - ox, w)]; d[y * w + x] = Pk(A(s[y * w + x]), v, v, v); }
                    return d; } },
            new Effect { Name = "Edge Detect", Cat = "Stylize",
                Run = (s, w, h, p) => { var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(s[i]); var d = new int[s.Length];
                    Func<int, int, double> l = (x, y) => L[Cp(y, h) * w + Cp(x, w)];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
                        double gx = l(x + 1, y - 1) + 2 * l(x + 1, y) + l(x + 1, y + 1) - l(x - 1, y - 1) - 2 * l(x - 1, y) - l(x - 1, y + 1);
                        double gy = l(x - 1, y + 1) + 2 * l(x, y + 1) + l(x + 1, y + 1) - l(x - 1, y - 1) - 2 * l(x, y - 1) - l(x + 1, y - 1);
                        double v = 255 - Math.Min(255, Math.Sqrt(gx * gx + gy * gy)); d[y * w + x] = Pk(A(s[y * w + x]), v, v, v); }
                    return d; } },

            // -------------------------------------------------- additional effects
            new Effect { Name = "Box Blur", Cat = "Blurs", Ps = new[] { P("Radius", 1, 100, 5) },
                Run = (s, w, h, p) => BoxBlur(s, w, h, (int)p[0]) },
            new Effect { Name = "Surface Blur", Cat = "Blurs", Ps = new[] { P("Radius", 1, 50, 8), P("Threshold", 1, 100, 20) },
                Run = (s, w, h, p) => SurfaceBlur(s, w, h, (int)p[0], (int)p[1]) },
            new Effect { Name = "Zoom Blur", Cat = "Blurs", Ps = new[] { P("Center %", 0, 100, 50), P("Strength", 1, 100, 25) },
                Run = (s, w, h, p) => ZoomBlur(s, w, h, p[0] / 100.0, (int)p[1]) },
            new Effect { Name = "Motion Blur", Cat = "Blurs", Ps = new[] { P("Angle", 0, 360, 0), P("Distance", 1, 100, 20) },
                Run = (s, w, h, p) => MotionBlur(s, w, h, p[0] * Math.PI / 180.0, (int)p[1]) },
            new Effect { Name = "Radial Blur", Cat = "Blurs", Ps = new[] { P("Amount", 1, 100, 30) },
                Run = (s, w, h, p) => RadialBlur(s, w, h, p[0]) },

            new Effect { Name = "Curves", Cat = "Photo", Ps = new[] { P("Midpoint", 10, 90, 50), P("Strength", -100, 100, 60) },
                Run = (s, w, h, p) => { var lut = CurveLut(p[0] / 100.0, p[1] / 100.0);
                    return Map(s, c => (c & AM) | (lut[R(c)] << 16) | (lut[G(c)] << 8) | lut[B(c)]); } },
            new Effect { Name = "Technicolor", Cat = "Photo", Ps = new[] { P("Strength", 0, 100, 75) },
                Run = (s, w, h, p) => { double k = p[0] / 100.0;
                    Func<double, double, double, double> tech = (inv, a, b) => { double t = inv * (a / 255.0) * (b / 255.0); return 255 - (t * (1 - k) + inv * k); };
                    return Map(s, c => { double r = R(c), g = G(c), b = B(c);
                        return Pk(A(c), tech(255 - r, g, b), tech(255 - g, r, b), tech(255 - b, r, g)); }); } },
            new Effect { Name = "High Contrast Black and White", Cat = "Photo", Ps = new[] { P("Contrast", 0, 100, 50) },
                Run = (s, w, h, p) => { double ct = p[0] * 2.55, f = (259 * (ct + 255)) / (255 * (259 - ct));
                    return Map(s, c => { double l = Lm(c); l = Cl(f * (l - 128) + 128); return Pk(A(c), l, l, l); }); } },
            new Effect { Name = "Old Time Photo", Cat = "Photo", Ps = new[] { P("Age", 0, 100, 60) },
                Run = (s, w, h, p) => { double k = p[0] / 100.0; double cx = w / 2.0, cy = h / 2.0, mr = Math.Sqrt(cx * cx + cy * cy);
                    var rnd = new Random(1337); var d = new int[s.Length];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            int c = s[y * w + x]; double r = R(c), g = G(c), b = B(c);
                            double t = Math.Min(1, Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / mr);
                            double sep = .393 * r + .769 * g + .189 * b, sep2 = .349 * r + .686 * g + .168 * b, sep3 = .272 * r + .534 * g + .131 * b;
                            double f = 1 - .55 * k * t * t;
                            double grain = (rnd.NextDouble() - .5) * 40 * k;
                            d[y * w + x] = Pk(A(c), (sep * .7 + r * .3) * f + grain, (sep2 * .7 + g * .3) * f + grain, (sep3 * .7 + b * .3) * f + grain);
                        }
                    return d; } },
            new Effect { Name = "Light Leak", Cat = "Photo", Ps = new[] { P("Intensity", 0, 100, 50), P("Angle", 0, 360, 45) },
                Run = (s, w, h, p) => { double k = p[0] / 100.0, ang = p[1] * Math.PI / 180.0;
                    double lx = .5 + .5 * Math.Cos(ang), ly = .5 - .5 * Math.Sin(ang); var d = new int[s.Length];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double dx = x / (double)w - lx, dy = y / (double)h - ly, t = Math.Min(1, Math.Sqrt(dx * dx + dy * dy));
                            double glow = (1 - t) * (1 - t) * k; int c = s[y * w + x];
                            d[y * w + x] = Pk(A(c), R(c) + (255 - R(c)) * glow, G(c) + (200 - G(c)) * glow * .8, B(c) + (140 - B(c)) * glow * .6);
                        }
                    return d; } },

            new Effect { Name = "Dithering", Cat = "Distort", Ps = new[] { P("Levels", 2, 64, 4) },
                Run = (s, w, h, p) => { int n = Math.Max(2, (int)p[0]) - 1; var d = new int[s.Length];
                    double errR = 0, errG = 0, errB = 0;
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            int i = y * w + x, c = s[i];
                            double r = Math.Max(0, Math.Min(255, R(c) + errR)), g = Math.Max(0, Math.Min(255, G(c) + errG)), b = Math.Max(0, Math.Min(255, B(c) + errB));
                            double qr = Math.Round(r / 255.0 * n) * 255.0 / n, qg = Math.Round(g / 255.0 * n) * 255.0 / n, qb = Math.Round(b / 255.0 * n) * 255.0 / n;
                            errR += r - qr; errG += g - qg; errB += b - qb;
                            d[i] = Pk(A(c), qr, qg, qb);
                        }
                    return d; } },
            new Effect { Name = "Polar Inversion", Cat = "Distort", Ps = new[] { P("Rotation", -180, 180, 0) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double cx = w / 2.0, cy = h / 2.0, mr = Math.Min(cx, cy), rot = p[0] * Math.PI / 180.0;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double dx = x - cx, dy = y - cy, r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dy, dx);
                            double nr = mr - (r / mr) * mr, nx = cx + nr * Math.Cos(a + rot), ny = cy + nr * Math.Sin(a + rot);
                            d[y * w + x] = s[Cp(y, h) * w + Cp(x, w)];
                            int sx = (int)Math.Round(nx), sy = (int)Math.Round(ny);
                            if (sx >= 0 && sx < w && sy >= 0 && sy < h) d[y * w + x] = s[sy * w + sx];
                        }
                    return d; } },
            new Effect { Name = "Twirl", Cat = "Distort", Ps = new[] { P("Angle", -180, 180, 90), P("Radius %", 5, 100, 60) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double cx = w / 2.0, cy = h / 2.0, R = Math.Min(cx, cy) * p[1] / 100.0, amp = p[0] * Math.PI / 180.0;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double dx = x - cx, dy = y - cy, r = Math.Sqrt(dx * dx + dy * dy); double a = 0;
                            if (r < R) a = amp * (R - r) / R;
                            double ca = Math.Cos(a), sa = Math.Sin(a), nx = cx + dx * ca - dy * sa, ny = cy + dx * sa + dy * ca;
                            int sx = (int)Math.Round(nx), sy = (int)Math.Round(ny);
                            d[y * w + x] = (sx >= 0 && sx < w && sy >= 0 && sy < h) ? s[sy * w + sx] : s[y * w + x];
                        }
                    return d; } },
            new Effect { Name = "Displacement", Cat = "Distort", Ps = new[] { P("Scale", 1, 100, 25), P("Tile size", 2, 100, 16) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; var rnd = new Random(42); int ts = Math.Max(2, (int)p[1]); double sc = p[0];
                    var ox = new int[(w / ts + 2) * (h / ts + 2)]; var oy = new int[ox.Length];
                    for (int i = 0; i < ox.Length; i++) { ox[i] = (int)((rnd.NextDouble() - .5) * 2 * sc); oy[i] = (int)((rnd.NextDouble() - .5) * 2 * sc); }
                    int gw = w / ts + 2;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            int gx0 = x / ts, gy0 = y / ts;
                            double fx = (x % ts) / (double)ts, fy = (y % ts) / (double)ts;
                            int i00 = gy0 * gw + gx0;
                            double dx = ox[i00] * (1 - fx) * (1 - fy) + ox[i00 + 1] * fx * (1 - fy) + ox[i00 + gw] * (1 - fx) * fy + ox[i00 + gw + 1] * fx * fy;
                            double dy = oy[i00] * (1 - fx) * (1 - fy) + oy[i00 + 1] * fx * (1 - fy) + oy[i00 + gw] * (1 - fx) * fy + oy[i00 + gw + 1] * fx * fy;
                            int sx = Cp(x + (int)Math.Round(dx), w), sy = Cp(y + (int)Math.Round(dy), h);
                            d[y * w + x] = s[sy * w + sx];
                        }
                    return d; } },

            new Effect { Name = "Clouds", Cat = "Render", Ps = new[] { P("Seed", 1, 1000, 42), P("Detail", 1, 8, 5) },
                Run = (s, w, h, p) => Clouds(s, w, h, (int)p[0], (int)p[1], false) },
            new Effect { Name = "Fractal Noise", Cat = "Render", Ps = new[] { P("Seed", 1, 1000, 42), P("Detail", 1, 8, 6) },
                Run = (s, w, h, p) => Clouds(s, w, h, (int)p[0], (int)p[1], true) },
            new Effect { Name = "Checkerboard", Cat = "Render", Ps = new[] { P("Cell size", 2, 200, 32), P("Color", 0, 255, 200) },
                Run = (s, w, h, p) => { int cs = Math.Max(2, (int)p[0]), v = Cl(p[1]); var d = new int[s.Length];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        { bool odd = ((x / cs) + (y / cs)) % 2 != 0; d[y * w + x] = Pk(A(s[y * w + x]), odd ? v : 255 - v, odd ? v : 255 - v, odd ? v : 255 - v); }
                    return d; } },
            new Effect { Name = "Lens Distortion", Cat = "Render", Ps = new[] { P("Power", -100, 100, 50) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double cx = w / 2.0, cy = h / 2.0, k = p[0] / 100.0;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double nx = (x - cx) / cx, ny = (y - cy) / cy, r2 = nx * nx + ny * ny;
                            double f = 1 + k * 0.5 * r2; int sx = (int)Math.Round(cx + nx * f * cx), sy = (int)Math.Round(cy + ny * f * cy);
                            d[y * w + x] = s[Cp(y, h) * w + Cp(x, w)];
                            if (sx >= 0 && sx < w && sy >= 0 && sy < h) d[y * w + x] = s[sy * w + sx];
                        }
                    return d; } },
            new Effect { Name = "Tunnel", Cat = "Render", Ps = new[] { P("Length", 1, 100, 40), P("Twist", -180, 180, 0) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double cx = w / 2.0, cy = h / 2.0, len = p[0] / 10.0, tw = p[1] * Math.PI / 180.0;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double dx = x - cx, dy = y - cy, r = Math.Sqrt(dx * dx + dy * dy) + 1e-6, a = Math.Atan2(dy, dx);
                            double rr = Math.Log(r / Math.Max(cx, cy)) / len;
                            double sx = cx + Math.Max(cx, cy) * Math.Exp(rr * len * .5) * Math.Cos(a + tw * rr), sy = cy + Math.Max(cx, cy) * Math.Exp(rr * len * .5) * Math.Sin(a + tw * rr);
                            int ix = (int)Math.Round(sx), iy = (int)Math.Round(sy);
                            d[y * w + x] = (ix >= 0 && ix < w && iy >= 0 && iy < h) ? s[iy * w + ix] : s[Cp(y, h) * w + Cp(x, w)];
                        }
                    return d; } },
            new Effect { Name = "Marble", Cat = "Render", Ps = new[] { P("Amplitude", 1, 100, 40), P("Scale", 1, 100, 25) },
                Run = (s, w, h, p) => { var noise = Clouds(s, w, h, 7, 5, true); var d = new int[s.Length];
                    double amp = p[0] / 10.0, sc = p[1] / 1000.0;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double n = noise[y * w + x] & 0xFFFFFF; double v = Math.Sin((x + y) * sc * 12 + n / 255.0 * amp);
                            double m = 128 + 127 * v; int c = s[y * w + x];
                            d[y * w + x] = Pk(A(c), (R(c) + m) / 2, (G(c) + m) / 2, (B(c) + m) / 2);
                        }
                    return d; } },

            new Effect { Name = "Pixelate Triangles", Cat = "Stylize", Ps = new[] { P("Cell size", 4, 100, 16) },
                Run = (s, w, h, p) => { int cs = Math.Max(4, (int)p[0]); var d = new int[s.Length];
                    for (int by = 0; by < h; by += cs) for (int bx = 0; bx < w; bx += cs)
                        {
                            int ye = Math.Min(h, by + cs), xe = Math.Min(w, bx + cs);
                            long a = 0, r = 0, g = 0, b = 0; int n = 0;
                            for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++) { int c = s[y * w + x]; a += A(c); r += R(c); g += G(c); b += B(c); n++; }
                            int avg = Pk((int)(a / n), r / n, g / n, b / n);
                            for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++)
                                {
                                    double rx = (x - bx) / (double)cs, ry = (y - by) / (double)cs;
                                    bool up = rx + ry < 1 || (rx > ry && rx + ry >= 1 && false);
                                    double shade = up ? 1.06 : 0.94;
                                    d[y * w + x] = Pk(A(avg), R(avg) * shade, G(avg) * shade, B(avg) * shade);
                                }
                        }
                    return d; } },
            new Effect { Name = "Emboss2", Cat = "Stylize", Ps = new[] { P("Depth", 1, 100, 30) },
                Run = (s, w, h, p) => { var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(s[i]);
                    double dp = p[0] / 30.0; var d = new int[s.Length];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double v = 128 + (L[Cp(y - 1, h) * w + Cp(x - 1, w)] - L[Cp(y + 1, h) * w + Cp(x + 1, w)]) * dp * 2;
                            int c = s[y * w + x]; d[y * w + x] = Pk(A(c), v, v, v);
                        }
                    return d; } },
            new Effect { Name = "Contour", Cat = "Stylize", Ps = new[] { P("Levels", 2, 32, 8) },
                Run = (s, w, h, p) => { var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(s[i]);
                    var bl = Blur(s, w, h, 2); var d = new int[s.Length]; int lv = Math.Max(2, (int)p[0]);
                    Func<int, int, double> l = (x, y) => L[Cp(y, h) * w + Cp(x, w)];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double gx = l(x + 1, y) - l(x - 1, y), gy = l(x, y + 1) - l(x, y - 1);
                            double e = Math.Min(255, Math.Sqrt(gx * gx + gy * gy) * 3);
                            double q = Math.Round(e / 255.0 * (lv - 1)) * 255.0 / (lv - 1);
                            double base_ = Lm(bl[y * w + x]);
                            d[y * w + x] = Pk(A(s[y * w + x]), Math.Min(255, base_ + (255 - q) * .6), Math.Min(255, base_ + (255 - q) * .6), Math.Min(255, base_ + (255 - q) * .6));
                        }
                    return d; } },
            new Effect { Name = "Edges Only", Cat = "Stylize", Ps = new[] { P("Width", 1, 10, 2) },
                Run = (s, w, h, p) => { var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(s[i]);
                    int wd = Math.Max(1, (int)p[0]); var d = new int[s.Length];
                    Func<int, int, double> l = (x, y) => L[Cp(y, h) * w + Cp(x, w)];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double gx = l(x + 1, y) - l(x - 1, y), gy = l(x, y + 1) - l(x, y - 1);
                            double e = Math.Min(255, Math.Sqrt(gx * gx + gy * gy) * wd * 4);
                            d[y * w + x] = Pk(A(s[y * w + x]), 255 - e, 255 - e, 255 - e);
                        }
                    return d; } },

            new Effect { Name = "Median", Cat = "Noise", Ps = new[] { P("Radius", 1, 10, 2) },
                Run = (s, w, h, p) => MedianFilter(s, w, h, (int)p[0]) },
            new Effect { Name = "Remove Noise", Cat = "Noise", Ps = new[] { P("Strength", 1, 10, 3) },
                Run = (s, w, h, p) => MedianFilter(s, w, h, Math.Max(1, (int)p[0])) },
            new Effect { Name = "Film Grain", Cat = "Noise", Ps = new[] { P("Grain", 0, 100, 40), P("Vignette", 0, 100, 30) },
                Run = (s, w, h, p) => FilmGrain(s, w, h, p, new Random()),
                RunSeeded = (s, w, h, p, seed) => FilmGrain(s, w, h, p, new Random(seed)) },

            new Effect { Name = "Chalk & Charcoal", Cat = "Artistic", Ps = new[] { P("Softness", 1, 20, 6) },
                Run = (s, w, h, p) => { var bl = Blur(s, w, h, (int)p[0]); var d = new int[s.Length];
                    Func<int, int, double> l = (x, y) => Lm(bl[Cp(y, h) * w + Cp(x, w)]);
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double e = Math.Abs(l(x + 1, y) - l(x - 1, y)) + Math.Abs(l(x, y + 1) - l(x, y - 1));
                            double v = Math.Min(255, e * 2.2); int c = s[y * w + x];
                            d[y * w + x] = Pk(A(c), v, v * .98, v * .92);
                        }
                    return d; } },
            new Effect { Name = "Ink Outline", Cat = "Artistic", Ps = new[] { P("Thickness", 1, 10, 3) },
                Run = (s, w, h, p) => { var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(s[i]);
                    int wd = Math.Max(1, (int)p[0]); var d = new int[s.Length];
                    Func<int, int, double> l = (x, y) => L[Cp(y, h) * w + Cp(x, w)];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double gx = l(x + 1, y) - l(x - 1, y), gy = l(x, y + 1) - l(x, y - 1);
                            double e = Math.Min(1, Math.Sqrt(gx * gx + gy * gy) * wd / 60.0);
                            int c = s[y * w + x]; double ink = 30;
                            d[y * w + x] = Pk(A(c), R(c) * (1 - e) + ink * e, G(c) * (1 - e) + ink * e, B(c) * (1 - e) + ink * e);
                        }
                    return d; } },
            new Effect { Name = "Pencil Sketch", Cat = "Artistic", Ps = new[] { P("Softness", 1, 20, 8) },
                Run = (s, w, h, p) => { var gray = Map(s, c => { double v = Lm(c); return Pk(A(c), v, v, v); });
                    var inv = Map(gray, c => (c & AM) | ((255 - R(c)) << 16) | ((255 - G(c)) << 8) | (255 - B(c)));
                    var bl = Blur(inv, w, h, (int)p[0]); var d = new int[s.Length];
                    for (int i = 0; i < d.Length; i++)
                        {
                            double g = Lm(gray[i]), b2 = Lm(bl[i]) + 1; double v = Math.Min(255, g * 255 / b2 * (0.85 + 0.15 * (i % 97) / 97.0));
                            d[i] = Pk(A(s[i]), v, v, v);
                        }
                    return d; } },
            new Effect { Name = "Oil Painting", Cat = "Artistic", Ps = new[] { P("Brush size", 1, 20, 8), P("Coarseness", 1, 50, 20) },
                Run = (s, w, h, p) => OilPaint(s, w, h, Math.Max(1, (int)p[0]), Math.Max(1, (int)p[1])) },
            new Effect { Name = "Watercolor", Cat = "Artistic", Ps = new[] { P("Wash", 1, 20, 6) },
                Run = (s, w, h, p) => { var bl = Blur(s, w, h, (int)p[0]);
                    var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(bl[i]);
                    Func<int, int, double> l = (x, y) => L[Cp(y, h) * w + Cp(x, w)];
                    var d = new int[s.Length];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double gx = l(x + 1, y) - l(x - 1, y), gy = l(x, y + 1) - l(x, y - 1);
                            double e = Math.Min(1, Math.Sqrt(gx * gx + gy * gy) / 90.0);
                            int c = bl[y * w + x]; double wash = 1 - e * .8;
                            d[y * w + x] = Pk(A(c), R(c) * wash + 255 * e * .5, G(c) * wash + 255 * e * .5, B(c) * wash + 255 * e * .5);
                        }
                    return d; } },
            new Effect { Name = "Plastic Wrap", Cat = "Artistic", Ps = new[] { P("Smooth", 1, 20, 8), P("Strength", 1, 100, 50) },
                Run = (s, w, h, p) => { var bl = Blur(s, w, h, (int)p[0]); var d = new int[s.Length]; double k = p[1] / 50.0;
                    Func<int, int, double> lum = (x, y) => Lm(bl[Cp(y, h) * w + Cp(x, w)]);
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double gx = lum(x + 1, y) - lum(x - 1, y), gy = lum(x, y + 1) - lum(x, y - 1);
                            double spec = Math.Min(120, Math.Sqrt(gx * gx + gy * gy) * k);
                            int c = bl[y * w + x]; d[y * w + x] = Pk(A(c), R(c) + spec, G(c) + spec, B(c) + spec);
                        }
                    return d; } },
            new Effect { Name = "Mosaic Tiles", Cat = "Artistic", Ps = new[] { P("Tile size", 4, 64, 16), P("Bevel", 1, 20, 6) },
                Run = (s, w, h, p) => { int cs = Math.Max(4, (int)p[0]); double bv = p[1] / 20.0; var d = new int[s.Length];
                    for (int by = 0; by < h; by += cs) for (int bx = 0; bx < w; bx += cs)
                        {
                            int ye = Math.Min(h, by + cs), xe = Math.Min(w, bx + cs);
                            long a = 0, r = 0, g = 0, b = 0; int n = 0;
                            for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++) { int c = s[y * w + x]; a += A(c); r += R(c); g += G(c); b += B(c); n++; }
                            for (int y = by; y < ye; y++) for (int x = bx; x < xe; x++)
                                {
                                    double tx = (x - bx) / (double)cs, ty = (y - by) / (double)cs;
                                    double bevel = (1 - Math.Abs(tx - .5) * 2) * (1 - Math.Abs(ty - .5) * 2);
                                    double f = (0.7 + 0.6 * Math.Pow(Math.Max(0, bevel), 0.5)) * (1 - bv * .3) + bv * .3;
                                    d[y * w + x] = Pk((int)(a / n), r / n * f, g / n * f, b / n * f);
                                }
                        }
                    return d; } },
            new Effect { Name = "Smudge", Cat = "Artistic", Ps = new[] { P("Strength", 1, 100, 50), P("Radius", 1, 50, 15) },
                Run = (s, w, h, p) => Smudge(s, w, h, p[0] / 100.0, (int)p[1]) },

            new Effect { Name = "Bulge", Cat = "Distort", Ps = new[] { P("Amount", -100, 100, 60), P("Radius %", 10, 100, 80) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double cx = w / 2.0, cy = h / 2.0, amt = p[0] / 100.0, R = Math.Min(cx, cy) * p[1] / 100.0;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        {
                            double dx = x - cx, dy = y - cy, r = Math.Sqrt(dx * dx + dy * dy);
                            if (r < R) { double f = 1 - amt * (1 - r / R) * (1 - r / R); dx *= f; dy *= f; }
                            int sx = (int)Math.Round(cx + dx), sy = (int)Math.Round(cy + dy);
                            d[y * w + x] = (sx >= 0 && sx < w && sy >= 0 && sy < h) ? s[sy * w + sx] : s[y * w + x];
                        }
                    return d; } },
            new Effect { Name = "Wave", Cat = "Distort", Ps = new[] { P("Amplitude", 1, 100, 20), P("Wavelength", 4, 200, 60) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double amp = p[0], wl = p[1];
                    for (int y = 0; y < h; y++)
                        {
                            double off = amp * Math.Sin(y * 2 * Math.PI / wl);
                            int oi = (int)Math.Round(off);
                            for (int x = 0; x < w; x++) d[y * w + x] = s[y * w + Cp(x + oi, w)];
                        }
                    return d; } },
            new Effect { Name = "Zigzag", Cat = "Distort", Ps = new[] { P("Amplitude", 1, 100, 20), P("Frequency", 1, 100, 20) },
                Run = (s, w, h, p) => { var d = new int[s.Length]; double amp = p[0], fr = p[1] / 10.0;
                    for (int y = 0; y < h; y++)
                        {
                            double ph = (y % (2 * Math.Max(1, (int)(100 / fr)))) / (double)Math.Max(1, (int)(100 / fr));
                            double tri = 1 - Math.Abs(ph * 2 - 1); int oi = (int)Math.Round((tri * 2 - 1) * amp);
                            for (int x = 0; x < w; x++) d[y * w + x] = s[y * w + Cp(x + oi, w)];
                        }
                    return d; } },
            new Effect { Name = "Roll", Cat = "Distort", Ps = new[] { P("Horizontal", -100, 100, 0), P("Vertical", -100, 100, 0) },
                Run = (s, w, h, p) => { int ox = (int)(p[0] / 100.0 * w), oy = (int)(p[1] / 100.0 * h); var d = new int[s.Length];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) d[y * w + x] = s[Cp(y + oy, h) * w + Cp(x + ox, w)];
                    return d; } },

            new Effect { Name = "Frosted Glass", Cat = "Distort", Ps = new[] { P("Opacity", 0, 100, 60), P("Blur", 1, 50, 12) },
                Run = (s, w, h, p) => { var bl = Blur(s, w, h, (int)p[1]); var d = new int[s.Length]; double k = p[0] / 100.0;
                    var rnd = new Random(5);
                    for (int i = 0; i < d.Length; i++)
                        {
                            int c = s[i], b2 = bl[i]; double frost = (rnd.NextDouble() - .5) * 24 * (1 - k);
                            d[i] = Px.Lerp(c, Pk(A(b2), R(b2) + frost, G(b2) + frost, B(b2) + frost), (int)(k * 255));
                        }
                    return d; } },
            new Effect { Name = "Gaussian Blur+", Cat = "Blurs", Ps = new[] { P("Radius", 1, 100, 10), P("Passes", 1, 8, 2) },
                Run = (s, w, h, p) => RepeatGaussian(s, w, h, (int)p[0], (int)p[1]) },
            new Effect { Name = "Simple Blur", Cat = "Blurs", Ps = new[] { P("Radius", 1, 20, 3) },
                Run = (s, w, h, p) => BoxBlur(s, w, h, (int)p[0]) },
            new Effect { Name = "Selective Blur", Cat = "Blurs", Ps = new[] { P("Radius", 1, 20, 6), P("Threshold", 1, 100, 40) },
                Run = (s, w, h, p) => SelectiveBlur(s, w, h, (int)p[0], p[1]) },
        };

        // -------------------------------------------------- effect helpers
        private static int[] RepeatGaussian(int[] s, int w, int h, int radius, int passes)
        {
            int kernelRadius = Math.Max(1, (int)(radius * 0.6));
            var accelerated = GpuEffects.TryBlur(s, w, h, kernelRadius, BlurKernel.Gaussian, repetitions: passes);
            if (accelerated != null) return accelerated;
            for (int i = 0; i < passes; i++) s = BlurCpu(s, w, h, kernelRadius);
            return s;
        }

        static int[] BoxBlur(int[] s, int w, int h, int r)
        {
            r = Math.Max(1, r);
            var accelerated = GpuEffects.TryBlur(s, w, h, r, BlurKernel.Box);
            if (accelerated != null) return accelerated;
#if GMPDT_UNIFIED
            // Preserve the original route for malformed legacy buffers or out-of-range calls.
            // Normal effects have exact w×h buffers and radii 1–20.
            if (r <= PackedArgbBoxBlur.MaxRadius && w >= 0 && h >= 0 && (long)w * h == s.Length)
                return PackedArgbBoxBlur.Apply(s, w, h, r, RenderCancellation);
#endif
            var tmp = new int[s.Length]; var outp = new int[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    long a = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                    for (int j = -r; j <= r; j++) { int xx = Cp(x + j, w); int c = s[y * w + xx]; a += A(c); rr += R(c); gg += G(c); bb += B(c); n++; }
                    tmp[y * w + x] = Pk(a / n, rr / n, gg / n, bb / n);
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    long a = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                    for (int j = -r; j <= r; j++) { int yy = Cp(y + j, h); int c = tmp[yy * w + x]; a += A(c); rr += R(c); gg += G(c); bb += B(c); n++; }
                    outp[y * w + x] = Pk(a / n, rr / n, gg / n, bb / n);
                }
            return outp;
        }

        static int[] SurfaceBlur(int[] s, int w, int h, int r, int threshold)
        {
            var accelerated = GpuEffects.TryBlur(s, w, h, r, BlurKernel.Surface, threshold);
            if (accelerated != null) return accelerated;
            int Luminance(int pixel) => 299 * R(pixel) + 587 * G(pixel) + 114 * B(pixel);
            int limit = threshold * 1000;
            var d = new int[s.Length];
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        int c0 = s[y * w + x]; int l0 = Luminance(c0); long a = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                        for (int j = -r; j <= r; j++) for (int i = -r; i <= r; i++)
                            {
                                int c = s[Cp(y + j, h) * w + Cp(x + i, w)];
                                if (Math.Abs(Luminance(c) - l0) > limit) continue;
                                a += A(c); rr += R(c); gg += G(c); bb += B(c); n++;
                            }
                        d[y * w + x] = n == 0 ? c0 : Pk(a / n, rr / n, gg / n, bb / n);
                    }
            });
            return d;
        }

        static int[] ZoomBlur(int[] s, int w, int h, double centerPct, int strength)
        {
            var d = new int[s.Length]; double cx = w * centerPct, cy = h * centerPct;
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        double dx = x - cx, dy = y - cy, steps = strength; long a = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                        for (int k = 0; k <= strength; k++)
                        {
                            double t = k / steps; int sx = Cp((int)Math.Round(x - dx * t), w), sy = Cp((int)Math.Round(y - dy * t), h);
                            int c = s[sy * w + sx]; a += A(c); rr += R(c); gg += G(c); bb += B(c); n++;
                        }
                        d[y * w + x] = Pk(a / n, rr / n, gg / n, bb / n);
                    }
            });
            return d;
        }

        static int[] MotionBlur(int[] s, int w, int h, double angle, int dist)
        {
            double dx = Math.Cos(angle), dy = Math.Sin(angle);
            var offsets = new int[(dist + 1) * 2];
            for (int k = 0; k <= dist; k++)
            {
                double t = (double)k / dist - 0.5;
                offsets[k * 2] = (int)Math.Round(dx * dist * t);
                offsets[k * 2 + 1] = (int)Math.Round(dy * dist * t);
            }

            var accelerated = GpuEffects.TryBlur(s, w, h, dist, BlurKernel.Motion, offsets: offsets);
            if (accelerated != null) return accelerated;
            var d = new int[s.Length];
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        long a = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                        for (int k = 0; k <= dist; k++)
                        {
                            int sx = Cp(x + offsets[k * 2], w), sy = Cp(y + offsets[k * 2 + 1], h);
                            int c = s[sy * w + sx]; a += A(c); rr += R(c); gg += G(c); bb += B(c); n++;
                        }
                        d[y * w + x] = Pk(a / n, rr / n, gg / n, bb / n);
                    }
            });
            return d;
        }

        static int[] RadialBlur(int[] s, int w, int h, double amount)
        {
            var d = new int[s.Length]; double cx = w / 2.0, cy = h / 2.0, amp = amount / 100.0 * 0.35; int samples = 12;
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        double a0 = Math.Atan2(y - cy, x - cx), r = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                        double spread = amp * r / Math.Max(1, Math.Sqrt(cx * cx + cy * cy)) * 1.2;
                        long aa = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                        for (int k = 0; k < samples; k++)
                        {
                            double a = a0 + spread * (k / (samples - 1.0) - 0.5);
                            int sx = Cp((int)Math.Round(cx + Math.Cos(a) * r), w), sy = Cp((int)Math.Round(cy + Math.Sin(a) * r), h);
                            int c = s[sy * w + sx]; aa += A(c); rr += R(c); gg += G(c); bb += B(c); n++;
                        }
                        d[y * w + x] = Pk(aa / n, rr / n, gg / n, bb / n);
                    }
            });
            return d;
        }

        static int[] CurveLut(double mid, double strength)
        {
            var lut = new int[256];
            for (int i = 0; i < 256; i++)
            {
                double x = i / 255.0;
                double y = x + strength * Math.Sin(Math.PI * x) * (mid - 0.5) * 2 * 0.5;
                lut[i] = Cl(y * 255.0);
            }
            return lut;
        }

        static double ValueNoise(int seed, int x, int y)
        {
            int h = (x * 374761393 + y * 668265263 + seed * 1274126177) ^ (x * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177; h ^= h >> 16;
            return (h & 0x7FFFFFFF) / (double)0x7FFFFFFF;
        }
        static double SmoothNoise(int seed, double x, double y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y); double xf = x - xi, yf = y - yi;
            double u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
            double a = ValueNoise(seed, xi, yi), b = ValueNoise(seed, xi + 1, yi), c = ValueNoise(seed, xi, yi + 1), dd = ValueNoise(seed, xi + 1, yi + 1);
            return a * (1 - u) * (1 - v) + b * u * (1 - v) + c * (1 - u) * v + dd * u * v;
        }
        static double Fbm(int seed, double x, double y, int octaves, bool ridged)
        {
            double sum = 0, amp = 1, freq = 1, norm = 0;
            for (int o = 0; o < octaves; o++)
            {
                double n = SmoothNoise(seed + o * 131, x * freq, y * freq);
                if (ridged) n = 1 - Math.Abs(n * 2 - 1);
                sum += n * amp; norm += amp; amp *= 0.5; freq *= 2;
            }
            return sum / norm;
        }

        static int[] Clouds(int[] s, int w, int h, int seed, int detail, bool fractal)
        {
            var d = new int[s.Length]; double scale = 6.0 / Math.Max(w, h);
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        double n = Fbm(seed, x * scale * 8, y * scale * 8, detail, fractal);
                        int v = Cl(n * 255); int c = s[y * w + x];
                        if (fractal) d[y * w + x] = Pk(A(c), v, v, v);
                        else d[y * w + x] = Pk(A(c), R(c) * (1 - n) + v, G(c) * (1 - n) + v, B(c) * (1 - n) + v);
                    }
            });
            return d;
        }

        static int[] MedianFilter(int[] s, int w, int h, int r)
        {
            var d = new int[s.Length]; int size = (2 * r + 1) * (2 * r + 1);
            RenderRows(w, h, (start, end) =>
            {
                var bufR = new int[size]; var bufG = new int[size]; var bufB = new int[size]; var bufA = new int[size];
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        int n = 0;
                        for (int j = -r; j <= r; j++) for (int i = -r; i <= r; i++)
                            { int c = s[Cp(y + j, h) * w + Cp(x + i, w)]; bufR[n] = R(c); bufG[n] = G(c); bufB[n] = B(c); bufA[n] = A(c); n++; }
                        Array.Sort(bufR, 0, n); Array.Sort(bufG, 0, n); Array.Sort(bufB, 0, n); Array.Sort(bufA, 0, n);
                        d[y * w + x] = (bufA[n / 2] << 24) | (bufR[n / 2] << 16) | (bufG[n / 2] << 8) | bufB[n / 2];
                    }
            });
            return d;
        }

        static int[] SelectiveBlur(int[] s, int w, int h, int r, double thr)
        {
            var bl = Blur(s, w, h, r); var L = new double[s.Length]; for (int i = 0; i < L.Length; i++) L[i] = Lm(s[i]);
            var d = new int[s.Length];
            Func<int, int, double> l = (x, y) => L[Cp(y, h) * w + Cp(x, w)];
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        double gx = l(x + 1, y) - l(x - 1, y), gy = l(x, y + 1) - l(x, y - 1);
                        double e = Math.Sqrt(gx * gx + gy * gy);
                        double k = e > thr ? 0 : 1 - e / thr;
                        d[y * w + x] = Px.Lerp(s[y * w + x], bl[y * w + x], (int)(k * 255));
                    }
            });
            return d;
        }

        static int[] OilPaint(int[] s, int w, int h, int radius, int levels)
        {
            var d = new int[s.Length];
            RenderRows(w, h, (start, end) =>
            {
                var count = new int[levels + 1]; var wr = new double[levels + 1]; var wg = new double[levels + 1]; var wb = new double[levels + 1];
                for (int y = start; y < end; y++) for (int x = 0; x < w; x++)
                    {
                        Array.Clear(count, 0, count.Length); Array.Clear(wr, 0, wr.Length); Array.Clear(wg, 0, wg.Length); Array.Clear(wb, 0, wb.Length);
                        for (int j = -radius; j <= radius; j++) for (int i = -radius; i <= radius; i++)
                            {
                                int c = s[Cp(y + j, h) * w + Cp(x + i, w)];
                                int intensity = (int)((Lm(c) / 255.0) * (levels - 1)); if (intensity < 0) intensity = 0; if (intensity > levels - 1) intensity = levels - 1;
                                double wt = 1.0 / (Math.Abs(i) + Math.Abs(j) + 1);
                                count[intensity]++; wr[intensity] += R(c) * wt; wg[intensity] += G(c) * wt; wb[intensity] += B(c) * wt;
                            }
                        int best = 0; for (int k = 1; k < levels; k++) if (count[k] > count[best]) best = k;
                        int cnt = Math.Max(1, count[best]); int c0 = s[y * w + x];
                        d[y * w + x] = Pk(A(c0), wr[best] / cnt, wg[best] / cnt, wb[best] / cnt);
                    }
            });
            return d;
        }

        static int[] Smudge(int[] s, int w, int h, double strength, int radius)
        {
            var d = (int[])s.Clone(); var rnd = new Random(9);
            int passes = 60;
            for (int p = 0; p < passes; p++)
            {
                int x = rnd.Next(w), y = rnd.Next(h);
                long a = 0, rr = 0, gg = 0, bb = 0; int n = 0;
                for (int j = -radius; j <= radius; j++) for (int i = -radius; i <= radius; i++)
                    {
                        if (i * i + j * j > radius * radius) continue;
                        int idx = Cp(y + j, h) * w + Cp(x + i, w); int c = d[idx];
                        a += A(c); rr += R(c); gg += G(c); bb += B(c); n++;
                    }
                int avg = Pk(a / n, rr / n, gg / n, bb / n);
                for (int j = -radius; j <= radius; j++) for (int i = -radius; i <= radius; i++)
                    {
                        if (i * i + j * j > radius * radius) continue;
                        int idx = Cp(y + j, h) * w + Cp(x + i, w);
                        d[idx] = Px.Lerp(d[idx], avg, (int)(strength * 255 * 0.5));
                    }
            }
            return d;
        }
    }
}
