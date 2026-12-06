using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace PaintClone
{
    internal static class SelectionMask
    {
        internal static byte[] Morph(byte[] source, int w, int h, int radius, bool expand)
        {
            var intermediate = new byte[source.Length];
            var result = new byte[source.Length];
            Scan(source, intermediate, h, w, w, 1);
            Scan(intermediate, result, w, h, 1, w);
            return result;

            void Scan(byte[] input, byte[] output, int lines, int length, int lineStride, int sampleStride)
            {
                var deque = new int[length + radius * 2];
                for (int line = 0; line < lines; line++)
                {
                    if ((line & 15) == 0) Fx.CheckRenderCancellation();
                    int origin = line * lineStride, first = 0, tail = 0;
                    for (int i = -radius; i < length + radius; i++)
                    {
                        byte value = Read(i);
                        while (first < tail && (expand ? Read(deque[tail - 1]) <= value : Read(deque[tail - 1]) >= value)) tail--;
                        deque[tail++] = i;
                        while (deque[first] < i - radius * 2) first++;
                        if (i >= radius) output[origin + (i - radius) * sampleStride] = Read(deque[first]);
                    }
                    byte Read(int index) => (uint)index < (uint)length ? input[origin + index * sampleStride] : (byte)0;
                }
            }
        }
    }

    internal sealed class RetouchTool : Tool
    {
        private readonly int mode;
        private Document document;
        private Layer layer;
        private PointF last;
        private MouseButtons button;
        private bool changed;

        internal RetouchTool(MainForm form, string name, int mode) : base(form, name)
        {
            this.mode = mode;
            Flags = "WAR";
        }

        public override void Down(MouseEventArgs e, PointF p)
        {
            if (document != null) return;
            document = D;
            layer = D.Active;
            last = p;
            button = e.Button;
            changed = false;
            C.Capture = true;
            if (mode == 1) { Dab(p, p); if (changed) document.Touch(); }
            C.Invalidate();
        }

        public override void Move(MouseEventArgs e, PointF p)
        {
            if (document == null || D != document || document.Active != layer || (e.Button & button) == 0 || p == last) return;
            float dx = p.X - last.X, dy = p.Y - last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            int count = Math.Clamp((int)Math.Ceiling(distance / Math.Max(2, O.Width / 8)), 1, 65);
            PointF old = last;
            for (int i = 1; i <= count; i++)
            {
                PointF point = new PointF(last.X + dx * i / count, last.Y + dy * i / count);
                Dab(old, point);
                old = point;
            }
            last = p;
            if (changed) document.Touch();
            C.Invalidate();
        }

        public override void Up(MouseEventArgs e, PointF p)
        {
            if (document == null || e.Button != button) return;
            Move(e, p);
            CaptureLost();
            if (C.Capture) C.Capture = false;
        }

        public override void CaptureLost()
        {
            var doc = document;
            document = null;
            if (changed && doc == D && doc != null && doc.Active == layer)
                doc.Commit(Name, preserveLayerAlpha: false);
        }

        private unsafe void Dab(PointF start, PointF center)
        {
            float radius = Math.Clamp(O.Width * .5f, 1, 180);
            float dx = center.X - start.X, dy = center.Y - start.Y, strength = O.Retouch / 100f;
            int halo = Math.Max(2, (int)Math.Ceiling(mode == 1 ? radius / 3 : Math.Max(Math.Abs(dx), Math.Abs(dy)) * 2));
            int w = D.W, h = D.H;
            int l = Math.Max(0, (int)Math.Floor(center.X - radius - halo));
            int t = Math.Max(0, (int)Math.Floor(center.Y - radius - halo));
            int r = Math.Min(w, (int)Math.Ceiling(center.X + radius + halo));
            int b = Math.Min(h, (int)Math.Ceiling(center.Y + radius + halo));
            if (l >= r || t >= b || strength == 0) return;
            int regionWidth = r - l;
            var copy = new int[regionWidth * (b - t)];
            var data = layer.Bmp.LockBits(Rectangle.FromLTRB(l, t, r, b), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = t; y < b; y++)
                    new ReadOnlySpan<int>((void*)(data.Scan0 + (y - t) * data.Stride), regionWidth)
                        .CopyTo(copy.AsSpan((y - t) * regionWidth));
                for (int y = Math.Max(t, (int)Math.Floor(center.Y - radius)); y < b && y < center.Y + radius; y++)
                    for (int x = Math.Max(l, (int)Math.Floor(center.X - radius)); x < r && x < center.X + radius; x++)
                    {
                        float px = x + .5f - center.X, py = y + .5f - center.Y;
                        float falloff = 1 - (px * px + py * py) / (radius * radius);
                        if (falloff <= 0) continue;
                        int mask = D.Mask == null ? 255 : D.Mask[y * w + x];
                        if (mask == 0) continue;
                        int before = At(x, y);
                        int target;
                        if (mode == 1)
                        {
                            int ar = 0, rr = 0, gg = 0, bb = 0;
                            int step = Math.Max(1, (int)(radius / 5));
                            for (int yy = -step; yy <= step; yy += step)
                                for (int xx = -step; xx <= step; xx += step)
                                {
                                    int c = At(x + xx, y + yy);
                                    int alpha = c >>> 24;
                                    ar += alpha;
                                    rr += ((c >> 16) & 255) * alpha;
                                    gg += ((c >> 8) & 255) * alpha;
                                    bb += (c & 255) * alpha;
                                }
                            target = ar == 0 ? 0 : ((ar / 9) << 24) | ((rr / ar) << 16) | ((gg / ar) << 8) | (bb / ar);
                        }
                        else
                        {
                            float shift = mode == 2 ? strength * falloff * 1.7f : 1;
                            float tx = x - dx * shift, ty = y - dy * shift;
                            int ix = (int)MathF.Floor(tx), iy = (int)MathF.Floor(ty);
                            int wx = (int)((tx - ix) * 255), wy = (int)((ty - iy) * 255);
                            target = Px.Lerp(Px.Lerp(At(ix, iy), At(ix + 1, iy), wx),
                                Px.Lerp(At(ix, iy + 1), At(ix + 1, iy + 1), wx), wy);
                        }
                        int result = Px.Lerp(before, target, mode == 2 ? mask : (int)(mask * falloff * strength));
                        if (layer.Settings.AlphaLock) result = Px.WithOriginalAlpha(before, result);
                        if (result == before) continue;
                        ((int*)(data.Scan0 + (y - t) * data.Stride))[x - l] = result;
                        changed = true;
                    }
            }
            finally { layer.Bmp.UnlockBits(data); }
            int At(int x, int y) => copy[(Math.Clamp(y, t, b - 1) - t) * regionWidth + Math.Clamp(x, l, r - 1) - l];
        }
    }

    internal sealed class LassoPaint : Tool
    {
        private readonly bool erase;
        private readonly System.Collections.Generic.List<PointF> points = new System.Collections.Generic.List<PointF>();
        private Document document;
        private MouseButtons button;
        private Color color;

        internal LassoPaint(MainForm form, bool erase) : base(form, erase ? "Lasso Eraser" : "Lasso Fill")
        { this.erase = erase; Flags = "A"; }

        public override void Down(MouseEventArgs e, PointF p)
        {
            if (document != null) return;
            document = D; button = e.Button; color = Main(e);
            points.Clear(); points.Add(p);
            C.Capture = true;
        }
        public override void Move(MouseEventArgs e, PointF p)
        {
            if (document != D || (e.Button & button) == 0) return;
            points.Add(p); C.Invalidate();
        }
        public override void Up(MouseEventArgs e, PointF p)
        {
            if (document == null || document != D || e.Button != button) return;
            points.Add(p);
            if (points.Count >= 3)
            {
                using var path = new GraphicsPath();
                path.AddPolygon(points.ToArray());
                F.ApplyArea(document.MaskFromPath(path, O.AA), color, erase, Name);
            }
            CaptureLost();
            if (C.Capture) C.Capture = false;
        }
        public override void CaptureLost()
        {
            document = null; points.Clear(); C.Invalidate();
        }
        public override void Overlay(Graphics g)
        {
            if (points.Count < 2) return;
            using var pen = new Pen(Color.White, 1 / C.Zoom) { DashStyle = DashStyle.Dash };
            g.DrawLines(pen, points.ToArray());
        }
    }

    internal sealed class EraserBucket : Tool
    {
        internal EraserBucket(MainForm form) : base(form, "Eraser Bucket") { Flags = "T"; }
        public override void Down(MouseEventArgs e, PointF p)
        {
            var point = Pt(p);
            var mask = Px.Flood(Px.Get(D.Active.Bmp), D.W, D.H, point.X, point.Y, O.Tol, O.Contig);
            F.ApplyArea(mask, Color.Transparent, true, Name);
        }
    }

    internal sealed class SelectionBrush : Tool
    {
        private Document document;
        private byte[] original, selection;
        private bool subtract;
        private PointF last;
        private MouseButtons button;

        internal SelectionBrush(MainForm form) : base(form, "Selection Brush") { Flags = "WA"; }
        public override void Down(MouseEventArgs e, PointF p)
        {
            document = D;
            original = document.Mask;
            selection = original == null ? new byte[document.W * document.H] : (byte[])original.Clone();
            subtract = e.Button == MouseButtons.Right || (Control.ModifierKeys & Keys.Alt) != 0;
            button = e.Button;
            last = p;
            C.Capture = true;
            Draw(p, p);
        }
        public override void Move(MouseEventArgs e, PointF p)
        {
            if (document != D || (e.Button & button) == 0) return;
            Draw(last, p); last = p;
        }
        public override void Up(MouseEventArgs e, PointF p)
        {
            if (document == null || document != D || e.Button != button) return;
            Draw(last, p);
            var doc = document;
            document = null;
            if (selection.All(m => m == 0)) doc.Mask = null;
            doc.Commit(Name, false, selectionOnly: true);
            C.Capture = false;
        }
        public override void CaptureLost()
        {
            if (document == null) return;
            var doc = document;
            document = null;
            doc.Mask = original;
            C.Invalidate();
        }
        private void Draw(PointF a, PointF b)
        {
            float r = O.Width / 2 + (O.AA ? .5f : 0);
            int w = document.W, h = document.H;
            float dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
            var bounds = Rectangle.Intersect(new Rectangle(0,0,w,h), Rectangle.FromLTRB(
                (int)MathF.Floor(Math.Min(a.X,b.X)-r), (int)MathF.Floor(Math.Min(a.Y,b.Y)-r),
                (int)MathF.Ceiling(Math.Max(a.X,b.X)+r), (int)MathF.Ceiling(Math.Max(a.Y,b.Y)+r)));
            for (int y=bounds.Top;y<bounds.Bottom;y++)
                for (int x=bounds.Left;x<bounds.Right;x++)
                {
                    float px=x+.5f-a.X,py=y+.5f-a.Y;
                    float t=len==0?0:Math.Clamp((px*dx+py*dy)/len,0,1);
                    px-=dx*t;py-=dy*t;
                    float weight=r-MathF.Sqrt(px*px+py*py);
                    if(weight<=0)continue;
                    int clear=O.AA?(int)(Math.Min(1,weight)*255):255;
                    int i=y*w+x;
                    selection[i]=subtract?(byte)Math.Min(selection[i],255-clear):(byte)Math.Max(selection[i],clear);
                }
            // A new array identity invalidates the cached marching-ants outline.
            document.Mask = (byte[])selection.Clone();
            C.Invalidate();
        }
    }

    partial class MainForm
    {
        private ToolStripMenuItem IllustrationSelection() => Sub("Illustration selection",
            M("Color Range…", Keys.None, SelectColorRange),
            M("Expand Selection…", Keys.None, () => ResizeSelection(true)),
            M("Contract Selection…", Keys.None, () => ResizeSelection(false)),
            M("Fill Enclosed Areas", Keys.None, () => SurroundingFill(false)),
            M("Erase Enclosed Areas", Keys.None, () => SurroundingFill(true)),
            M("Selection Brush", Keys.None, () => SetTool("Selection Brush")));

        internal void ApplyArea(byte[] mask, Color color, bool erase, string title)
        {
            var doc = Doc;
            if (doc == null || doc.Active.Settings.Adjustment != null) return;
            var pixels = Px.Get(doc.Active.Bmp);
            var selection = doc.Mask;
            int ink = color.ToArgb();
            for (int i = 0; i < pixels.Length; i++)
            {
                int amount = selection == null ? mask[i] : (mask[i]*selection[i]+127)/255;
                if (amount == 0) continue;
                int before = pixels[i];
                int result = erase ? (before & 0xFFFFFF) | (((before >>> 24)*(255-amount)/255) << 24)
                    : Px.Over(before, (ink & 0xFFFFFF) | (((ink >>> 24)*amount/255) << 24));
                pixels[i] = doc.Active.Settings.AlphaLock ? Px.WithOriginalAlpha(before,result) : result;
            }
            Px.Set(doc.Active.Bmp,pixels);
            doc.Commit(title,preserveLayerAlpha:false);
        }

        private void SelectColorRange()
        {
            if (Doc == null) return;
            var tolerance = Dlg.Num(32, 0, 255);
            var alpha = new CheckBox();
            if (!Dlg.Show(this, "Select range around primary color", ("Color tolerance", tolerance), ("Compare alpha", alpha))) return;
            FinishPendingOperation();
            var values = Px.Get(O.SampleImg ? Doc.Composite() : Doc.Active.Bmp);
            var mask = new byte[values.Length];
            var c = Primary;
            int t = (int)tolerance.Value;
            for (int i=0;i<values.Length;i++)
            {
                int p=values[i];
                if (Math.Abs(((p>>16)&255)-c.R)<=t && Math.Abs(((p>>8)&255)-c.G)<=t &&
                    Math.Abs((p&255)-c.B)<=t && (!alpha.Checked || Math.Abs((p>>>24)-c.A)<=t)) mask[i]=255;
            }
            Doc.SetSelection(mask,O.Sel);
            Doc.Commit("Color Range Selection",false,selectionOnly:true);
        }

        private void ResizeSelection(bool expand)
        {
            if (Doc?.Mask == null) return;
            var radius = Dlg.Num(5, 1, 400);
            string title = expand ? "Expand Selection" : "Contract Selection";
            if (!Dlg.Show(this,title,("Pixels",radius))) return;
            FinishPendingOperation();
            if (Doc.Mask == null) return;
            var mask=SelectionMask.Morph(Doc.Mask,Doc.W,Doc.H,(int)radius.Value,expand);
            Doc.Mask=mask.Any(m=>m!=0)?mask:null;
            Doc.Commit(title,false,selectionOnly:true);
        }

        private void SurroundingFill(bool erase)
        {
            if (Doc == null || Doc.Active.Settings.Adjustment != null) return;
            FinishPendingOperation();
            var doc=Doc;
            var s=Px.Get(doc.Active.Bmp);
            int w=doc.W,h=doc.H;
            var area=new byte[s.Length];
            var queue=new System.Collections.Generic.Queue<int>();
            bool Open(int i)=>(s[i]>>>24)<128 && (doc.Mask==null || doc.Mask[i]>0);
            void Mark(int x,int y)
            {
                if((uint)x>=(uint)w || (uint)y>=(uint)h)return;
                int i=y*w+x;
                if(area[i]!=0 || !Open(i))return;
                area[i]=1;queue.Enqueue(i);
            }
            for(int x=0;x<w;x++){Mark(x,0);Mark(x,h-1);}
            for(int y=0;y<h;y++){Mark(0,y);Mark(w-1,y);}
            if(doc.Mask!=null)
                for(int y=1;y<h-1;y++)
                    for(int x=1;x<w-1;x++)
                    {
                        int i=y*w+x;
                        if(doc.Mask[i]>0 && (doc.Mask[i-1]==0 || doc.Mask[i+1]==0 || doc.Mask[i-w]==0 || doc.Mask[i+w]==0))
                            Mark(x,y);
                    }
            while(queue.Count>0)
            {
                int i=queue.Dequeue(),x=i%w,y=i/w;
                Mark(x-1,y);Mark(x+1,y);Mark(x,y-1);Mark(x,y+1);
            }
            for(int i=0;i<area.Length;i++)area[i]=area[i]==0&&Open(i)?(byte)255:(byte)0;
            ApplyArea(area,Primary,erase,erase?"Erase Enclosed Areas":"Fill Enclosed Areas");
        }
    }
}
