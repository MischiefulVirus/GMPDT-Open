using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace PaintClone
{
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    internal struct GradientParameters
    {
        public int Width, Height, Mode, HasSelection;
        public float OriginX, OriginY, StepX, StepY, AxisX, AxisY, InverseLength;
        public int Start, End;

        internal GradientParameters(Size size, Rectangle bounds, PointF a, PointF b, int mode,
            int start, int end, bool hasSelection) : this()
        {
            Width = size.Width;
            Height = size.Height;
            Mode = mode;
            HasSelection = hasSelection ? 1 : 0;
            StepX = (float)bounds.Width / Width;
            StepY = (float)bounds.Height / Height;
            OriginX = (bounds.X - a.X) + StepX * 0.5f;
            OriginY = (bounds.Y - a.Y) + StepY * 0.5f;
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double lengthSquared = dx * dx + dy * dy;
            if (lengthSquared < 1e-6) lengthSquared = 1;
            AxisX = (float)(dx / lengthSquared);
            AxisY = (float)(dy / lengthSquared);
            InverseLength = (float)(1 / Math.Sqrt(lengthSquared));
            Start = start;
            End = end;
        }
    }

    internal sealed class GradientRaster : IDisposable
    {
        private readonly Bitmap source;
        private readonly Rectangle bounds;
        private readonly byte[] mask;
        private GpuEffects.GradientSurface gpu;
        private bool triedGpu;
        private int[] pixels, output;

        internal GradientRaster(Bitmap source, Rectangle bounds, byte[] mask)
        {
            this.source = source;
            this.bounds = bounds;
            this.mask = mask;
        }

        internal Bitmap Render(PointF start, PointF end, int mode, int first, int second)
        {
            var settings = new GradientParameters(source.Size, bounds, start, end, mode, first, second, mask != null);
            var bitmap = Px.Make(source.Width, source.Height);
            try
            {
                if (!triedGpu)
                {
                    gpu = GpuEffects.CreateGradientSurface(source, mask);
                    triedGpu = true;
                }

                if (gpu == null || !gpu.TryRender(settings, bitmap))
                {
                    gpu?.Dispose();
                    gpu = null;
                    pixels ??= Px.Get(source);
                    output ??= new int[pixels.Length];
                    RenderCpu(settings, pixels, mask, output);
                    Px.Set(bitmap, output);
                }

                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        internal static void Commit(Document doc, PointF start, PointF end, int mode, int first, int second)
        {
            var layer = doc.Active;
            var original = layer.Bmp;
            using var raster = new GradientRaster(original, new Rectangle(0, 0, doc.W, doc.H), doc.Mask);
            layer.Bmp = raster.Render(start, end, mode, first, second);
            original.Dispose();
            doc.Commit("Gradient");
        }

        internal static void RenderCpu(GradientParameters p, int[] pixels, byte[] mask, int[] output)
        {
            var colors = new int[256];
            for (int i = 0; i < colors.Length; i++) colors[i] = Px.Lerp(p.Start, p.End, i);
            void Row(int y)
            {
                float py = p.OriginY + y * p.StepY;
                int i = y * p.Width;
                for (int x = 0; x < p.Width; x++, i++)
                {
                    int source = pixels[i], weight = mask == null ? 255 : mask[i];
                    if (weight == 0)
                    {
                        output[i] = source;
                        continue;
                    }

                    float px = p.OriginX + x * p.StepX;
                    float along = px * p.AxisX + py * p.AxisY;
                    float t = p.Mode switch
                    {
                        0 => along,
                        1 => MathF.Abs(along),
                        2 => MathF.Abs(along) + MathF.Abs(-px * p.AxisY + py * p.AxisX),
                        _ => MathF.Sqrt(px * px + py * py) * p.InverseLength
                    };
                    int color = Px.Over(source, colors[(int)(Math.Clamp(t, 0f, 1f) * 255 + 0.5f)]);
                    output[i] = weight == 255 ? color : Px.Lerp(source, color, weight);
                }
            }

            if (pixels.Length >= 65536) Parallel.For(0, p.Height, Row);
            else for (int y = 0; y < p.Height; y++) Row(y);
        }

        public void Dispose() => gpu?.Dispose();
    }

    internal static class CanvasViewport
    {
        internal static bool TryCreate(Rectangle canvas, Rectangle image, int width, int height, int pixelLimit,
            out Rectangle bounds, out Size size)
        {
            Rectangle visible = Rectangle.Intersect(canvas, image);
            bounds = Rectangle.Empty;
            size = Size.Empty;
            if (visible.IsEmpty) return false;
            double sx = (double)width / image.Width, sy = (double)height / image.Height;
            bounds = Rectangle.FromLTRB(
                Math.Max(0, (int)Math.Floor((visible.Left - image.Left) * sx)),
                Math.Max(0, (int)Math.Floor((visible.Top - image.Top) * sy)),
                Math.Min(width, (int)Math.Ceiling((visible.Right - image.Left) * sx)),
                Math.Min(height, (int)Math.Ceiling((visible.Bottom - image.Top) * sy)));
            int w = Math.Min(bounds.Width, visible.Width), h = Math.Min(bounds.Height, visible.Height);
            double scale = Math.Min(1, Math.Sqrt((double)pixelLimit / ((long)w * h)));
            size = new Size(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            return true;
        }

        internal static RectangleF Destination(Rectangle image, Rectangle bounds, int docWidth, int docHeight)
        {
            float sx = (float)image.Width / docWidth, sy = (float)image.Height / docHeight;
            return new RectangleF(image.X + bounds.X * sx, image.Y + bounds.Y * sy, bounds.Width * sx, bounds.Height * sy);
        }

        internal static Bitmap Sample(Bitmap source, Rectangle bounds, Size size)
        {
            var bitmap = Px.Make(size.Width, size.Height);
            try
            {
                using var g = Graphics.FromImage(bitmap);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(source, new Rectangle(Point.Empty, size), bounds, GraphicsUnit.Pixel);
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
    }

    internal sealed class GradientPreview : IDisposable
    {
        private readonly Layer[] layers;
        private readonly Layer active;
        private readonly GradientRaster raster;
        private readonly bool singleLayer;

        internal Rectangle Bounds { get; }

        internal GradientPreview(Document doc, Rectangle bounds, Size size)
        {
            Bounds = bounds;
            var visible = new System.Collections.Generic.List<Layer>();
            try
            {
                foreach (var layer in doc.Layers)
                {
                    if ((!layer.Visible || layer.Opacity <= 0) && !doc.Layers.Any(candidate => candidate.Settings.Clipped)) continue;
                    var bitmap = CanvasViewport.Sample(layer.Bmp, bounds, size);
                    var copy = layer.View(bitmap, bounds);
                    visible.Add(copy);
                    if (layer == doc.Active) active = copy;
                }

                layers = visible.ToArray();
                singleLayer = layers.Length == 1 && !active.Settings.Clipped && active.Settings.Adjustment == null && active.Settings.LayerEffect == null && active.Blend == BlendMode.Normal && active.Opacity >= 0.999f && !active.HasEnabledRasterMask;
                raster = new GradientRaster(active.Bmp, bounds, SampleMask(doc, bounds, size));
            }
            catch
            {
                foreach (var layer in visible) layer.Bmp.Dispose();
                throw;
            }
        }

        internal static byte[] SampleMask(Document doc, Rectangle bounds, Size size)
        {
            if (doc.Mask == null) return null;
            var sampled = new byte[size.Width * size.Height];
            var columns = new int[size.Width];
            for (int x = 0; x < size.Width; x++)
                columns[x] = bounds.X + (int)((x + 0.5) * bounds.Width / size.Width);
            for (int y = 0; y < size.Height; y++)
            {
                int row = (bounds.Y + (int)((y + 0.5) * bounds.Height / size.Height)) * doc.W;
                for (int x = 0; x < size.Width; x++)
                    sampled[y * size.Width + x] = doc.Mask[row + columns[x]];
            }
            return sampled;
        }

        internal Bitmap Render(PointF start, PointF end, int mode, int first, int second)
        {
            var result = raster.Render(start, end, mode, first, second);
            if (singleLayer) return result;

            var original = active.Bmp;
            try
            {
                active.Bmp = result;
                return Document.Compose(layers, result.Width, result.Height);
            }
            finally
            {
                active.Bmp = original;
                result.Dispose();
            }
        }

        public void Dispose()
        {
            raster.Dispose();
            foreach (var layer in layers) layer.Bmp.Dispose();
        }
    }
}
