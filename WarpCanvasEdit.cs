using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PaintClone
{
    internal sealed class WarpCanvasEdit : CanvasEdit
    {
        private readonly Bitmap source;
        private readonly Bitmap maskSource;
        private readonly bool perspective;
        internal PointF[] Knots { get; }
        internal int Grid { get; }
        internal override bool ReplacesLayer => true;
        internal override bool Resizable => false;
        internal bool Modified { get; private set; }
        internal override bool HasContent => Modified;

        internal WarpCanvasEdit(Document doc, bool perspective)
            : base(doc, perspective ? "Perspective Warp" : "Mesh Warp", new RectangleF(0, 0, doc.W, doc.H))
        {
            this.perspective = perspective;
            source = Px.Clone(doc.Active.Bmp);
            try
            {
                if (doc.Active.RasterMask is { } mask)
                {
                    maskSource = Px.Make(doc.W, doc.H);
                    var values = new int[mask.Length];
                    for (int i = 0; i < mask.Length; i++)
                        values[i] = unchecked((int)0xff000000) | (mask[i] * 0x10101);
                    Px.Set(maskSource, values);
                }
            }
            catch
            {
                source.Dispose();
                maskSource?.Dispose();
                throw;
            }
            Grid = perspective ? 2 : 3;
            Knots = new PointF[Grid * Grid];
            for (int y = 0; y < Grid; y++)
                for (int x = 0; x < Grid; x++)
                    Knots[y * Grid + x] = new PointF((float)doc.W * x / (Grid - 1), (float)doc.H * y / (Grid - 1));
        }

        internal int Hit(PointF value, float radius)
        {
            int best = -1;
            for (int i = 0; i < Knots.Length; i++)
            {
                float d = MathF.Sqrt(MathF.Pow(Knots[i].X - value.X, 2) + MathF.Pow(Knots[i].Y - value.Y, 2));
                if (d >= radius) continue;
                best = i;
                radius = d;
            }
            return best;
        }

        internal void Move(int index, PointF position, PointF delta)
        {
            if (index >= 0) Knots[index] = position;
            else
                for (int i = 0; i < Knots.Length; i++)
                    Knots[i] = new PointF(Knots[i].X + delta.X, Knots[i].Y + delta.Y);
            Bounds = RectangleF.FromLTRB(Knots.Min(p => p.X), Knots.Min(p => p.Y), Knots.Max(p => p.X), Knots.Max(p => p.Y));
            Modified = true;
        }

        internal override void Draw(Graphics g) => DrawRaster(g, source);

        internal byte[] RenderRasterMask(int width, int height, Matrix mapping = null)
        {
            if (maskSource == null) return null;
            using var bitmap = Px.Make(width, height);
            using (var g = Graphics.FromImage(bitmap))
            {
                // Newly exposed canvas should remain paintable on a reveal-first mask.
                g.Clear(Color.White);
                if (mapping != null) g.Transform = mapping;
                DrawRaster(g, maskSource);
            }
            var pixels = Px.Get(bitmap);
            var mask = new byte[pixels.Length];
            for (int i = 0; i < mask.Length; i++) mask[i] = (byte)pixels[i];
            return mask;
        }

        private void DrawRaster(Graphics g, Bitmap bitmap)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            int subdivisions = perspective ? 6 : Grid - 1;
            for (int y = 0; y < subdivisions; y++)
            for (int x = 0; x < subdivisions; x++)
            {
                float u0 = (float)x / subdivisions, v0 = (float)y / subdivisions;
                float u1 = (float)(x + 1) / subdivisions, v1 = (float)(y + 1) / subdivisions;
                PointF a = Project(u0, v0), b = Project(u1, v0), c = Project(u0, v1), d = Project(u1, v1);
                var rect = RectangleF.FromLTRB(u0 * bitmap.Width, v0 * bitmap.Height, u1 * bitmap.Width, v1 * bitmap.Height);
                DrawTriangle(g, bitmap, rect, a, b, c, a, b, c);
                DrawTriangle(g, bitmap, rect, d, c, b, new PointF(b.X + c.X - d.X, b.Y + c.Y - d.Y), b, c);
            }
        }

        private PointF Project(float u, float v)
        {
            if (perspective)
            {
                var tl = Knots[0]; var tr = Knots[1]; var bl = Knots[2]; var br = Knots[3];
                float a = tr.X - br.X, b = bl.X - br.X, c = tr.Y - br.Y, d = bl.Y - br.Y;
                float x = tl.X - tr.X - bl.X + br.X, y = tl.Y - tr.Y - bl.Y + br.Y;
                float determinant = a * d - b * c;
                if (Math.Abs(determinant) > 0.0001f)
                {
                    float g = (x * d - b * y) / determinant, h = (a * y - x * c) / determinant;
                    float denominator = g * u + h * v + 1;
                    // Convex quadrilaterals have a positive projective denominator everywhere.
                    if (1 + g > .001f && 1 + h > .001f && 1 + g + h > .001f && denominator > .001f)
                        return new PointF((tl.X + (tr.X * (1 + g) - tl.X) * u + (bl.X * (1 + h) - tl.X) * v) / denominator,
                            (tl.Y + (tr.Y * (1 + g) - tl.Y) * u + (bl.Y * (1 + h) - tl.Y) * v) / denominator);
                }
                return Mix(Mix(tl, tr, u), Mix(bl, br, u), v);
            }

            float px = u * (Grid - 1), py = v * (Grid - 1);
            int ix = Math.Min((int)px, Grid - 2), iy = Math.Min((int)py, Grid - 2);
            int top = iy * Grid + ix;
            return Mix(Mix(Knots[top], Knots[top + 1], px - ix),
                Mix(Knots[top + Grid], Knots[top + Grid + 1], px - ix), py - iy);
        }

        private static PointF Mix(PointF a, PointF b, float t) => new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        private void DrawTriangle(Graphics g, Bitmap raster, RectangleF from, PointF a, PointF b, PointF c,
            PointF origin, PointF right, PointF bottom)
        {
            if (Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) < .0001f) return;
            var state = g.Save();
            try
            {
                using var triangle = new GraphicsPath();
                triangle.AddPolygon(new[] { a, b, c });
                g.SetClip(triangle, CombineMode.Intersect);
                g.DrawImage(raster, new[] { origin, right, bottom }, from, GraphicsUnit.Pixel);
            }
            finally { g.Restore(state); }
        }

        internal override void Commit()
        {
            var bitmap = Px.Make(Document.W, Document.H);
            byte[] mask;
            try
            {
                using (var g = Graphics.FromImage(bitmap)) Draw(g);
                mask = RenderRasterMask(Document.W, Document.H);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            Layer.Bmp.Dispose();
            Layer.Bmp = bitmap;
            Layer.RasterMask = mask;
        }

        public override void Dispose()
        {
            source.Dispose();
            maskSource?.Dispose();
        }
    }
}
