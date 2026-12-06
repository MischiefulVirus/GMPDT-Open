using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PaintClone
{
    internal abstract class CanvasEdit : IDisposable
    {
        internal readonly Document Document;
        internal readonly Layer Layer;
        internal readonly string Name;
        internal RectangleF Bounds;
        internal bool FlipX, FlipY;
        internal virtual bool CanFlip => false;
        internal PointF[] ImageCorners() => new[]
        {
            new PointF(FlipX ? Bounds.Right : Bounds.Left, FlipY ? Bounds.Bottom : Bounds.Top),
            new PointF(FlipX ? Bounds.Left : Bounds.Right, FlipY ? Bounds.Bottom : Bounds.Top),
            new PointF(FlipX ? Bounds.Right : Bounds.Left, FlipY ? Bounds.Top : Bounds.Bottom)
        };
        internal virtual bool Resizable => true;
        internal virtual bool CompositeOnNewLayer => false;
        internal virtual bool ReplacesLayer => false;
        internal virtual bool RequiresDestinationPreview => false;
        internal virtual bool ManagesSelection => false;
        internal virtual bool SelectionOnly => false;
        internal virtual bool HasContent => Bounds.Width > 0 && Bounds.Height > 0;

        protected CanvasEdit(Document document, string name, RectangleF bounds)
        {
            Document = document;
            Layer = document.Active;
            Name = name;
            Bounds = bounds;
        }

        internal abstract void Draw(Graphics g);
        internal virtual void Commit()
        {
            using var g = Graphics.FromImage(Layer.Bmp);
            Draw(g);
        }
        public virtual void Dispose() { }
    }

    internal sealed class ImageCanvasEdit : CanvasEdit
    {
        private readonly Bitmap image;
        private readonly bool newLayer;
        internal readonly bool Expand;
        internal InterpolationMode Sampling = InterpolationMode.HighQualityBicubic;
        internal override bool CompositeOnNewLayer => newLayer;
        internal override bool CanFlip => true;

        internal ImageCanvasEdit(Document doc, Bitmap image, string name, bool newLayer, bool expand, PointF position)
            : base(doc, name, new RectangleF(position, image.Size))
        {
            this.image = image;
            this.newLayer = newLayer;
            Expand = expand;
        }

        internal override void Draw(Graphics g)
        {
            g.InterpolationMode = Sampling;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(image, ImageCorners(), new RectangleF(PointF.Empty, image.Size), GraphicsUnit.Pixel, attributes);
        }

        internal override void Commit()
        {
            if (Expand)
            {
                int w = Math.Max(Document.W, Math.Clamp((int)Math.Ceiling(Bounds.Right), 1, 20000));
                int h = Math.Max(Document.H, Math.Clamp((int)Math.Ceiling(Bounds.Bottom), 1, 20000));
                if (w != Document.W || h != Document.H) Document.CanvasSize(w, h, 0, 0, commit: false);
            }

            if (newLayer)
            {
                Document.AddLayer(false);
                Document.Active.Name = Name;
            }

            using var g = Graphics.FromImage(Document.Active.Bmp);
            Draw(g);
        }

        public override void Dispose() => image.Dispose();
    }

    internal sealed class TextCanvasEdit : CanvasEdit
    {
        internal string Text = "";
        internal int Caret;
        internal bool RightButton;
        private readonly bool editable, existing;
        internal override bool Resizable => false;
        internal override bool HasContent => Text.Length > 0 || existing;
        internal override bool ReplacesLayer => existing;
        internal override bool CompositeOnNewLayer => editable && !existing;
        internal bool Editable => editable;
        private readonly MainForm form;
        private TextLayerData rasterData;
        private Bitmap raster;
        private Rectangle rasterArea;
        private RectangleF textBounds;

        internal TextCanvasEdit(MainForm form, Document document, PointF position, bool rightButton,
            bool editable, bool existing = false)
            : base(document, "Text", new RectangleF(position, new SizeF(1, 1)))
        {
            this.form = form;
            this.editable = editable;
            this.existing = existing;
            RightButton = rightButton;
        }

        internal TextLayerData Data => new TextLayerData(Text, Bounds.X, Bounds.Y, form.O.TextFont.Name,
            form.O.TextFont.SizeInPoints, (int)form.O.TextFont.Style, (int)form.O.TextAlignment,
            (RightButton ? form.Secondary : form.Primary).ToArgb(), form.O.AA, form.O.TextOutline,
            (RightButton ? form.Primary : form.Secondary).ToArgb(), form.O.LetterSpacing,
            form.O.LineSpacing, form.O.VerticalText);

        internal override void Draw(Graphics g)
        {
            EnsureRaster();
            if (raster != null) g.DrawImage(raster, rasterArea, 0, 0, raster.Width, raster.Height, GraphicsUnit.Pixel);
        }

        internal RectangleF Handles(Graphics g)
        {
            EnsureRaster();
            return textBounds;
        }

        private void EnsureRaster()
        {
            var data = Data;
            if (rasterData == data) return;
            using var measure = Px.Make(1, 1);
            using (var surface = Graphics.FromImage(measure)) textBounds = data.Draw(surface, false);
            float padding = Math.Max(4, data.Size * 1.4f + data.OutlineWidth * 2);
            var bounds = textBounds;
            bounds.Inflate(padding, padding);
            var area = Rectangle.Intersect(Rectangle.FromLTRB((int)Math.Floor(bounds.Left),
                (int)Math.Floor(bounds.Top), (int)Math.Ceiling(bounds.Right), (int)Math.Ceiling(bounds.Bottom)),
                new Rectangle(0, 0, Document.W, Document.H));
            Bitmap next = null;
            if (area.Width > 0 && area.Height > 0 && data.Content.Length > 0)
            {
                next = Px.Make(area.Width, area.Height);
                try
                {
                    using var surface = Graphics.FromImage(next);
                    surface.TranslateTransform(-area.X, -area.Y);
                    data.Draw(surface);
                }
                catch { next.Dispose(); throw; }
            }
            raster?.Dispose();
            raster = next;
            rasterArea = area;
            rasterData = data;
        }

        public override void Dispose() => raster?.Dispose();

        internal override void Commit()
        {
            if (!editable) { base.Commit(); return; }
            var data = Data;
            var bitmap = Px.Make(Document.W, Document.H);
            try
            {
                using var surface = Graphics.FromImage(bitmap);
                Draw(surface);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }

            if (existing)
            {
                var original = Layer.Bmp;
                Layer.Bmp = bitmap;
                original.Dispose();
            }
            else
            {
                string label = Text.Replace("\r", "").Split('\n')[0];
                Document.Layers.Insert(++Document.Cur, new Layer(bitmap,
                    label.Length == 0 ? "Text" : label.Substring(0, Math.Min(35, label.Length)))
                {
                    Settings = new LayerSettings(FolderId: Layer.Settings.FolderId, FolderName: Layer.Settings.FolderName)
                });
            }
            Document.Active.Settings = Document.Active.Settings with { Text = data };
        }
    }

    internal sealed class ShapeCanvasEdit : CanvasEdit
    {
        private readonly MainForm form;
        private readonly int kind;
        private readonly bool reverse, vector, existing;
        internal bool Editable => vector;
        internal override bool ReplacesLayer => existing;
        internal override bool CompositeOnNewLayer => vector && !existing;
        internal readonly List<PointF> Points = new List<PointF>();
        internal PointF Start, End, Control1, Control2;
        internal bool Initial = true;
        internal bool Constrained;
        private RectangleF freehandBounds;
        internal bool Line => kind == 0;
        internal bool Curve => Line && form.O.CurveLine;
        internal override bool HasContent => Line ? Start != End : Bounds.Width > 0 && Bounds.Height > 0;

        internal ShapeCanvasEdit(MainForm form, Document doc, string name, int kind, PointF start, bool reverse, bool vector = false, bool existing = false)
            : base(doc, name, new RectangleF(start, SizeF.Empty))
        {
            this.form = form;
            this.kind = kind;
            this.reverse = reverse;
            this.vector = vector;
            this.existing = existing;
            Start = End = start;
            Points.Add(start);
        }

        internal void SetInitialEnd(PointF p, bool constrained)
        {
            End = p;
            Constrained = constrained && kind != 4;
            float dx = End.X - Start.X, dy = End.Y - Start.Y;
            if (kind == 4)
            {
                if (Points[^1] != p) Points.Add(p);
                float left = Math.Min(Bounds.Left, p.X), top = Math.Min(Bounds.Top, p.Y);
                Bounds = freehandBounds = RectangleF.FromLTRB(left, top, Math.Max(Bounds.Right, p.X), Math.Max(Bounds.Bottom, p.Y));
                return;
            }
            if (Line && Constrained)
            {
                double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                double length = Math.Sqrt(dx * dx + dy * dy);
                dx = (float)(Math.Cos(angle) * length);
                dy = (float)(Math.Sin(angle) * length);
                End = new PointF(Start.X + dx, Start.Y + dy);
            }
            else if (Constrained)
            {
                float size = Math.Max(Math.Abs(dx), Math.Abs(dy));
                End = new PointF(Start.X + MathF.CopySign(size, dx), Start.Y + MathF.CopySign(size, dy));
            }
            UpdateBounds();
            Control1 = new PointF(Start.X + (End.X - Start.X) / 3, Start.Y + (End.Y - Start.Y) / 3);
            Control2 = new PointF(End.X - (End.X - Start.X) / 3, End.Y - (End.Y - Start.Y) / 3);
        }

        internal void UpdateBounds() => Bounds = RectangleF.FromLTRB(Math.Min(Start.X, End.X),
            Math.Min(Start.Y, End.Y), Math.Max(Start.X, End.X), Math.Max(Start.Y, End.Y));

        internal override void Draw(Graphics g)
        {
            var o = form.O;
            Color a = reverse ? form.Secondary : form.Primary, b = reverse ? form.Primary : form.Secondary;
            g.SmoothingMode = o.AA ? SmoothingMode.AntiAlias : SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using var pen = new Pen(a, o.Width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            pen.DashStyle = o.LineStyle;
            if (Line)
            {
                if (Curve) g.DrawBezier(pen, Start, Control1, Control2, End);
                else g.DrawLine(pen, Start, End);
                return;
            }
            if (!HasContent) return;
            var r = Bounds;
            using var path = new GraphicsPath();
            switch (kind)
            {
                case 1: path.AddRectangle(r); break;
                case 2:
                    float d = Math.Min(40f, Math.Min(r.Width, r.Height));
                    path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                    path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    break;
                case 3: path.AddEllipse(r); break;
                case 4:
                    if (Points.Count < 2) return;
                    var points = Points.Select(p => new PointF(
                        r.X + (p.X - freehandBounds.X) * r.Width / Math.Max(0.001f, freehandBounds.Width),
                        r.Y + (p.Y - freehandBounds.Y) * r.Height / Math.Max(0.001f, freehandBounds.Height))).ToArray();
                    if (points.Length == 2) { g.DrawLines(pen, points); return; }
                    path.AddPolygon(points);
                    break;
                case 5: AddPolygon(path, r, 3); break;
                case 6: AddPolygon(path, r, 4); break;
                case 7: AddPolygon(path, r, 5); break;
                case 8: AddPolygon(path, r, 6); break;
                case 9: AddPolygon(path, r, 5, 0.43); break;
                case 10: AddPolygon(path, r, 8); break;
                case 11:
                    path.AddPolygon(Map(r, new[] { (0f,.28f), (.58f,.28f), (.58f,0f), (1f,.5f), (.58f,1f), (.58f,.72f), (0f,.72f) }));
                    break;
                case 12:
                    path.AddPolygon(Map(r, new[] { (.33f,0f), (.67f,0f), (.67f,.33f), (1f,.33f), (1f,.67f), (.67f,.67f), (.67f,1f), (.33f,1f), (.33f,.67f), (0f,.67f), (0f,.33f), (.33f,.33f) }));
                    break;
                default: DrawPreset(path, r, kind); break;
            }
            if (o.Fill >= 1) using (var brush = new SolidBrush(o.Fill == 2 ? b : a)) g.FillPath(brush, path);
            if (o.Fill != 1) g.DrawPath(pen, path);
        }

        internal override void Commit()
        {
            if (!vector) { base.Commit(); return; }
            var geometry = new System.Collections.Generic.List<float>();
            foreach (var p in new[] { Start, End, Control1, Control2,
                freehandBounds.Location, new PointF(freehandBounds.Width, freehandBounds.Height) }.Concat(Points))
            {
                geometry.Add(p.X);
                geometry.Add(p.Y);
            }
            var a = reverse ? form.Secondary : form.Primary;
            var b = reverse ? form.Primary : form.Secondary;
            var model = new ShapeLayerData(kind, a.ToArgb(), b.ToArgb(), form.O.Width, form.O.Fill,
                (int)form.O.LineStyle, form.O.AA, form.O.CurveLine, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height,
                geometry.ToArray());
            var bitmap = Px.Make(Document.W, Document.H);
            try
            {
                using var g = Graphics.FromImage(bitmap);
                Draw(g);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            if (existing)
            {
                var previous = Layer.Bmp;
                Layer.Bmp = bitmap;
                previous.Dispose();
            }
            else
            {
                Document.Layers.Insert(++Document.Cur, new Layer(bitmap, Name)
                {
                    Settings = new LayerSettings(FolderId: Layer.Settings.FolderId, FolderName: Layer.Settings.FolderName)
                });
            }
            Document.Active.Settings = Document.Active.Settings with { Shape = model };
        }

        internal static ShapeCanvasEdit Restore(MainForm form, Document document, ShapeLayerData data)
        {
            if (data.Kind < 0 || data.Kind >= Names.Length || data.Geometry is not { Length: >= 12 } ||
                data.Geometry.Length % 2 != 0 || data.Geometry.Any(a => !float.IsFinite(a))) return null;
            PointF Read(int i) => new PointF(data.Geometry[i], data.Geometry[i + 1]);
            var edit = new ShapeCanvasEdit(form, document, Names[data.Kind], data.Kind, Read(0), false, true, true)
            {
                Initial = false, End = Read(2), Control1 = Read(4), Control2 = Read(6),
                freehandBounds = new RectangleF(Read(8), new SizeF(data.Geometry[10], data.Geometry[11])),
                Bounds = new RectangleF(data.X, data.Y, data.W, data.H)
            };
            edit.Points.Clear();
            for (int i = 12; i < data.Geometry.Length; i += 2) edit.Points.Add(Read(i));
            return edit;
        }

        internal static string[] Names => new[] { "Line", "Rectangle", "Rounded Rectangle", "Ellipse", "Freeform Shape",
            "Triangle", "Diamond", "Pentagon", "Hexagon", "Star", "Octagon", "Arrow", "Cross",
            "Trapezoid", "Parallelogram", "Right Triangle", "Heptagon", "Three-point Star",
            "Four-point Star", "Six-point Star", "Notched Arrow", "Pentagon Arrow", "Chevron Arrow",
            "Rectangular Callout", "Rounded Callout", "Ellipse Callout", "Cloud Callout",
            "Lightning Bolt", "Check Mark", "Multiply", "Gear", "Heart" };

        internal static void DrawPreset(GraphicsPath path, RectangleF r, int kind)
        {
            PointF P(float x, float y) => new PointF(r.X + x * r.Width, r.Y + y * r.Height);
            void Polygon(params (float x, float y)[] vertices) => path.AddPolygon(Map(r, vertices));
            void Bezier((float x, float y) a, (float x, float y) c1, (float x, float y) c2, (float x, float y) b) =>
                path.AddBezier(P(a.x, a.y), P(c1.x, c1.y), P(c2.x, c2.y), P(b.x, b.y));
            switch (kind)
            {
                case 13: Polygon((.22f,0),(.78f,0),(1,1),(0,1)); break;
                case 14: Polygon((.25f,0),(1,0),(.75f,1),(0,1)); break;
                case 15: Polygon((0,0),(1,1),(0,1)); break;
                case 16: AddPolygon(path, r, 7); break;
                case 17: AddPolygon(path, r, 3, 0.4); break;
                case 18: AddPolygon(path, r, 4, 0.42); break;
                case 19: AddPolygon(path, r, 6, 0.48); break;
                case 20: Polygon((0,.23f),(.56f,.23f),(.56f,0),(1,.5f),(.56f,1),(.56f,.77f),(0,.77f),(.19f,.5f)); break;
                case 21: Polygon((0,0),(.62f,0),(1,.5f),(.62f,1),(0,1)); break;
                case 22: Polygon((0,0),(.39f,0),(1,.5f),(.39f,1),(0,1),(.59f,.5f)); break;
                case 23: Polygon((0,0),(1,0),(1,.75f),(.55f,.75f),(.29f,1),(.32f,.75f),(0,.75f)); break;
                case 24:
                    Bezier((.13f,0),(.04f,0),(0,.05f),(0,.15f)); path.AddLine(P(0,.15f),P(0,.60f));
                    Bezier((0,.60f),(0,.72f),(.06f,.76f),(.16f,.76f));
                    path.AddLines(new[] { P(.16f,.76f),P(.33f,.76f),P(.27f,1),P(.57f,.76f),P(.85f,.76f) });
                    Bezier((.85f,.76f),(.95f,.76f),(1,.72f),(1,.60f)); path.AddLine(P(1,.60f),P(1,.15f));
                    Bezier((1,.15f),(1,.05f),(.95f,0),(.85f,0)); path.CloseFigure();
                    break;
                case 25:
                    Bezier((.5f,0),(.8f,0),(1,.14f),(1,.39f));
                    Bezier((1,.39f),(1,.62f),(.85f,.76f),(.60f,.79f));
                    path.AddLines(new[] { P(.60f,.79f), P(.30f,1), P(.34f,.77f) });
                    Bezier((.34f,.77f),(.12f,.72f),(0,.57f),(0,.39f));
                    Bezier((0,.39f),(0,.14f),(.21f,0),(.5f,0)); path.CloseFigure();
                    break;
                case 26:
                    Bezier((.21f,.23f),(.14f,.04f),(.49f,-.04f),(.58f,.12f));
                    Bezier((.58f,.12f),(.81f,-.02f),(1,.15f),(.9f,.34f));
                    Bezier((.9f,.34f),(1.08f,.46f),(.99f,.73f),(.81f,.74f));
                    Bezier((.81f,.74f),(.75f,.9f),(.53f,.92f),(.45f,.77f));
                    path.AddLines(new[] { P(.45f,.77f), P(.26f,1), P(.29f,.77f) });
                    Bezier((.29f,.77f),(.08f,.85f),(-.01f,.65f),(.07f,.54f));
                    Bezier((.07f,.54f),(-.08f,.36f),(.04f,.20f),(.21f,.23f)); path.CloseFigure();
                    break;
                case 27: Polygon((.50f,0),(.82f,0),(.59f,.40f),(.88f,.40f),(.25f,1),(.43f,.56f),(.12f,.56f)); break;
                case 28: Polygon((0,.52f),(.16f,.38f),(.38f,.64f),(.84f,.03f),(1,.15f),(.38f,.97f)); break;
                case 29: Polygon((.16f,0),(.50f,.34f),(.84f,0),(1,.16f),(.66f,.5f),(1,.84f),(.84f,1),(.50f,.66f),(.16f,1),(0,.84f),(.34f,.5f),(0,.16f)); break;
                case 30:
                    const int teeth = 10;
                    var points = new PointF[teeth * 4];
                    for (int i = 0; i < points.Length; i++)
                    {
                        double angle = i * Math.PI * 2 / points.Length;
                        double radius = i % 4 is 1 or 2 ? .5 : .39;
                        points[i] = P(.5f + (float)(Math.Cos(angle) * radius), .5f + (float)(Math.Sin(angle) * radius));
                    }
                    path.AddPolygon(points);
                    path.AddEllipse(r.X + r.Width * .35f, r.Y + r.Height * .35f, r.Width * .3f, r.Height * .3f);
                    break;
                case 31:
                    Bezier((.5f,.21f),(.28f,-.15f),(-.14f,.01f),(.03f,.46f));
                    Bezier((.03f,.46f),(.12f,.69f),(.35f,.83f),(.5f,1));
                    Bezier((.5f,1),(.65f,.83f),(.88f,.69f),(.97f,.46f));
                    Bezier((.97f,.46f),(1.14f,.01f),(.72f,-.15f),(.5f,.21f));
                    path.CloseFigure();
                    break;
            }
        }

        private static PointF[] Map(RectangleF r, (float x, float y)[] vertices) =>
            vertices.Select(p => new PointF(r.X + p.x * r.Width, r.Y + p.y * r.Height)).ToArray();

        internal static void AddPolygon(GraphicsPath path, RectangleF r, int count, double inner = 1)
        {
            int n = inner == 1 ? count : count * 2;
            var points = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                double angle = i * Math.PI * 2 / n - Math.PI / 2;
                double radius = i % 2 == 0 ? 1 : inner;
                points[i] = new PointF((float)(Math.Cos(angle) * radius), (float)(Math.Sin(angle) * radius));
            }
            float left = points.Min(p => p.X), top = points.Min(p => p.Y);
            float w = points.Max(p => p.X) - left, h = points.Max(p => p.Y) - top;
            path.AddPolygon(Map(r, points.Select(p => ((p.X - left) / w, (p.Y - top) / h)).ToArray()));
        }
    }
}
