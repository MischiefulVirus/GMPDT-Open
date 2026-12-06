using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaintClone
{
    internal enum RulerKind { Off, Straight, Circular, Elliptical, Radial, Mirror, Kaleidoscope, Array, PerspectiveArray }

    internal sealed class RulerStroke
    {
        private readonly RulerKind kind;
        private readonly PointF center, start;
        private readonly float angle, aspect, gap;
        private readonly int repeat;
        private readonly float radius;
        internal int Passes => kind switch { RulerKind.Mirror => 2, RulerKind.Kaleidoscope or RulerKind.Array or RulerKind.PerspectiveArray => repeat, _ => 1 };

        internal RulerStroke(Opts opts, Document doc, PointF down)
        {
            kind = opts.Ruler;
            center = opts.RulerAnchor ?? new PointF(doc.W / 2f, doc.H / 2f);
            start = down;
            angle = opts.RulerAngle * MathF.PI / 180;
            aspect = kind == RulerKind.Elliptical ? opts.RulerAspect : 1;
            gap = opts.RulerSpacing;
            repeat = opts.RulerCopies;
            float x = start.X - center.X, y = (start.Y - center.Y) / aspect;
            radius = MathF.Sqrt(x*x + y*y);
        }

        internal PointF Point(PointF p, int index)
        {
            float x = p.X - center.X, y = p.Y - center.Y;
            float c = MathF.Cos(angle), s = MathF.Sin(angle);
            switch (kind)
            {
                case RulerKind.Straight:
                    float along = (p.X - start.X) * c + (p.Y - start.Y) * s;
                    return new PointF(start.X + along * c, start.Y + along * s);
                case RulerKind.Radial:
                    float vx = start.X - center.X, vy = start.Y - center.Y, length = vx*vx + vy*vy;
                    if (length < .01f) return p;
                    float t = Math.Max(0, (x*vx + y*vy) / length);
                    return new PointF(center.X + vx*t, center.Y + vy*t);
                case RulerKind.Circular: case RulerKind.Elliptical:
                    float a = MathF.Atan2(y / aspect, x);
                    return radius < .01f ? p : new PointF(center.X + radius*MathF.Cos(a), center.Y + radius*MathF.Sin(a)*aspect);
                case RulerKind.Mirror:
                    if (index == 0) return p;
                    float forward = x*c + y*s, normal = -x*s + y*c;
                    return new PointF(center.X + forward*c + normal*s, center.Y + forward*s - normal*c);
                case RulerKind.Kaleidoscope:
                    if (index == 0) return p;
                    if ((index & 1) != 0)
                    {
                        float a1 = x*c + y*s, b1 = -x*s + y*c;
                        x = a1*c + b1*s;
                        y = a1*s - b1*c;
                    }
                    float turn = index * MathF.PI * 2 / repeat;
                    return new PointF(center.X + x*MathF.Cos(turn)-y*MathF.Sin(turn), center.Y + x*MathF.Sin(turn)+y*MathF.Cos(turn));
                case RulerKind.Array:
                    return new PointF(p.X + c*gap*index, p.Y + s*gap*index);
                case RulerKind.PerspectiveArray:
                    float scale = 1 / (1 + index * gap / 180);
                    return new PointF(center.X + x*scale, center.Y + y*scale);
                default: return p;
            }
        }
    }

    partial class MainForm
    {
        private ToolStripMenuItem RulerMenu() => Sub("Drawing ruler",
            M("Configure Ruler…", Keys.None, ConfigureRuler),
            M("Set Ruler Anchor on Canvas", Keys.None, () => SetTool("Ruler Anchor")),
            M("Clear Ruler", Keys.None, () => { O.Ruler = RulerKind.Off; Canvas.Invalidate(); }));

        private void ConfigureRuler()
        {
            var type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            type.Items.AddRange(new[] { "Off", "Straight", "Circular", "Elliptical", "Radial", "Mirror",
                "Kaleidoscope", "Array", "Perspective array" });
            type.SelectedIndex = (int)O.Ruler;
            var angle = Dlg.Num((decimal)O.RulerAngle, 0, 360);
            var copies = Dlg.Num(O.RulerCopies, 2, 12);
            var spacing = Dlg.Num((decimal)O.RulerSpacing, 1, 2000);
            var aspect = Dlg.Num((decimal)O.RulerAspect, .10m, 5);
            aspect.DecimalPlaces = 2;
            if (!Dlg.Show(this,"Drawing ruler",("Mode",type),("Angle",angle),("Copies",copies),("Spacing",spacing),("Ellipse ratio",aspect))) return;
            O.Ruler = (RulerKind)type.SelectedIndex;
            O.RulerAngle = (float)angle.Value;
            O.RulerCopies = (int)copies.Value;
            O.RulerSpacing = (float)spacing.Value;
            O.RulerAspect = (float)aspect.Value;
            Canvas.Invalidate();
        }

        internal void DrawRuler(Graphics g)
        {
            var doc = Doc;
            if (doc == null || O.Ruler == RulerKind.Off) return;
            var center = O.RulerAnchor ?? new PointF(doc.W/2f, doc.H/2f);
            var state = g.Save();
            try
            {
                g.SetClip(new Rectangle(0,0,doc.W,doc.H),CombineMode.Intersect);
                using var pen = new Pen(Color.FromArgb(165, 125, 219, 251), 1 / Canvas.Zoom) { DashStyle = DashStyle.Dash };
                float length = Math.Max(doc.W, doc.H) * 2f;
                float angle = O.RulerAngle*MathF.PI/180;
                int rays = O.Ruler is RulerKind.Radial or RulerKind.PerspectiveArray ? 8 :
                    O.Ruler == RulerKind.Kaleidoscope ? O.RulerCopies : 1;
                if (O.Ruler is RulerKind.Circular or RulerKind.Elliptical)
                {
                    float a = O.Ruler == RulerKind.Elliptical ? O.RulerAspect : 1;
                    for (int i=1;i<=3;i++)
                    {
                        float r=i*Math.Min(doc.W,doc.H)/8f;
                        g.DrawEllipse(pen,center.X-r,center.Y-r*a,2*r,2*r*a);
                    }
                }
                else for (int i=0;i<rays;i++)
                {
                    float a=angle+i*MathF.PI*2/rays;
                    float dx=MathF.Cos(a)*length,dy=MathF.Sin(a)*length;
                    g.DrawLine(pen,rays==1?new PointF(center.X-dx,center.Y-dy):center,new PointF(center.X+dx,center.Y+dy));
                }
                float size=5/Canvas.Zoom;
                g.DrawEllipse(pen,center.X-size,center.Y-size,size*2,size*2);
            }
            finally { g.Restore(state); }
        }
    }

    internal sealed class RulerAnchorTool : Tool
    {
        internal RulerAnchorTool(MainForm form) : base(form,"Ruler Anchor") { }
        public override void Down(MouseEventArgs e,PointF p)
        {
            O.RulerAnchor = p;
            F.SetTool("Paintbrush");
            C.Invalidate();
        }
    }
}
