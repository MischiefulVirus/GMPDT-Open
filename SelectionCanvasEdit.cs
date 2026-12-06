using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PaintClone
{
    internal sealed class SelectionCanvasEdit : CanvasEdit
    {
        private readonly Rectangle source;
        private readonly byte[] originalMask;
        private readonly bool pixels, copy;
        private readonly MainForm form;
        private readonly Bitmap floating, cleared;
        private readonly GraphicsPath outline;

        internal override bool RequiresDestinationPreview => pixels;
        internal override bool ManagesSelection => true;
        internal override bool SelectionOnly => !pixels;
        internal override bool HasContent => Bounds != source;

        internal SelectionCanvasEdit(MainForm form, Document doc, bool pixels, bool copy)
            : base(doc, pixels ? (copy ? "Transform Copy of Selected Pixels" : "Transform Selected Pixels")
                : "Transform Selection", doc.SelBounds())
        {
            this.form = form;
            this.pixels = pixels;
            this.copy = copy;
            source = doc.SelBounds();
            originalMask = doc.Mask;
            outline = doc.Outline()?.Clone() as GraphicsPath;
            try
            {
                if (!pixels) return;
                using var selection = CanvasViewport.Sample(doc.Active.Bmp, source, source.Size);
                int[] data = Px.Get(selection);
                int[] lifted = new int[data.Length];
                for (int y = 0; y < source.Height; y++)
                    for (int x = 0; x < source.Width; x++)
                    {
                        int index = y * source.Width + x, color = data[index];
                        int m = SelectionAt(x, y);
                        int alpha = color >>> 24;
                        int rgb = color & 0xFFFFFF;
                        lifted[index] = rgb | ((alpha * m / 255) << 24);
                        if (!copy) data[index] = rgb | ((alpha * (255 - m) / 255) << 24);
                    }
                floating = Px.Make(source.Width, source.Height);
                Px.Set(floating, lifted);
                if (copy) return;
                cleared = Px.Make(source.Width, source.Height);
                Px.Set(cleared, data);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal override bool CanFlip => true;

        internal override void Draw(Graphics g)
        {
            if (!pixels || !HasContent) return;
            var state = g.Save();
            try
            {
                g.PixelOffsetMode = PixelOffsetMode.Half;
                if (!copy)
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.DrawImage(cleared, source, 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                }
                g.CompositingMode = CompositingMode.SourceOver;
                g.InterpolationMode = form.O.SelectionResample;
                g.DrawImage(floating, ImageCorners(), new RectangleF(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
            }
            finally { g.Restore(state); }
        }

        internal override void Commit()
        {
            if (pixels) base.Commit();
            if (originalMask == null) return;
            byte[] result = new byte[Document.W * Document.H];
            var destination = Rectangle.Intersect(Rectangle.FromLTRB((int)Math.Floor(Bounds.Left),
                (int)Math.Floor(Bounds.Top), (int)Math.Ceiling(Bounds.Right), (int)Math.Ceiling(Bounds.Bottom)),
                new Rectangle(0, 0, Document.W, Document.H));
            bool any = false;
            for (int y = destination.Top; y < destination.Bottom; y++)
            {
                int sy = (int)Math.Floor((y + 0.5 - Bounds.Y) * source.Height / Bounds.Height);
                if (sy < 0 || sy >= source.Height) continue;
                for (int x = destination.Left; x < destination.Right; x++)
                {
                    int sx = (int)Math.Floor((x + 0.5 - Bounds.X) * source.Width / Bounds.Width);
                    if (sx < 0 || sx >= source.Width) continue;
                    byte m = SelectionAt(FlipX ? source.Width - 1 - sx : sx, FlipY ? source.Height - 1 - sy : sy);
                    if (m == 0) continue;
                    any = true;
                    result[y * Document.W + x] = m;
                }
            }
            Document.Mask = any ? result : null;
        }

        internal GraphicsPath TransformedOutline()
        {
            if (outline == null) return null;
            var path = (GraphicsPath)outline.Clone();
            float sx = Bounds.Width / source.Width, sy = Bounds.Height / source.Height;
            if (FlipX) sx = -sx;
            if (FlipY) sy = -sy;
            using var matrix = new Matrix(sx, 0, 0, sy,
                (FlipX ? Bounds.Right : Bounds.Left) - source.X * sx,
                (FlipY ? Bounds.Bottom : Bounds.Top) - source.Y * sy);
            path.Transform(matrix);
            return path;
        }

        private byte SelectionAt(int x, int y) => originalMask == null
            ? (byte)255 : originalMask[(source.Y + y) * Document.W + source.X + x];

        public override void Dispose()
        {
            floating?.Dispose();
            cleared?.Dispose();
            outline?.Dispose();
        }
    }
}
