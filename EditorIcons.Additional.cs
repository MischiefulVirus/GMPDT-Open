using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PaintClone
{
    internal static partial class EditorIcons
    {
        private static readonly Color coral = Color.FromArgb(248, 146, 157);
        private static readonly Color sky = Color.FromArgb(144, 194, 255);
        private static readonly string[] shapeNames = ShapeCanvasEdit.Names;

        private static bool DrawAdditional(string name, Graphics g, Pen white, Pen teal, Pen violet, Pen orange)
        {
            using var fillTeal = new SolidBrush(EditorTheme.Accent);
            using var fillViolet = new SolidBrush(lavender);
            using var fillOrange = new SolidBrush(amber);
            using var fillCoral = new SolidBrush(coral);
            using var fillSky = new SolidBrush(sky);
            using var ghost = new SolidBrush(Color.FromArgb(48, lavender));
            using var blue = new Pen(sky, 1.35f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var red = new Pen(coral, 1.35f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var dotted = new Pen(lavender, 1.2f) { DashStyle = DashStyle.Dash };

            void Line(Pen stroke, params int[] xy)
            {
                var points = new Point[xy.Length / 2];
                for (int i = 0; i < points.Length; i++) points[i] = new Point(xy[i * 2], xy[i * 2 + 1]);
                g.DrawLines(stroke, points);
            }

            void Frame(Pen stroke, int x = 3, int y = 3, int width = 14, int height = 14) =>
                g.DrawRectangle(stroke, x, y, width, height);

            void Dot(Brush fill, int x, int y, int width = 3) =>
                g.FillEllipse(fill, x - width / 2f, y - width / 2f, width, width);

            void Spark(Pen stroke, int x, int y, int size)
            {
                Line(stroke, x - size, y, x + size, y);
                Line(stroke, x, y - size, x, y + size);
            }

            void File()
            {
                Line(white, 4, 2, 11, 2, 16, 7, 16, 18, 4, 18, 4, 2);
                Line(violet, 11, 2, 11, 7, 16, 7);
            }

            void Folder()
            {
                Line(white, 2, 15, 2, 5, 8, 5, 10, 7, 17, 7, 17, 16, 2, 16);
                Line(orange, 3, 9, 16, 9);
            }

            void BrushTip()
            {
                Line(white, 8, 11, 15, 3, 17, 5, 11, 14);
                g.FillPolygon(fillTeal, new[] { new Point(3, 17), new Point(5, 14), new Point(8, 11),
                    new Point(11, 14), new Point(8, 17) });
            }

            void Drop(Pen stroke, int x, int y)
            {
                using var path = new GraphicsPath();
                path.AddBezier(x, y - 6, x + 1, y - 3, x + 5, y, x + 5, y + 2);
                path.AddBezier(x + 5, y + 2, x + 5, y + 8, x - 5, y + 8, x - 5, y + 2);
                path.AddBezier(x - 5, y + 2, x - 5, y, x - 1, y - 3, x, y - 6);
                path.CloseFigure();
                g.FillPath(ghost, path);
                g.DrawPath(stroke, path);
            }

            void Grid(bool skew)
            {
                if (!skew)
                {
                    Frame(white);
                    for (int i = 8; i <= 13; i += 5)
                    {
                        Line(teal, i, 3, i, 17);
                        Line(violet, 3, i, 17, i);
                    }
                }
                else
                {
                    Line(white, 6, 3, 15, 3, 18, 17, 2, 17, 6, 3);
                    Line(teal, 9, 3, 7, 17);
                    Line(teal, 12, 3, 13, 17);
                    Line(violet, 5, 8, 16, 8);
                    Line(violet, 4, 12, 17, 12);
                }
            }

            void Palette()
            {
                g.DrawClosedCurve(white, new[] { new Point(3, 6), new Point(8, 3), new Point(15, 4),
                    new Point(17, 10), new Point(13, 11), new Point(15, 15), new Point(10, 17), new Point(5, 14) }, .5f, FillMode.Alternate);
                Dot(fillOrange, 7, 7);
                Dot(fillViolet, 11, 6);
                Dot(fillTeal, 6, 11);
            }

            void Export(bool layered = false)
            {
                File();
                if (layered) Line(violet, 2, 14, 2, 4, 4, 4);
                Line(teal, 8, 12, 18, 12, 15, 9);
                Line(teal, 18, 12, 15, 15);
            }

            void Layers()
            {
                Line(white, 2, 7, 10, 3, 18, 7, 10, 11, 2, 7);
                Line(violet, 2, 11, 10, 15, 18, 11);
                Line(teal, 2, 14, 10, 18, 18, 14);
            }

            void Ruler()
            {
                var state = g.Save();
                g.TranslateTransform(10, 10);
                g.RotateTransform(-34);
                Frame(white, -8, -3, 16, 6);
                for (int i = -5; i <= 5; i += 2) Line(teal, i, -3, i, i % 4 == 1 ? 1 : 0);
                g.Restore(state);
            }

            void Clip()
            {
                Line(teal, 6, 2, 6, 12, 15, 12, 12, 9);
                Line(teal, 15, 12, 12, 15);
                Line(white, 3, 17, 17, 17);
            }

            void Gear()
            {
                using var path = new GraphicsPath();
                CanvasShape(path, "Gear");
                g.DrawPath(white, path);
                Dot(fillTeal, 10, 10, 4);
            }

            switch (name)
            {
                case "Recolor":
                    g.DrawArc(violet, 2, 3, 12, 12, 45, 245);
                    Line(violet, 10, 5, 11, 2, 14, 4);
                    g.DrawArc(teal, 6, 5, 12, 12, 225, 245);
                    Line(teal, 10, 15, 9, 18, 6, 16);
                    break;
                case "Pick Layer": Layers(); Dot(fillOrange, 14, 5, 5); break;
                case "Smudge Brush":
                    g.DrawBezier(violet, 1, 15, 4, 17, 7, 17, 12, 12);
                    g.DrawBezier(teal, 2, 11, 4, 14, 6, 13, 9, 12);
                    Line(white, 8, 10, 14, 3, 17, 5, 13, 13, 8, 10); break;
                case "Blur Brush": Drop(blue, 8, 10); Dot(fillSky, 16, 5); Dot(fillViolet, 17, 10, 2); Dot(fillTeal, 16, 15); break;
                case "Liquify Push":
                    g.DrawBezier(white, 2, 6, 7, 7, 8, 1, 17, 6);
                    g.DrawBezier(violet, 2, 11, 7, 12, 8, 6, 17, 11);
                    g.DrawBezier(teal, 2, 16, 7, 17, 8, 11, 17, 16);
                    Line(teal, 14, 13, 17, 16, 14, 18); break;
                case "Lasso Fill":
                case "Lasso Eraser":
                    var loop = new[] { new Point(3, 9), new Point(8, 4), new Point(16, 6), new Point(16, 12), new Point(9, 14), new Point(4, 13) };
                    if (name == "Lasso Fill") g.FillClosedCurve(fillTeal, loop);
                    g.DrawClosedCurve(name == "Lasso Fill" ? white : dotted, loop);
                    Line(violet, 7, 14, 7, 17, 10, 18);
                    if (name == "Lasso Eraser") Line(red, 10, 10, 17, 17);
                    break;
                case "Eraser Bucket":
                    Line(white, 2, 8, 9, 2, 16, 9, 9, 15, 2, 8);
                    Line(teal, 4, 8, 12, 8);
                    Line(red, 13, 13, 18, 18);
                    Line(red, 13, 18, 18, 13); break;
                case "Selection Brush": Frame(dotted, 2, 4, 12, 12); Line(white, 8, 13, 16, 4, 18, 6, 11, 16); Dot(fillTeal, 8, 15, 5); break;
                case "Ruler Anchor": Ruler(); Dot(fillOrange, 14, 15, 4); break;
                case "Drawing ruler": Ruler(); break;
                case "Clear Ruler": Ruler(); Line(red, 4, 17, 17, 4); break;
                case "Mesh Warp": Grid(false); Dot(fillOrange, 8, 8, 4); break;
                case "Perspective Warp": Grid(true); Dot(fillOrange, 10, 2, 3); break;
                case "Pixel Grid": Grid(false); break;
                case "Table Grid": Frame(white, 2, 4, 16, 12); Line(teal, 2, 8, 18, 8); Line(violet, 8, 4, 8, 16); Line(violet, 13, 4, 13, 16); break;
                case "Canvas Size": Frame(white, 3, 3, 14, 14); Frame(dotted, 6, 6, 8, 8); break;
                case "Resize": Frame(white, 3, 3, 14, 14); Line(teal, 6, 14, 14, 6, 10, 6); Line(teal, 14, 6, 14, 10); break;
                case "Actual Size": Line(white, 3, 8, 6, 5, 6, 15); Dot(fillViolet, 10, 8, 2); Dot(fillViolet, 10, 12, 2); Line(teal, 13, 8, 16, 5, 16, 15); break;
                case "Flip Horizontal":
                case "Flip Vertical":
                    if (name == "Flip Vertical") { g.TranslateTransform(10, 10); g.RotateTransform(90); g.TranslateTransform(-10, -10); }
                    Line(dotted, 10, 2, 10, 18); Line(white, 2, 15, 7, 5, 7, 15, 2, 15); Line(teal, 18, 15, 13, 5, 13, 15, 18, 15); break;
                case "Rotate Left":
                case "Rotate Right":
                case "Rotate Half":
                    if (name == "Rotate Left") { g.TranslateTransform(20, 0); g.ScaleTransform(-1, 1); }
                    g.DrawArc(teal, 3, 3, 14, 14, -95, 280);
                    Line(teal, 2, 9, 3, 11, 6, 9);
                    if (name == "Rotate Half") Line(violet, 7, 11, 10, 8, 13, 11);
                    else Frame(white, 8, 7, 5, 5);
                    break;
                case "Select All": Frame(dotted); Line(teal, 6, 10, 9, 13, 14, 7); break;
                case "Expand Selection":
                case "Contract Selection":
                    Frame(white, 6, 6, 8, 8); Frame(dotted, 2, 2, 16, 16);
                    if (name == "Expand Selection") { Line(teal, 7, 7, 3, 3, 6, 3); Line(teal, 13, 13, 17, 17, 14, 17); }
                    else { Line(teal, 3, 3, 7, 7, 4, 7); Line(teal, 17, 17, 13, 13, 16, 13); }
                    break;
                case "Invert Selection": Frame(dotted, 2, 2, 16, 16); g.FillRectangle(fillViolet, 5, 5, 5, 10); Frame(teal, 10, 5, 5, 10); break;
                case "Toggle Alpha Lock":
                    g.DrawArc(teal, 6, 2, 8, 10, 180, 180); Line(teal, 6, 7, 6, 9); Line(teal, 14, 7, 14, 9);
                    Frame(white, 4, 9, 12, 8); Dot(fillOrange, 10, 13, 3); break;
                case "Toggle Clip to Layer Below": Clip(); break;
                case "Folder": Folder(); break;
                case "Ungroup Folder": Folder(); Line(red, 12, 11, 17, 16); Line(red, 17, 11, 12, 16); break;
                case "Offset Folder": Folder(); Line(teal, 8, 13, 18, 13, 15, 10); Line(teal, 18, 13, 15, 16); break;
                case "Move Folder Up":
                case "Move Folder Down":
                    Folder();
                    if (name == "Move Folder Down") { Line(teal, 12, 9, 12, 16, 9, 13); Line(teal, 12, 16, 15, 13); }
                    else { Line(teal, 12, 16, 12, 9, 9, 12); Line(teal, 12, 9, 15, 12); }
                    break;
                case "Export": Export(); break;
                case "Export Layers": Export(true); break;
                case "Layer Stack": Layers(); break;
                case "Export CMYK TIFF":
                    File(); Dot(fillSky, 7, 9, 4); Dot(fillCoral, 12, 9, 4); Dot(fillOrange, 10, 14, 4); break;
                case "Add Adjustment Layer": Layers(); Spark(teal, 13, 8, 3); break;
                case "Layer Effect": Layers(); Spark(orange, 13, 7, 3); Dot(fillOrange, 17, 4, 2); break;
                case "Remove Layer Effect": Layers(); Line(red, 10, 8, 16, 8); break;
                case "Edit Text Layer":
                case "Editable text":
                    File(); Line(teal, 6, 10, 14, 10); Line(teal, 10, 10, 10, 16); break;
                case "Vertical text": Line(white, 3, 4, 12, 4); Line(white, 7, 4, 7, 15); Line(violet, 15, 5, 15, 15, 12, 12); Line(violet, 15, 15, 18, 12); break;
                case "Text spacing / outline": Line(white, 5, 13, 8, 4, 11, 13); Line(white, 6, 10, 10, 10); Line(teal, 3, 17, 16, 17); Line(teal, 3, 17, 5, 15); Line(teal, 16, 17, 14, 15); break;
                case "Bold": Line(white, 6, 16, 6, 4, 11, 4, 14, 6, 14, 8, 11, 9, 6, 9); Line(teal, 11, 9, 15, 11, 15, 14, 12, 16, 6, 16); break;
                case "Italic": Line(white, 8, 4, 15, 4); Line(violet, 12, 4, 8, 16); Line(white, 5, 16, 12, 16); break;
                case "Underline": g.DrawArc(white, 6, 5, 8, 9, 0, 180); Line(white, 6, 4, 6, 9); Line(white, 14, 4, 14, 9); Line(teal, 4, 17, 16, 17); break;
                case "Strikeout": g.DrawBezier(white, 14, 6, 7, 0, 3, 9, 10, 10); g.DrawBezier(white, 10, 10, 18, 12, 11, 19, 6, 14); Line(teal, 3, 10, 17, 10); break;
                case "Edit Vector Layer":
                case "Vector layer":
                    Line(violet, 4, 15, 7, 4, 16, 7, 15, 16, 4, 15);
                    Dot(fillTeal, 4, 15); Dot(fillTeal, 7, 4); Dot(fillTeal, 16, 7); Dot(fillTeal, 15, 16); break;
                case "Rasterize": Grid(false); Dot(fillOrange, 10, 10, 5); break;
                case "Finish": Line(teal, 3, 10, 8, 15, 17, 5); break;
                case "Cancel": Line(red, 5, 5, 15, 15); Line(red, 5, 15, 15, 5); break;
                case "Antialiasing": Line(violet, 2, 15, 6, 15, 6, 11, 10, 11, 10, 7, 14, 7, 14, 3, 18, 3); Line(teal, 2, 17, 17, 2); break;
                case "Smooth stroke": g.DrawBezier(teal, 2, 15, 7, 17, 11, 2, 18, 6); Dot(fillViolet, 4, 8, 2); Dot(fillViolet, 11, 7, 2); break;
                case "Brush presets": BrushTip(); Dot(fillOrange, 15, 15, 4); break;
                case "Brush Dynamics": Gear(); break;
                case "Round": g.DrawEllipse(white, 4, 4, 12, 12); Dot(fillTeal, 10, 10, 5); break;
                case "Oil bristle": BrushTip(); Line(orange, 3, 14, 6, 13); break;
                case "Alcohol marker": Line(white, 4, 16, 5, 10, 14, 2, 18, 6, 10, 14, 4, 16); Line(violet, 6, 11, 10, 14); break;
                case "Graphite": Line(white, 3, 16, 6, 10, 15, 2, 18, 5, 10, 14, 3, 16); Line(violet, 6, 10, 10, 14); break;
                case "Crayon": Line(white, 3, 14, 5, 8, 13, 2, 18, 6, 10, 14, 3, 14); Line(orange, 5, 8, 10, 14); break;
                case "Spray": Frame(white, 3, 10, 8, 7); Line(violet, 6, 10, 6, 7, 10, 7); Dot(fillTeal, 13, 5, 2); Dot(fillOrange, 16, 4, 2); Dot(fillViolet, 17, 8, 2); break;
                case "Studio": Palette(); Spark(orange, 16, 4, 2); break;
                case "Palette": Palette(); break;
                case "Previous swatches": Line(teal, 12, 5, 7, 10, 12, 15); break;
                case "Next swatches": Line(teal, 7, 5, 12, 10, 7, 15); break;
                case "Palette Add": Palette(); Spark(teal, 15, 14, 3); break;
                case "Color Range":
                    Palette(); Line(violet, 2, 2, 5, 2); Line(violet, 2, 2, 2, 5); Line(teal, 15, 18, 18, 18, 18, 15); break;
                case "Screentone":
                    Frame(white, 2, 2, 16, 16);
                    for (int y = 6; y <= 14; y += 4) for (int x = 6; x <= 14; x += 4) Dot(fillViolet, x, y, x + y > 20 ? 3 : 2);
                    break;
                case "Comic Page":
                    File(); Frame(teal, 7, 8, 6, 6); Line(violet, 10, 8, 10, 14); Line(violet, 8, 11, 10, 11); break;
                case "Animation Timeline":
                    Frame(white, 2, 4, 16, 12); Line(violet, 6, 4, 6, 16); Line(violet, 14, 4, 14, 16);
                    g.FillPolygon(fillTeal, new[] { new Point(8, 7), new Point(13, 10), new Point(8, 13) }); break;
                case "Manuscript Guides": File(); Frame(dotted, 7, 8, 6, 7); break;
                case "Paper Preview": File(); Dot(fillOrange, 8, 10, 2); Dot(fillViolet, 12, 13, 2); Dot(fillTeal, 8, 15, 2); break;
                case "Photo Reference":
                    Frame(white, 2, 4, 16, 12); Dot(fillOrange, 13, 7); Line(teal, 4, 13, 8, 9, 11, 12, 14, 10, 17, 13); break;
                case "Place QR Code":
                    for (int i = 0; i < 3; i++)
                    {
                        int x = i == 1 ? 12 : 2, y = i == 2 ? 12 : 2;
                        Frame(white, x, y, 6, 6);
                        g.FillRectangle(fillViolet, x + 2, y + 2, 2, 2);
                    }
                    g.FillRectangle(fillTeal, 12, 12, 2, 2); g.FillRectangle(fillTeal, 16, 12, 2, 2);
                    g.FillRectangle(fillTeal, 14, 15, 2, 3); break;
                case "Automation":
                    Line(violet, 6, 5, 2, 10, 6, 15); Line(violet, 14, 5, 18, 10, 14, 15); Line(teal, 8, 16, 12, 4); break;
                case "Info": g.DrawEllipse(white, 3, 3, 14, 14); Dot(fillTeal, 10, 7, 2); Line(teal, 10, 10, 10, 14); break;
                case "Workspace Panels": Frame(white, 2, 4, 16, 12); Line(teal, 6, 4, 6, 16); Line(violet, 14, 4, 14, 16); break;
                case "Command": Frame(white, 4, 4, 12, 12); Line(teal, 7, 10, 9, 12, 13, 8); break;
                case "Add": Spark(teal, 10, 10, 5); break;
                case "Subtract": Line(violet, 5, 10, 15, 10); break;
                case "Solid line": Line(teal, 3, 10, 17, 10); break;
                case "Dashed": case "Dotted": case "Dash dot": case "Dash dot dot":
                    var style = name switch { "Dotted" => DashStyle.Dot, "Dash dot" => DashStyle.DashDot, "Dash dot dot" => DashStyle.DashDotDot, _ => DashStyle.Dash };
                    using (var stroke = new Pen(lavender, 1.45f) { DashStyle = style }) g.DrawLine(stroke, 2, 10, 18, 10);
                    break;
                case "Straight": Line(teal, 3, 15, 17, 5); Dot(fillViolet, 3, 15); Dot(fillViolet, 17, 5); break;
                case "Bézier curve": g.DrawBezier(teal, 3, 15, 6, 2, 13, 18, 17, 5); Dot(fillViolet, 3, 15); Dot(fillViolet, 17, 5); break;
                case "Color Balance":
                    Line(white, 2, 6, 18, 6); Line(white, 2, 10, 18, 10); Line(white, 2, 14, 18, 14);
                    Dot(fillCoral, 6, 6, 4); Dot(fillTeal, 12, 10, 4); Dot(fillSky, 8, 14, 4); break;
                case "Change Drawing Color": BrushTip(); Dot(fillCoral, 15, 14, 4); break;
                case "Mono Color":
                    g.FillPie(fillViolet, 3, 3, 14, 14, 90, 180); g.DrawEllipse(white, 3, 3, 14, 14); Line(teal, 10, 4, 10, 16); break;
                case "Gradient Map":
                    using (var ramp = new LinearGradientBrush(new Rectangle(3, 3, 14, 7), lavender, amber, 0f)) g.FillRectangle(ramp, 3, 3, 14, 7);
                    Frame(white, 3, 3, 14, 7); Line(teal, 4, 16, 10, 13, 16, 16); break;
                case "Replace Color": Dot(fillCoral, 5, 8, 6); Dot(fillSky, 15, 12, 6); Line(teal, 8, 10, 12, 10, 10, 8); break;
                case "Remove Background Color": Frame(dotted, 3, 3, 14, 14); g.FillRectangle(fillViolet, 5, 5, 6, 6); Line(red, 10, 12, 16, 12); break;
                case "Extract Line Drawing": File(); Line(teal, 6, 14, 9, 10, 11, 13, 13, 10); break;
                case "Handwriting Edges": g.DrawBezier(white, 3, 14, 5, 2, 9, 18, 12, 7); Line(violet, 11, 11, 15, 15, 18, 9); break;
                case "Stroke (Inner and Outer)": Frame(violet, 2, 2, 16, 16); Frame(white, 5, 5, 10, 10); Frame(teal, 8, 8, 4, 4); break;
                case "Inner Glow":
                case "Outer Glow":
                    int outer = name == "Inner Glow" ? 15 : 11;
                    g.DrawEllipse(white, 10 - outer / 2f, 10 - outer / 2f, outer, outer);
                    g.DrawEllipse(orange, name == "Inner Glow" ? 6 : 2, name == "Inner Glow" ? 6 : 2, name == "Inner Glow" ? 8 : 16, name == "Inner Glow" ? 8 : 16);
                    Dot(fillOrange, 10, 10, 4); break;
                case "Wet Edge": Drop(teal, 9, 8); g.DrawArc(blue, 5, 9, 8, 7, 20, 135); break;
                case "Inner Bevel":
                case "Outer Bevel":
                    Frame(name == "Inner Bevel" ? violet : white, 3, 3, 14, 14); Frame(white, 6, 6, 8, 8);
                    Line(teal, 3, 3, 6, 6); Line(teal, 17, 17, 14, 14); break;
                case "Rounded Waterdrop": Drop(blue, 10, 8); Dot(fillSky, 8, 11, 3); break;
                case "Satin": g.DrawBezier(violet, 2, 6, 6, 0, 13, 12, 18, 5); g.DrawBezier(white, 2, 11, 6, 5, 13, 17, 18, 10); g.DrawBezier(teal, 2, 16, 6, 10, 13, 22, 18, 15); break;
                case "Extrude": Frame(violet, 7, 7, 10, 10); Frame(white, 3, 3, 10, 10); Line(teal, 13, 3, 17, 7); Line(teal, 13, 13, 17, 17); Line(teal, 3, 13, 7, 17); break;
                case "Chromatic Aberration": g.DrawEllipse(red, 2, 4, 11, 11); g.DrawEllipse(blue, 7, 5, 11, 11); g.DrawArc(teal, 5, 4, 11, 11, -45, 157); break;
                case "Datamosh Motion Vectors":
                    Frame(violet, 3, 4, 7, 7); Frame(white, 9, 9, 7, 7);
                    Line(teal, 6, 14, 17, 5, 13, 5); Line(teal, 17, 5, 17, 9); break;
                case "Datamosh Blocks":
                    Frame(white, 2, 3, 7, 7); Frame(violet, 3, 11, 7, 6); Frame(teal, 11, 6, 7, 7);
                    Line(orange, 8, 7, 16, 7, 14, 5); break;
                case "JPEG DCT Damage":
                    Frame(white, 2, 2, 16, 16);
                    for (int y = 5; y < 16; y += 4) for (int x = 5; x < 16; x += 4)
                        Dot((x + y) % 3 == 0 ? fillTeal : x + y < 19 ? fillViolet : fillOrange, x, y, x + y < 16 ? 3 : 2);
                    break;
                case "Pixel Sort":
                    Line(violet, 3, 15, 7, 15); Line(violet, 3, 12, 10, 12);
                    Line(teal, 3, 9, 13, 9); Line(teal, 3, 6, 16, 6); Line(white, 13, 13, 17, 9, 17, 13); break;
                case "Bit Plane Corruption":
                    Frame(white, 2, 3, 16, 14); Frame(violet, 4, 6, 3, 4); Line(teal, 10, 6, 10, 10);
                    Frame(violet, 13, 6, 3, 4); Line(orange, 5, 13, 15, 13); break;
                case "Glitch": Line(violet, 2, 5, 14, 5); Line(teal, 5, 9, 18, 9); Line(red, 2, 13, 12, 13); Line(violet, 7, 17, 16, 17); break;
                case "Retro Game":
                    Frame(white, 2, 2, 16, 16);
                    g.FillRectangle(fillTeal, 5, 6, 10, 2); g.FillRectangle(fillTeal, 7, 8, 6, 5);
                    g.FillRectangle(fillOrange, 6, 13, 2, 2); g.FillRectangle(fillOrange, 12, 13, 2, 2); break;
                case "Chrome":
                    using (var ramp = new LinearGradientBrush(new Rectangle(3, 4, 14, 12), sky, EditorTheme.Window, 90f))
                        g.FillEllipse(ramp, 3, 4, 14, 12);
                    g.DrawEllipse(white, 3, 4, 14, 12); Line(white, 4, 9, 16, 9); break;
                case "Bloom": g.DrawEllipse(violet, 2, 2, 16, 16); g.DrawEllipse(orange, 5, 5, 10, 10); Dot(fillOrange, 10, 10, 5); break;
                case "Cross Filter": Spark(orange, 10, 10, 7); Line(violet, 6, 6, 14, 14); Line(violet, 14, 6, 6, 14); break;
                case "Sheer": g.FillRectangle(ghost, 3, 3, 12, 12); Frame(violet, 3, 3, 12, 12); Frame(white, 7, 7, 10, 10); Line(teal, 8, 14, 14, 8); break;
                case "Stained Glass":
                    Frame(white, 2, 2, 16, 16); Line(teal, 2, 7, 9, 7, 12, 2); Line(violet, 9, 7, 10, 12, 18, 9); Line(orange, 2, 13, 10, 12, 12, 18); break;
                case "Anime Background":
                case "Manga Background":
                    Frame(white, 2, 3, 16, 14);
                    Dot(name == "Anime Background" ? fillOrange : fillViolet, 14, 7, 4);
                    Line(name == "Anime Background" ? teal : violet, 3, 14, 7, 8, 10, 12, 12, 10, 17, 14); break;
                case "Hexagonal Pixelate":
                case "Dots (Hexagonal)":
                case "Dots (Square)":
                case "Pointillize":
                    if (name == "Hexagonal Pixelate") { Line(white, 6, 3, 14, 3, 18, 10, 14, 17, 6, 17, 2, 10, 6, 3); Line(teal, 7, 10, 13, 10); break; }
                    for (int row = 0; row < 3; row++) for (int col = 0; col < 3; col++)
                    {
                        int x = 4 + col * 5 + (name == "Dots (Hexagonal)" ? (row % 2) * 2 : 0);
                        int y = 4 + row * 5 + (name == "Pointillize" ? (col % 2) : 0);
                        Dot((row + col) % 3 == 0 ? fillTeal : (row + col) % 3 == 1 ? fillViolet : fillOrange, x, y, name == "Pointillize" ? 3 : 2);
                    }
                    break;
                case "Expansion Lens":
                case "Fisheye Lens":
                case "Sphere Lens":
                    g.DrawEllipse(white, 2, 2, 16, 16);
                    if (name == "Expansion Lens") { Line(teal, 5, 15, 15, 5, 11, 5); Line(teal, 15, 5, 15, 9); }
                    else if (name == "Fisheye Lens") { g.DrawEllipse(violet, 5, 6, 10, 8); Dot(fillTeal, 10, 10, 4); }
                    else { g.DrawEllipse(violet, 6, 2, 8, 16); g.DrawEllipse(teal, 2, 7, 16, 6); }
                    break;
                case "Radial Line Gradation":
                case "Radial Lines":
                case "God Rays":
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        int inner = name == "Radial Lines" ? 5 : 3;
                        g.DrawLine(i % 3 == 0 ? orange : teal, 10 + inner * (float)Math.Cos(a), 10 + inner * (float)Math.Sin(a),
                            10 + 8 * (float)Math.Cos(a), 10 + 8 * (float)Math.Sin(a));
                    }
                    if (name == "God Rays") Dot(fillOrange, 10, 10, 4);
                    break;
                case "Speed Lines":
                    Line(teal, 2, 5, 15, 5); Line(violet, 5, 9, 18, 9); Line(white, 2, 13, 12, 13); Line(teal, 7, 16, 17, 16); break;
                case "Blur Frame": Frame(dotted, 2, 2, 16, 16); Frame(violet, 5, 5, 10, 10); Frame(teal, 8, 8, 4, 4); break;
                case "Rain Streaks":
                    Line(blue, 6, 3, 2, 9); Line(teal, 12, 2, 7, 9); Line(blue, 18, 3, 14, 9);
                    Line(violet, 7, 11, 3, 17); Line(blue, 13, 10, 9, 16); Line(teal, 18, 11, 14, 17); break;
                default:
                    using (var path = new GraphicsPath())
                    {
                        if (!CanvasShape(path, name)) return false;
                        g.FillPath(ghost, path);
                        g.DrawPath(violet, path);
                    }
                    break;
            }
            return true;
        }

        private static bool CanvasShape(GraphicsPath path, string name)
        {
            int index = Array.IndexOf(shapeNames, name);
            var r = new RectangleF(3, 3, 14, 14);
            if (index >= 13) ShapeCanvasEdit.DrawPreset(path, r, index);
            else switch (index)
            {
                case 5: ShapeCanvasEdit.AddPolygon(path, r, 3); break;
                case 6: ShapeCanvasEdit.AddPolygon(path, r, 4); break;
                case 7: ShapeCanvasEdit.AddPolygon(path, r, 5); break;
                case 8: ShapeCanvasEdit.AddPolygon(path, r, 6); break;
                case 9: ShapeCanvasEdit.AddPolygon(path, r, 5, .43); break;
                case 10: ShapeCanvasEdit.AddPolygon(path, r, 8); break;
                case 11: path.AddPolygon(new[] { new Point(2, 7), new Point(10, 7), new Point(10, 4), new Point(18, 10),
                    new Point(10, 16), new Point(10, 13), new Point(2, 13) }); break;
                case 12: path.AddPolygon(new[] { new Point(7, 3), new Point(13, 3), new Point(13, 7), new Point(17, 7),
                    new Point(17, 13), new Point(13, 13), new Point(13, 17), new Point(7, 17), new Point(7, 13),
                    new Point(3, 13), new Point(3, 7), new Point(7, 7) }); break;
                default: return false;
            }
            return path.PointCount > 0;
        }
    }
}
