// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PaintClone
{
    /// <summary>
    /// Shape path geometry and numeric preset ordering from WinForms ShapeCanvasEdit.
    /// Keep its presets and normalized coordinates in sync with CanvasEdits.cs.
    /// </summary>
    internal static class OriginalShapeGeometry
    {
        internal static IReadOnlyList<string> Names { get; } = Array.AsReadOnly(new[] { "Line", "Rectangle", "Rounded Rectangle", "Ellipse", "Freeform Shape",
            "Triangle", "Diamond", "Pentagon", "Hexagon", "Star", "Octagon", "Arrow", "Cross",
            "Trapezoid", "Parallelogram", "Right Triangle", "Heptagon", "Three-point Star",
            "Four-point Star", "Six-point Star", "Notched Arrow", "Pentagon Arrow", "Chevron Arrow",
            "Rectangular Callout", "Rounded Callout", "Ellipse Callout", "Cloud Callout",
            "Lightning Bolt", "Check Mark", "Multiply", "Gear", "Heart" });

        /// <summary>Append raw points during the initial freeform pointer gesture only.</summary>
        internal static RectangleF AppendFreeformPoint(List<PointF> points, PointF point, RectangleF originalBounds)
        {
            if (points.Count == 0)
            {
                points.Add(point);
                return new RectangleF(point, SizeF.Empty);
            }
            if (points[^1] != point) points.Add(point);
            return RectangleF.FromLTRB(
                Math.Min(originalBounds.Left, point.X), Math.Min(originalBounds.Top, point.Y),
                Math.Max(originalBounds.Right, point.X), Math.Max(originalBounds.Bottom, point.Y));
        }

        internal static void DrawNonLine(Graphics g, Pen pen, Color first, Color second, int fill,
            int kind, RectangleF bounds, IReadOnlyList<PointF> freeformPoints = null, RectangleF freeformBounds = default,
            PointF? calloutTail = null)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0 || kind <= 0 || kind >= Names.Count) return;
            // WinForms draws the two-point freeform fallback as a stroke even in Fill mode.
            if (kind == 4 && freeformPoints?.Count == 2)
            {
                g.DrawLines(pen, ScaleFreeform(freeformPoints, freeformBounds, bounds));
                return;
            }

            using var path = BuildPath(kind, bounds, freeformPoints, freeformBounds, calloutTail);
            if (path.PointCount == 0) return;
            if (fill >= 1)
            {
                using var brush = new SolidBrush(fill == 2 ? second : first);
                g.FillPath(brush, path);
            }
            if (fill != 1) g.DrawPath(pen, path);
        }

        /// <summary>Closed geometry, excluding the line tool and the freeform stroke fallback.</summary>
        internal static GraphicsPath BuildPath(int kind, RectangleF r,
            IReadOnlyList<PointF> freeformPoints = null, RectangleF freeformBounds = default, PointF? calloutTail = null)
        {
            // GDI+ defaults to even-odd and the drawing shim must set this explicitly;
            // the Gear's concentric ellipse is a cutout rather than filled by winding.
            var path = new GraphicsPath(FillMode.Alternate);
            if (r.Width <= 0 || r.Height <= 0) return path;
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
                    if (freeformPoints?.Count >= 3)
                        path.AddPolygon(ScaleFreeform(freeformPoints, freeformBounds, r));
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
                case 25 when calloutTail is { } tip: AddAimedCallout(path, r, tip); break;
                default: DrawPreset(path, r, kind); break;
            }
            return path;
        }

        // One closed outline: there is no line across the mouth of the tail.
        // Keep the original case-25 path for all shapes without an explicitly aimed tail.
        private static void AddAimedCallout(GraphicsPath path, RectangleF bounds, PointF tip)
        {
            var body = new RectangleF(bounds.X, bounds.Y, bounds.Width, bounds.Height * .79f);
            float rx = body.Width / 2f, ry = body.Height / 2f;
            float cx = body.X + rx, cy = body.Y + ry;
            float dx = (tip.X - cx) / rx, dy = (tip.Y - cy) / ry;
            double distance = Math.Sqrt((double)dx * dx + (double)dy * dy);
            if (distance <= 1)
            {
                path.AddEllipse(body);
                return;
            }
            // Near the outline, narrow the base so the tail never folds back across the oval.
            double angle = Math.Atan2(dy, dx);
            double halfAngle = Math.Min(14 * Math.PI / 180, Math.Acos(1 / distance));
            float Degrees(double radians) => (float)(radians * 180 / Math.PI);
            PointF edge = new(cx + rx * (float)Math.Cos(angle - halfAngle),
                cy + ry * (float)Math.Sin(angle - halfAngle));
            path.AddArc(body, Degrees(angle + halfAngle), 360f - Degrees(2 * halfAngle));
            path.AddLine(edge, tip);
            path.CloseFigure();
        }

        private static PointF[] ScaleFreeform(IReadOnlyList<PointF> points, RectangleF source, RectangleF target) =>
            points.Select(p => new PointF(
                target.X + (p.X - source.X) * target.Width / Math.Max(.001f, source.Width),
                target.Y + (p.Y - source.Y) * target.Height / Math.Max(.001f, source.Height))).ToArray();

        private static void DrawPreset(GraphicsPath path, RectangleF r, int kind)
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

        private static void AddPolygon(GraphicsPath path, RectangleF r, int count, double inner = 1)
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
