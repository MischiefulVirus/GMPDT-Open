// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PaintClone
{
    // The linked editor-art sources use these three colors from ThemeSettings.cs's Black preset.
    internal static class EditorTheme
    {
        internal static Color Window => Color.Black;
        internal static Color Text => Color.FromArgb(242, 242, 242);
        internal static Color Accent => Color.FromArgb(218, 218, 218);
    }

    // Keep this geometry aligned with CanvasEdits.cs's icon-only helpers. The WinForms
    // ShapeCanvasEdit itself cannot be linked because its editor lifecycle depends on MainForm.
    internal static class ShapeCanvasEdit
    {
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
    // Integer point overloads provided by GDI+ but not needed by the shared raster engine.
    internal static class IconDrawingExtensions
    {
        internal static void DrawClosedCurve(this Graphics g, Pen pen, Point[] points,
            float tension, FillMode mode) =>
            g.DrawClosedCurve(pen, Array.ConvertAll(points, point => new PointF(point.X, point.Y)), tension, mode);

        internal static void FillClosedCurve(this Graphics g, Brush brush, Point[] points) =>
            g.FillClosedCurve(brush, Array.ConvertAll(points, point => new PointF(point.X, point.Y)));
    }

    // WinForms drawing method copied without its WinForms-only ComboBox.
    internal static partial class EditorIcons
    {
        internal static Bitmap ForBlend(BlendMode mode) => Get("Blend:" + mode);

        private static bool DrawBlend(string name, Graphics g, Pen line, Pen emphasis)
        {
            if (!name.StartsWith("Blend:", StringComparison.Ordinal) ||
                !Enum.TryParse(name.AsSpan(6), out BlendMode mode)) return false;
            string mark = mode switch
            {
                BlendMode.Normal => "=", BlendMode.Multiply => "×", BlendMode.Additive => "+",
                BlendMode.ColorBurn => "▼", BlendMode.ColorDodge => "△", BlendMode.Overlay => "◐",
                BlendMode.Difference => "Δ", BlendMode.Negation => "−", BlendMode.Lighten => "↑",
                BlendMode.Darken => "↓", BlendMode.Screen => "▥", BlendMode.Xor => "⊕",
                BlendMode.Reflect => "↔", BlendMode.Glow => "✦", BlendMode.LinearBurn => "↘",
                BlendMode.DarkerColor => "◆", BlendMode.LighterColor => "◇", BlendMode.SoftLight => "∿",
                BlendMode.VividLight => "!", BlendMode.LinearLight => "↗", BlendMode.PinLight => "⌇",
                BlendMode.HardMix => "▦", BlendMode.Divide => "÷", BlendMode.Hue => "H",
                BlendMode.Saturation => "S", BlendMode.Color => "C", BlendMode.Luminosity => "L",
                _ => "·"
            };
            if (mode is BlendMode.Hue or BlendMode.Saturation or BlendMode.Color or BlendMode.Luminosity)
                g.DrawEllipse(emphasis, 2, 2, 15, 15);
            else
            {
                g.DrawLine(emphasis, 2, 16, 6, 16);
                g.DrawLine(line, 2, 12, 2, 16);
            }
            using var brush = new SolidBrush(line.Color);
            using var font = new Font("Segoe UI Symbol", 13, FontStyle.Regular, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(mark, font, brush, new RectangleF(3, 0, 15, 17), format);
            return true;
        }
    }
}
