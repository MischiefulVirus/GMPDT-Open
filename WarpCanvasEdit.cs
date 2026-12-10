using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;

namespace PaintClone
{
    internal sealed class WarpCanvasEdit : CanvasEdit
    {
        private readonly Bitmap source;
        private readonly Bitmap maskSource;
        private readonly bool perspective;
        private readonly byte[] selection;
        private readonly Rectangle selectionBounds;
        internal PointF[] Knots { get; }
        internal int Grid => Columns;
        internal int Columns { get; }
        internal int Rows { get; }
        internal bool SelectionOnly => selection != null;
#if GMPDT_UNIFIED
        internal bool IsPerspective => perspective;

        internal ArtworkFrame MapArtworkFrame(ArtworkFrame frame)
        {
            if (!perspective) return null;
            ArtworkPoint Corner(int i) => new(Knots[i].X, Knots[i].Y);
            var target = new ArtworkFrame(Corner(0), Corner(1), Corner(2), Corner(3), frame.SourceAspect);
            return target.ProjectFrame(frame, Document.W, Document.H);
        }
#endif
        internal override bool ReplacesLayer => true;
        internal override bool Resizable => false;
        internal bool Modified { get; private set; }
        internal override bool HasContent => Modified;

        internal WarpCanvasEdit(Document doc, bool perspective, int columns = 3, int rows = 3, bool selectionOnly = false)
            : base(doc, perspective ? "Perspective Warp" : selectionOnly ? "Mesh Warp Selected Pixels" : "Mesh Warp",
                new RectangleF(0, 0, doc.W, doc.H))
        {
            this.perspective = perspective;
            if (selectionOnly)
            {
                selectionBounds = doc.SelBounds();
                if (perspective || !doc.HasSel || selectionBounds.IsEmpty)
                    throw new ArgumentException("Select pixels before starting a selection mesh warp.", nameof(selectionOnly));
                // Document selections are value-replaced on edits; keep the draft
                // self-contained for preview and commit.
                selection = (byte[])doc.Mask.Clone();
                Bounds = selectionBounds;
            }
            source = SelectionOnly ? CanvasViewport.Sample(doc.Active.Bmp, selectionBounds, selectionBounds.Size)
                : Px.Clone(doc.Active.Bmp);
            try
            {
                if (SelectionOnly)
                {
                    // Samples outside the source selection must not bleed into
                    // the warp. Fractional selection edges are applied on the
                    // destination, so we don't feather the identity warp twice.
                    var pixels = Px.Get(source);
                    for (int y = 0; y < selectionBounds.Height; y++)
                    for (int x = 0; x < selectionBounds.Width; x++)
                        if (selection[(selectionBounds.Y + y) * doc.W + selectionBounds.X + x] == 0)
                            pixels[y * selectionBounds.Width + x] = 0;
                    Px.Set(source, pixels);
                }
                else if (doc.Active.RasterMask is { } mask)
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
            Columns = perspective ? 2 : Math.Clamp(columns, 2, 8);
            Rows = perspective ? 2 : Math.Clamp(rows, 2, 8);
            Knots = new PointF[Columns * Rows];
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Columns; x++)
                    Knots[y * Columns + x] = new PointF(Bounds.X + Bounds.Width * x / (Columns - 1),
                        Bounds.Y + Bounds.Height * y / (Rows - 1));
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
            int horizontal = perspective ? 6 : Columns - 1;
            int vertical = perspective ? 6 : Rows - 1;
            for (int y = 0; y < vertical; y++)
            for (int x = 0; x < horizontal; x++)
            {
                float u0 = (float)x / horizontal, v0 = (float)y / vertical;
                float u1 = (float)(x + 1) / horizontal, v1 = (float)(y + 1) / vertical;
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

            float px = u * (Columns - 1), py = v * (Rows - 1);
            int ix = Math.Min((int)px, Columns - 2), iy = Math.Min((int)py, Rows - 2);
            int top = iy * Columns + ix;
            return Mix(Mix(Knots[top], Knots[top + 1], px - ix),
                Mix(Knots[top + Columns], Knots[top + Columns + 1], px - ix), py - iy);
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

        /// <summary>Replace only selected pixels in the target viewport. The target
        /// contains the original raster, not a previously warped frame.</summary>
        internal bool RenderSelectionInto(Bitmap target, Rectangle viewport)
        {
            if (!SelectionOnly || !Modified || !viewport.IntersectsWith(selectionBounds)) return false;
            int width = target.Width, height = target.Height;
            using var warped = Px.Make(width, height);
            using (var g = Graphics.FromImage(warped))
            {
                float sx = (float)width / viewport.Width, sy = (float)height / viewport.Height;
                using var mapping = new Matrix(sx, 0, 0, sy, -viewport.X * sx, -viewport.Y * sy);
                g.Transform = mapping;
                Draw(g);
            }

            var pixels = Px.Get(target);
            var updates = Px.Get(warped);
            bool changed = false;
            for (int y = 0; y < height; y++)
            {
                int sy = viewport.Y + (int)(((long)y * 2 + 1) * viewport.Height / (2L * height));
                if (sy < selectionBounds.Top || sy >= selectionBounds.Bottom) continue;
                for (int x = 0; x < width; x++)
                {
                    int sx = viewport.X + (int)(((long)x * 2 + 1) * viewport.Width / (2L * width));
                    if (sx < selectionBounds.Left || sx >= selectionBounds.Right) continue;
                    byte cover = selection[sy * Document.W + sx];
                    if (cover == 0) continue;
                    int i = y * width + x;
                    int result = MixCoverage(pixels[i], updates[i], cover);
                    if (result == pixels[i]) continue;
                    pixels[i] = result;
                    changed = true;
                }
            }
            if (changed) Px.Set(target, pixels);
            return changed;
        }

        private static int MixCoverage(int original, int warped, int amount)
        {
            if (amount == 255) return warped;
            // Crossfade premultiplied color, not straight RGB. In particular,
            // warp transparency must not darken soft edges or retain old alpha.
            int oldWeight = (original >>> 24) * (255 - amount);
            int newWeight = (warped >>> 24) * amount;
            int total = oldWeight + newWeight;
            if (total == 0) return 0;
            int Channel(int shift) => ((((original >> shift) & 255) * oldWeight +
                ((warped >> shift) & 255) * newWeight) + total / 2) / total;
            return ((total + 127) / 255) << 24 | Channel(16) << 16 | Channel(8) << 8 | Channel(0);
        }

        internal unsafe bool CommitSelection()
        {
            using var edited = CanvasViewport.Sample(Layer.Bmp, selectionBounds, selectionBounds.Size);
            if (!RenderSelectionInto(edited, selectionBounds)) return false;
            var pixels = Px.Get(edited);
            // Do not rewrite zero-coverage pixels, even inside the bounding
            // rectangle. A blit could normalize their unassociated RGB.
            var target = Layer.Bmp.LockBits(selectionBounds, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < target.Height; y++)
                {
                    var row = (int*)((byte*)target.Scan0 + (long)y * target.Stride);
                    int maskRow = (selectionBounds.Top + y) * Document.W + selectionBounds.Left;
                    for (int x = 0; x < target.Width; x++)
                        if (selection[maskRow + x] != 0)
                            row[x] = pixels[y * target.Width + x];
                }
            }
            finally { Layer.Bmp.UnlockBits(target); }
            return true;
        }

        internal override void Commit()
        {
            if (SelectionOnly) { CommitSelection(); return; }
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
