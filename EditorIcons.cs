using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PaintClone
{
    internal static partial class EditorIcons
    {
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        static readonly Color lavender = Color.FromArgb(194, 177, 255);
        static readonly Color amber = Color.FromArgb(251, 202, 131);

        public static Bitmap ForCommand(string command)
        {
            string name = command.TrimEnd('.', '…', '\uFFFD');
            return Get(symbols.ContainsKey(name) ? name : name switch
        {
            "New Image" => "New",
            "Open Image" or "Import From File" or "Import palette" or "Import tip or brush preset" => "Open",
            "Open Reference Image" or "Local Artwork Gallery" => "Photo Reference",
            "Deselect All" => "Deselect",
            "Save As" or "Use as startup palette" => "Save",
            "Exit" => "Close",
            "Copy Merged" => "Copy",
            "Paste Into New Image" or "Paste Into New Layer" => "Paste",
            "Fill Selection (Backspace)" or "Fill Selection" or "Fill Enclosed Areas" => "Lasso Fill",
            "Erase Selection" or "Erase Enclosed Areas" => "Lasso Eraser",
            "Flip Layer Horizontal" => "Flip Horizontal",
            "Flip Layer Vertical" => "Flip Vertical",
            "Rotate 90° Left" => "Rotate Left",
            "Rotate 90° Right" => "Rotate Right",
            "Rotate 180°" => "Rotate Half",
            "Flatten" or "Layers" or "Illustration layers" => "Layer Stack",
            "Folder from Layer and Layer Below" or "Create Layer Folder" or "Search local brush folder" => "Folder",
            "Toggle Folder Visibility" or "Layer Folder Visibility" => "Visible",
            "Layer Clipping" => "Toggle Clip to Layer Below",
            "Alpha Lock" => "Toggle Alpha Lock",
            "Edit Adjustment Layer" or "Adjustments" => "Adjust",
            "Editable Layer Effect" or "Set Editable Effect on Layer" or "Set Editable Layer Effect" => "Layer Effect",
            "Remove Editable Layer Effect" => "Remove Layer Effect",
            "Rasterize Active Layer" or "Rasterize Layer" => "Rasterize",
            "Export Active Layer as PNG" or "Export palette" or "Export brush preset" => "Export",
            "Export All Layers as PNG" or "Export Open Tabs as Comic Pages" => "Export Layers",
            "Add Screentone Layer" => "Screentone",
            "Pick Layer from Canvas" => "Pick Layer",
            "Configure Ruler" => "Drawing ruler",
            "Set Ruler Anchor on Canvas" => "Ruler Anchor",
            "Create Comic Page" => "Comic Page",
            "Toggle Manuscript Guides" => "Manuscript Guides",
            "Toggle Paper Preview" => "Paper Preview",
            "Show Workspace Panels" => "Workspace Panels",
            "Enable local MCP control" => "Automation",
            "Manage Plugins" => "Effect",
            "Timelapse" or "Record edits" => "Animation Timeline",
            "Export Timelapse" => "Export",
            "Illustration selection" => "Rectangle Select",
            "Append swatches" or "Add primary color" => "Palette Add",
            "Replace selected with primary" => "Replace Color",
            "Rename selected swatch" => "Pencil",
            "Remove selected swatch" => "Delete Layer",
            "Restore default palette" => "Palette",
            "Theme" => "Palette",
            "Edit brush dynamics" => "Brush Dynamics",
            "About" or "Help" => "Info",
            _ => name
            });
        }

        public static Bitmap ForEffect(string effect) => Get(symbols.ContainsKey(effect) ? effect : effect switch
        {
            "Binary Black and White" => "Black and White",
            "Stroke (Outer, Color)" => "Outer Outline",
            "Relief HQ" => "Emboss2",
            "JPEG Recompression" or "JPEG DC Predictor Fault" => "JPEG DCT Damage",
            "Adaptive Block Corruption" or "Macroblock Desync" => "Datamosh Blocks",
            "Packet Loss and Scanline Tear" or "Scanline Phase Modulation" or "CRT Signal Damage" => "Speed Lines",
            "Chroma Subsample Damage" or "Channel Field Warp" or "Channel Cross-Contamination" => "Chromatic Aberration",
            "Overflow Color Wrap" => "Replace Color",
            "Byte Stream Databend" => "Bit Plane Corruption",
            "Spatial Permutation" => "Displacement",
            "Wavelet Band Damage" => "Contour",
            "Hilbert Remap" => "Mesh Warp",
            "Palette Feedback" or "Palette Index Damage" => "Palette",
            "Moiré Interference" => "Wave",
            "Rotated Bayer Dither" or "Advanced Dithering" => "Dithering",
            "Self Displacement" or "Gradient Pixel Flow" => "Liquify Push",
            "Quantization Contour Explosion" => "Posterize",
            "Voronoi Fracture" => "Stained Glass",
            "Modular Coordinate Folding" or "Luminance Coordinate Folding" => "Tile Reflection",
            "Edge Map Hallucination" or "Distance Field Distortion" => "Edge Detect",
            "Recursive Image Feedback" or "Luma-Keyed Feedback" => "Tunnel",
            "Spectral Echo" => "Trail",
            "Reaction-Diffusion" => "Fractal Noise",
            "Content-Aware Destruction" or "Seeded Corruption" => "Random Effect",
            "Stateful Databend" or "JPEG Mosh Sort" => "Datamosh Blocks",
            "Hemorrhagic Shadows" => "Drop Shadow",
            "Shadow Autonomy" => "Visible",
            "Ontological Erasure" => "Remove Background Color",
            "Contradictory Illumination" => "Brightness / Contrast",
            "Associative Memory" => "History",
            "Chemical Solarization" => "Technicolor",
            "Emulsion Delamination" => "Plastic Wrap",
            "Holographic Encoding" => "Chrome",
            "Retinal Persistence" => "Trail",
            "Photochemical Development" => "Old Time Photo",
            "Ornamental Assimilation" => "Mosaic Tiles",
            "Capillary Ink Simulation" => "Watercolor",
            "Dream Substitution" => "Dream",
            "Textual Reconstruction" => "Text",
            "Gradient Domain Reconstruction" => "Gradient Map",
            "Optimal Transport" => "Displacement",
            "Differential Growth" => "Twirl",
            "Image Turing Machine" => "Automation",
            "Wave Interference" => "Moiré Interference",
            "Phototropic Growth" => "God Rays",
            "Stress Fracture" => "Crystalize",
            "Chromatic Chromatography" => "Chromatic Aberration",
            "Image Sonification Reconstruction" => "Wave",
            "Wave Function Collapse" => "Polar Inversion",
            "Lichtenberg Growth" => "Lightning Bolt",
            "Physarum Simulation" => "Cellular Automata",
            _ => effect
        });

        public static Bitmap ForCategory(string category) => Get(category switch
        {
            "Blurs" => "Blur",
            "Color" => "Color Category",
            "Photo" => "Photo Category",
            "Object" => "Object Category",
            "Noise" => "Noise",
            "Distort" => "Distort",
            "Render" => "Render Category",
            "Fill" => "Fill Category",
            "Selection" => "Rectangle Select",
            "Pixelation" => "Pixelate",
            "Comic" => "Comic Page",
            "Artistic" => "Artwork Category",
            "Glitch" => "Glitch",
            "Analog" => "Analog Category",
            "Experimental" => "Experimental Category",
            "Compression" => "JPEG DCT Damage",
            "Pixel Data" => "Bit Plane Corruption",
            "Signal" => "Signal Category",
            "Warps" => "Warps Category",
            "Feedback" => "Feedback Category",
            "Stacks" => "Stack Category",
            "Stylize" => "Stylize Category",
            "Wired Decomposition" => "Wired Decomposition Category",
            "Denpa" => "Experimental Category",
            _ => "Other Effects Category"
        });

        public static Bitmap Get(string name)
        {
            if (cache.TryGetValue(name, out var existing)) return existing;
            var bitmap = new Bitmap(20, 20);
            DrawIcon(name, bitmap);
            cache.Add(name, bitmap);
            return bitmap;
        }

        internal static void RefreshColors()
        {
            foreach (var entry in cache) DrawIcon(entry.Key, entry.Value);
        }

        static void DrawIcon(string name, Bitmap bitmap)
        {
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(EditorTheme.Text, 1.35f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var accent = new Pen(EditorTheme.Accent, 1.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var dash = new Pen(lavender, 1.3f) { DashStyle = DashStyle.Dash };
            using var lilac = new Pen(lavender, 1.35f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var goldPen = new Pen(amber, 1.35f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (DrawBlend(name, g, pen, goldPen) || DrawSymbol(name, g, pen, goldPen)) return;
            if (DrawBlend(name, g, pen, goldPen)) return;
            using var purple = new SolidBrush(lavender);
            using var green = new SolidBrush(EditorTheme.Accent);
            using var gold = new SolidBrush(amber);
            using var ink = new SolidBrush(EditorTheme.Window);
            using var soft = new SolidBrush(Color.FromArgb(85, EditorTheme.Accent));
            using var faint = new SolidBrush(Color.FromArgb(65, lavender));
            using var warm = new SolidBrush(Color.FromArgb(100, amber));

            void Lines(Pen color, params int[] xy)
            {
                var points = new Point[xy.Length / 2];
                for (int i = 0; i < points.Length; i++) points[i] = new Point(xy[2 * i], xy[2 * i + 1]);
                g.DrawLines(color, points);
            }
            void Plus(int x, int y) { g.DrawLine(accent, x - 3, y, x + 3, y); g.DrawLine(accent, x, y - 3, x, y + 3); }
            void File() => Lines(pen, 5, 17, 5, 3, 12, 3, 16, 7, 16, 17, 5, 17);
            void Star(int x, int y) { Lines(accent, x - 4, y, x, y - 1, x + 1, y - 5, x + 2, y - 1, x + 5, y, x + 2, y + 1, x + 1, y + 5, x, y + 1, x - 4, y); }
            void Frame(int x = 3, int y = 3, int w = 14, int h = 14) => g.DrawRectangle(pen, x, y, w, h);
            void Checker(int x, int y, int size)
            {
                using var dark = new SolidBrush(Color.FromArgb(90, 100, 116));
                using var light = new SolidBrush(Color.FromArgb(180, 194, 211));
                int cell = size / 2;
                for (int row = 0; row < 2; row++)
                    for (int col = 0; col < 2; col++)
                        g.FillRectangle((row + col) % 2 == 0 ? light : dark, x + col * cell, y + row * cell, cell, cell);
                g.DrawRectangle(pen, x, y, size - 1, size - 1);
            }

            switch (name)
            {
                case "Rectangle Select": g.DrawRectangle(dash, 3, 4, 14, 12); break;
                case "Ellipse Select": g.DrawEllipse(dash, 3, 4, 14, 12); break;
                case "Lasso Select":
                    g.DrawClosedCurve(pen, new[] { new Point(4, 13), new Point(4, 7), new Point(11, 4), new Point(16, 7), new Point(13, 13), new Point(7, 14) });
                    Lines(accent, 7, 14, 8, 17, 12, 17); break;
                case "Magic Wand": Lines(pen, 4, 16, 11, 9); Star(14, 6); break;
                case "Move Selected Pixels":
                    Lines(accent, 4, 3, 4, 16, 8, 12, 11, 17, 13, 16, 10, 11, 16, 11, 4, 3); break;
                case "Move Selection": g.DrawRectangle(dash, 3, 3, 11, 11); Lines(pen, 9, 8, 9, 17, 12, 14, 17, 14, 9, 8); break;
                case "Zoom":
                case "Zoom In":
                case "Zoom Out":
                    g.DrawEllipse(pen, 3, 3, 10, 10); Lines(pen, 12, 12, 17, 17);
                    Lines(accent, 5, 8, 11, 8); if (name != "Zoom Out") Lines(accent, 8, 5, 8, 11);
                    break;
                case "Pan": Lines(pen, 5, 10, 5, 5, 7, 5, 7, 9, 8, 3, 10, 3, 10, 9, 12, 5, 14, 5, 14, 10, 16, 8, 17, 10, 15, 15, 12, 17, 7, 16, 3, 12, 4, 10, 6, 12); break;
                case "Paint Bucket": Lines(pen, 3, 9, 9, 3, 15, 9, 9, 15, 3, 9); Lines(accent, 5, 9, 13, 9); g.FillEllipse(green, 14, 12, 3, 5); break;
                case "Gradient":
                    using (var gradient = new LinearGradientBrush(new Rectangle(4, 5, 12, 10), EditorTheme.Accent, lavender, 0f))
                        g.FillRectangle(gradient, 4, 5, 12, 10);
                    g.DrawRectangle(pen, 3, 4, 14, 12); break;
                case "Paintbrush": Lines(pen, 8, 12, 15, 3, 17, 5, 11, 14); g.FillPolygon(green, new[] { new Point(10, 14), new Point(7, 17), new Point(3, 17), new Point(5, 14), new Point(7, 12) }); break;
                case "Eraser": Lines(pen, 3, 12, 11, 3, 17, 8, 10, 16, 7, 16, 3, 12); Lines(accent, 6, 9, 12, 14, 17, 14); break;
                case "Pencil": Lines(pen, 3, 17, 5, 11, 14, 3, 17, 6, 8, 15, 3, 17); Lines(accent, 5, 11, 8, 15); break;
                case "Color Picker": Lines(pen, 4, 16, 5, 12, 12, 5, 15, 8, 8, 15, 4, 16); Lines(accent, 11, 4, 16, 9); g.FillEllipse(green, 13, 3, 4, 4); break;
                case "Clone Stamp": g.DrawEllipse(pen, 7, 3, 6, 6); Lines(pen, 8, 9, 7, 12, 4, 13, 4, 16, 16, 16, 16, 13, 13, 12, 12, 9); Lines(accent, 6, 17, 14, 17); break;
                case "Text": Lines(pen, 4, 6, 4, 4, 16, 4, 16, 6); Lines(pen, 10, 4, 10, 16); Lines(accent, 7, 16, 13, 16); break;
                case "Line": Lines(pen, 4, 16, 16, 4); g.FillEllipse(green, 2, 14, 4, 4); g.FillEllipse(green, 14, 2, 4, 4); break;
                case "Rectangle": g.DrawRectangle(pen, 3, 5, 14, 10); break;
                case "Rounded Rectangle": g.DrawArc(pen, 3, 5, 6, 6, 180, 90); g.DrawArc(pen, 11, 5, 6, 6, 270, 90); g.DrawArc(pen, 11, 9, 6, 6, 0, 90); g.DrawArc(pen, 3, 9, 6, 6, 90, 90); Lines(pen, 6, 5, 14, 5); Lines(pen, 6, 15, 14, 15); Lines(pen, 3, 8, 3, 12); Lines(pen, 17, 8, 17, 12); break;
                case "Ellipse": g.DrawEllipse(pen, 3, 5, 14, 10); break;
                case "Freeform Shape": Lines(pen, 3, 14, 6, 4, 15, 6, 17, 13, 11, 16, 3, 14); break;
                case "New": File(); Plus(9, 11); break;
                case "Open": Lines(pen, 3, 15, 3, 5, 8, 5, 10, 7, 16, 7, 16, 9); Lines(accent, 3, 15, 6, 9, 18, 9, 15, 15, 3, 15); break;
                case "Save": Lines(pen, 4, 3, 14, 3, 17, 6, 17, 17, 4, 17, 4, 3); Lines(pen, 7, 3, 7, 8, 13, 8, 13, 3); g.DrawRectangle(accent, 7, 11, 7, 6); break;
                case "Cut": g.DrawEllipse(pen, 3, 12, 5, 5); g.DrawEllipse(pen, 12, 12, 5, 5); Lines(accent, 6, 12, 15, 3); Lines(accent, 14, 12, 5, 3); break;
                case "Copy":
                case "Duplicate Layer": Lines(accent, 4, 13, 4, 3, 13, 3, 13, 6); g.DrawRectangle(pen, 7, 6, 9, 11); break;
                case "Paste": g.DrawRectangle(pen, 5, 5, 11, 12); g.DrawRectangle(accent, 8, 3, 5, 4); Lines(pen, 8, 11, 13, 11); break;
                case "Crop to Selection": Lines(pen, 6, 3, 6, 14, 17, 14); Lines(accent, 3, 6, 14, 6, 14, 17); break;
                case "Deselect": g.DrawRectangle(dash, 3, 4, 14, 12); Lines(pen, 5, 15, 15, 5); break;
                case "Undo":
                case "Redo":
                case "Repeat Last Effect":
                    if (name != "Undo") { g.TranslateTransform(20, 0); g.ScaleTransform(-1, 1); }
                    Lines(accent, 7, 5, 3, 9, 7, 13); g.DrawBezier(pen, 4, 9, 13, 7, 17, 9, 17, 15); break;
                case "Add New Layer": g.DrawRectangle(pen, 3, 4, 11, 10); Plus(14, 14); break;
                case "Delete Layer": Lines(pen, 4, 6, 16, 6); Lines(pen, 6, 6, 7, 17, 13, 17, 14, 6); Lines(accent, 8, 6, 8, 3, 12, 3, 12, 6); break;
                case "Move Layer Up":
                case "Move Layer Down":
                    if (name == "Move Layer Down") { g.TranslateTransform(0, 20); g.ScaleTransform(1, -1); }
                    Lines(accent, 5, 9, 10, 4, 15, 9); Lines(pen, 10, 4, 10, 16); break;
                case "Merge Layer Down": Lines(pen, 3, 6, 7, 6, 10, 11, 15, 11); Lines(pen, 3, 14, 7, 14, 10, 11); Lines(accent, 13, 8, 16, 11, 13, 14); break;
                case "Adjust":
                case "Layer Properties": Lines(pen, 3, 6, 17, 6); Lines(pen, 3, 14, 17, 14); g.FillEllipse(green, 6, 4, 4, 4); g.FillEllipse(purple, 11, 12, 4, 4); break;
                case "Best Fit": Lines(pen, 3, 8, 3, 3, 8, 3); Lines(pen, 12, 3, 17, 3, 17, 8); Lines(pen, 17, 12, 17, 17, 12, 17); Lines(pen, 8, 17, 3, 17, 3, 12); g.DrawRectangle(accent, 7, 7, 6, 6); break;
                case "Visible":
                case "Hidden":
                    g.DrawClosedCurve(pen, new[] { new Point(2, 10), new Point(10, 5), new Point(18, 10), new Point(10, 15) }, 0.45f, FillMode.Alternate);
                    if (name == "Hidden") Lines(pen, 4, 16, 16, 4); else g.FillEllipse(green, 8, 8, 4, 4);
                    break;
                case "History": g.DrawEllipse(pen, 3, 3, 14, 14); Lines(accent, 10, 6, 10, 10, 13, 11); break;
                case "Close": Lines(pen, 5, 5, 15, 15); Lines(pen, 5, 15, 15, 5); break;
                case "Blur": g.DrawEllipse(dash, 3, 3, 14, 14); g.DrawEllipse(accent, 7, 7, 6, 6); break;
                case "Noise": g.FillEllipse(gold, 3, 5, 4, 4); g.FillEllipse(green, 11, 3, 3, 3); g.FillEllipse(purple, 8, 9, 4, 4); g.FillEllipse(gold, 13, 13, 4, 4); g.FillEllipse(green, 4, 13, 3, 3); break;
                case "Distort": g.DrawBezier(accent, 3, 7, 7, 1, 11, 14, 17, 7); g.DrawBezier(pen, 3, 13, 7, 7, 11, 20, 17, 13); break;
                case "Effect": Star(9, 11); g.FillEllipse(gold, 14, 3, 3, 3); break;

                case "Black and White":
                    g.FillPie(ink, 3, 3, 14, 14, 90, 180); g.FillPie(purple, 3, 3, 14, 14, 270, 180);
                    g.DrawEllipse(pen, 3, 3, 14, 14); Lines(accent, 10, 3, 10, 17); break;
                case "Sepia":
                    File(); g.FillEllipse(gold, 7, 6, 4, 4); Lines(accent, 7, 14, 10, 11, 13, 14);
                    Lines(pen, 8, 3, 8, 5); Lines(pen, 11, 3, 11, 5); break;
                case "Invert Colors":
                    g.FillEllipse(ink, 2, 5, 11, 11); g.FillEllipse(soft, 8, 4, 11, 11);
                    g.DrawEllipse(pen, 2, 5, 11, 11); g.DrawEllipse(accent, 8, 4, 11, 11);
                    Lines(accent, 5, 2, 8, 5, 5, 8); Lines(pen, 15, 18, 12, 15, 15, 12); break;
                case "Brightness / Contrast":
                    g.DrawEllipse(pen, 2, 4, 9, 9); g.FillEllipse(gold, 4, 6, 5, 5);
                    Lines(accent, 6, 1, 6, 3); Lines(accent, 6, 14, 6, 16); Lines(accent, 0, 8, 2, 8); Lines(accent, 11, 8, 13, 8);
                    Lines(accent, 2, 3, 3, 4); Lines(accent, 10, 12, 11, 13);
                    g.FillPie(ink, 12, 8, 8, 8, 90, 180); g.DrawEllipse(pen, 12, 8, 8, 8); Lines(accent, 16, 8, 16, 16); break;
                case "White Balance":
                    g.DrawRectangle(pen, 2, 3, 15, 13);
                    g.FillRectangle(gold, 4, 5, 5, 9); g.FillRectangle(soft, 10, 5, 5, 9);
                    Lines(pen, 7, 18, 12, 18); break;
                case "Hue / Saturation":
                    using (var red = new Pen(Color.FromArgb(244, 129, 137), 2.2f))
                    using (var yellow = new Pen(amber, 2.2f))
                    using (var blue = new Pen(Color.FromArgb(124, 166, 255), 2.2f))
                    {
                        g.DrawArc(red, 3, 3, 14, 14, 0, 120); g.DrawArc(yellow, 3, 3, 14, 14, 120, 120); g.DrawArc(blue, 3, 3, 14, 14, 240, 120);
                    }
                    g.DrawEllipse(pen, 7, 7, 6, 6); g.FillEllipse(green, 9, 9, 2, 2); break;
                case "Levels":
                    Lines(pen, 3, 14, 17, 14); Lines(pen, 3, 5, 3, 14);
                    int[] heights = { 3, 6, 4, 9, 6, 10, 7, 5, 8, 4, 6, 3 };
                    for (int i = 0; i < heights.Length; i++) g.DrawLine(accent, 4 + i, 14, 4 + i, 14 - heights[i]);
                    g.FillPolygon(ink, new[] { new Point(2, 17), new Point(5, 15), new Point(8, 17) });
                    g.FillPolygon(purple, new[] { new Point(12, 17), new Point(15, 15), new Point(18, 17) }); break;
                case "Posterize":
                    for (int i = 0; i < 5; i++)
                    {
                        using var band = new SolidBrush(Color.FromArgb(40 + i * 45, lavender));
                        g.FillRectangle(band, 3 + i * 3, 4, 3, 12);
                    }
                    g.DrawRectangle(pen, 3, 4, 14, 12); Lines(accent, 3, 17, 17, 17); break;

                case "Drop Shadow":
                    g.FillRectangle(warm, 8, 8, 9, 9); g.DrawRectangle(pen, 3, 3, 9, 9);
                    Lines(accent, 9, 10, 16, 17); Lines(accent, 12, 17, 16, 17, 16, 13); break;
                case "Inner Shadow":
                    g.FillRectangle(soft, 3, 3, 14, 14); Frame(3, 3, 14, 14); g.DrawRectangle(accent, 6, 6, 10, 10);
                    Lines(lilac, 3, 3, 15, 3); Lines(lilac, 3, 3, 3, 15); break;
                case "Outer Outline":
                    g.DrawRectangle(accent, 2, 2, 16, 16); g.DrawRectangle(pen, 5, 5, 10, 10); g.FillRectangle(faint, 6, 6, 8, 8); break;
                case "Feather Edges":
                    g.FillRectangle(faint, 2, 4, 16, 12); g.FillRectangle(soft, 4, 2, 12, 16);
                    g.DrawRectangle(dash, 4, 4, 12, 12); g.DrawRectangle(pen, 6, 6, 8, 8); break;
                case "Alpha to Grayscale":
                    Checker(1, 5, 9); Lines(accent, 10, 9, 13, 9, 11, 7); Lines(accent, 13, 9, 11, 11);
                    g.FillEllipse(purple, 13, 4, 7, 10); g.DrawEllipse(pen, 13, 4, 7, 10); break;
                case "Grayscale to Alpha":
                    g.FillEllipse(ink, 0, 4, 8, 11); g.DrawEllipse(pen, 0, 4, 8, 11); g.FillEllipse(green, 2, 6, 4, 7);
                    Lines(accent, 9, 9, 12, 9, 10, 7); Lines(accent, 12, 9, 10, 11); Checker(13, 5, 7); break;

                case "Gaussian Blur":
                    g.DrawCurve(accent, new[] { new Point(2, 14), new Point(5, 13), new Point(7, 7), new Point(10, 4), new Point(13, 7), new Point(15, 13), new Point(18, 14) });
                    Lines(pen, 2, 15, 18, 15); Lines(dash, 2, 17, 18, 17); break;
                case "Box Blur":
                    for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++)
                    {
                        if (x == 1 && y == 1) g.FillRectangle(green, 4 + x * 4, 4 + y * 4, 4, 4);
                        else g.DrawRectangle(pen, 4 + x * 4, 4 + y * 4, 4, 4);
                    }
                    break;
                case "Surface Blur":
                    g.FillRectangle(faint, 3, 4, 14, 12); g.DrawRectangle(pen, 3, 4, 14, 12); Lines(accent, 3, 4, 17, 4);
                    g.DrawCurve(lilac, new[] { new Point(5, 8), new Point(8, 6), new Point(10, 11), new Point(13, 8), new Point(15, 10) });
                    g.FillEllipse(gold, 5, 12, 2, 2); g.FillEllipse(green, 13, 12, 2, 2); break;
                case "Zoom Blur":
                    g.FillEllipse(green, 8, 8, 4, 4);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        Lines(i % 2 == 0 ? accent : pen, (int)(10 + Math.Cos(a) * 4), (int)(10 + Math.Sin(a) * 4),
                            (int)(10 + Math.Cos(a) * 8), (int)(10 + Math.Sin(a) * 8));
                    }
                    Lines(dash, 3, 3, 7, 3); Lines(dash, 13, 3, 17, 3, 17, 7); Lines(dash, 17, 13, 17, 17, 13, 17); Lines(dash, 7, 17, 3, 17, 3, 13); break;
                case "Motion Blur":
                    using (var trail = new Pen(Color.FromArgb(90, lavender), 1.35f)) Lines(trail, 3, 5, 11, 5);
                    Lines(accent, 3, 8, 14, 8); Lines(pen, 3, 11, 17, 11); g.DrawRectangle(pen, 12, 13, 5, 4); break;
                case "Radial Blur":
                    g.DrawBezier(accent, 10, 10, 18, 2, 18, 18, 7, 17); g.DrawBezier(pen, 10, 10, 2, 18, 2, 2, 17, 7);
                    g.DrawEllipse(accent, 8, 8, 4, 4); g.FillEllipse(green, 9, 9, 2, 2); break;

                case "Sharpen":
                    Lines(pen, 2, 16, 8, 5, 14, 16, 2, 16); Lines(accent, 8, 5, 8, 1);
                    Lines(accent, 5, 3, 8, 1, 11, 3); Lines(accent, 0, 9, 3, 9, 2, 7); Lines(accent, 13, 9, 16, 9, 14, 7);
                    Lines(accent, 0, 13, 3, 13, 2, 15); Lines(accent, 13, 13, 16, 13, 14, 15); break;
                case "Vignette":
                    g.DrawEllipse(pen, 3, 3, 14, 14); g.DrawEllipse(accent, 6, 6, 8, 8);
                    g.FillPolygon(ink, new[] { new Point(3, 3), new Point(9, 3), new Point(3, 9) });
                    g.FillPolygon(ink, new[] { new Point(17, 3), new Point(11, 3), new Point(17, 9) });
                    g.FillPolygon(ink, new[] { new Point(3, 17), new Point(9, 17), new Point(3, 11) });
                    g.FillPolygon(ink, new[] { new Point(17, 17), new Point(11, 17), new Point(17, 11) }); break;
                case "Curves":
                    Lines(pen, 3, 3, 3, 17, 17, 17); g.DrawCurve(accent, new[] { new Point(5, 15), new Point(8, 15), new Point(9, 7), new Point(13, 5), new Point(16, 4) });
                    g.FillEllipse(purple, 7, 13, 3, 3); g.FillEllipse(green, 11, 3, 3, 3); break;
                case "Technicolor":
                    using (var red = new SolidBrush(Color.FromArgb(190, 244, 129, 137)))
                    using (var yellow = new SolidBrush(Color.FromArgb(190, 251, 202, 131)))
                    using (var blue = new SolidBrush(Color.FromArgb(190, 124, 166, 255)))
                    {
                        g.FillEllipse(red, 1, 5, 10, 10); g.FillEllipse(yellow, 9, 5, 10, 10); g.FillEllipse(blue, 5, 8, 10, 10);
                    }
                    g.DrawEllipse(pen, 1, 5, 10, 10); g.DrawEllipse(pen, 9, 5, 10, 10); g.DrawEllipse(pen, 5, 8, 10, 10); break;
                case "High Contrast Black and White":
                    g.FillPolygon(purple, new[] { new Point(3, 3), new Point(17, 3), new Point(3, 17) });
                    Frame(3, 3, 14, 14); Lines(accent, 4, 4, 16, 16); g.FillEllipse(ink, 12, 4, 4, 4); break;
                case "Old Time Photo":
                    Frame(2, 3, 16, 14); g.FillRectangle(warm, 4, 5, 12, 8); g.FillEllipse(gold, 6, 6, 3, 3);
                    Lines(pen, 4, 13, 8, 9, 11, 12, 14, 8, 16, 13); Lines(accent, 4, 15, 16, 15); break;
                case "Light Leak":
                    Frame(3, 3, 14, 14); g.FillPolygon(warm, new[] { new Point(17, 3), new Point(17, 10), new Point(10, 3) });
                    g.FillPolygon(gold, new[] { new Point(17, 3), new Point(17, 6), new Point(14, 3) });
                    Lines(accent, 4, 14, 8, 9, 11, 13, 16, 8); g.FillEllipse(green, 4, 4, 3, 3); break;

                case "Pixelate":
                    for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++)
                    {
                        if ((x + y) % 3 == 0) g.FillRectangle(green, 3 + x * 4, 3 + y * 4, 3, 3);
                        else if ((x + y) % 3 == 1) g.FillRectangle(faint, 3 + x * 4, 3 + y * 4, 3, 3);
                        g.DrawRectangle(pen, 3 + x * 4, 3 + y * 4, 3, 3);
                    }
                    break;
                case "Dithering":
                    for (int y = 0; y < 4; y++) for (int x = 0; x < 5; x++)
                    {
                        int radius = (x + y) % 3;
                        g.FillEllipse(radius == 2 ? green : radius == 1 ? purple : gold, 2 + x * 4 - radius, 3 + y * 4 - radius, radius * 2 + 1, radius * 2 + 1);
                    }
                    Lines(dash, 1, 18, 19, 18); break;
                case "Polar Inversion":
                    g.DrawEllipse(pen, 3, 3, 14, 14); g.DrawEllipse(accent, 7, 7, 6, 6);
                    Lines(accent, 4, 4, 9, 9); Lines(accent, 5, 9, 9, 9, 9, 5);
                    Lines(pen, 16, 16, 11, 11); Lines(pen, 11, 11, 11, 15); Lines(pen, 11, 11, 15, 11); break;
                case "Twirl":
                    for (int i = 0; i < 42; i++)
                    {
                        double angle = i * .42, radius = 1 + i * .18;
                        Lines(i > 25 ? accent : pen, (int)(10 + Math.Cos(angle) * radius), (int)(10 + Math.Sin(angle) * radius),
                            (int)(10 + Math.Cos(angle + .42) * (radius + .18)), (int)(10 + Math.Sin(angle + .42) * (radius + .18)));
                    }
                    g.FillEllipse(green, 9, 9, 2, 2); break;
                case "Displacement":
                    g.DrawRectangle(dash, 2, 5, 11, 11); g.DrawRectangle(accent, 7, 2, 11, 11);
                    Lines(pen, 2, 8, 7, 5); Lines(pen, 2, 13, 7, 10); Lines(accent, 10, 5, 15, 2); Lines(accent, 10, 10, 15, 7);
                    Lines(goldPen, 13, 14, 18, 14, 16, 12); Lines(goldPen, 18, 14, 16, 16); break;
                case "Bulge":
                    g.DrawBezier(pen, 2, 4, 6, 1, 14, 1, 18, 4); g.DrawBezier(pen, 2, 16, 6, 19, 14, 19, 18, 16);
                    g.DrawBezier(accent, 4, 2, 1, 6, 1, 14, 4, 18); g.DrawBezier(accent, 16, 2, 19, 6, 19, 14, 16, 18);
                    Lines(pen, 8, 10, 12, 10); Lines(accent, 1, 10, 3, 10, 2, 8); Lines(accent, 19, 10, 17, 10, 18, 8); break;
                case "Wave":
                    Frame(2, 3, 16, 14);
                    g.DrawCurve(accent, new[] { new Point(4, 6), new Point(7, 3), new Point(9, 9), new Point(12, 6), new Point(15, 3), new Point(17, 6) });
                    g.DrawCurve(pen, new[] { new Point(4, 10), new Point(7, 7), new Point(9, 13), new Point(12, 10), new Point(15, 7), new Point(17, 10) });
                    g.DrawCurve(lilac, new[] { new Point(4, 14), new Point(7, 11), new Point(9, 17), new Point(12, 14), new Point(15, 11), new Point(17, 14) }); break;
                case "Zigzag":
                    Lines(pen, 2, 4, 18, 4); Lines(pen, 2, 16, 18, 16);
                    Lines(accent, 3, 7, 6, 13, 9, 7, 12, 13, 15, 7, 18, 11); g.FillEllipse(green, 2, 6, 2, 2); break;
                case "Roll":
                    Lines(pen, 5, 3, 14, 3, 17, 6, 17, 13, 14, 16, 5, 16, 5, 3);
                    g.DrawBezier(accent, 14, 3, 10, 5, 11, 9, 14, 9); g.DrawBezier(accent, 14, 9, 17, 9, 17, 6, 14, 3);
                    Lines(accent, 3, 12, 6, 9, 11, 12, 14, 17); Lines(accent, 10, 17, 14, 17, 14, 13); break;

                case "Clouds":
                    g.DrawClosedCurve(pen, new[] { new Point(3, 14), new Point(2, 11), new Point(5, 9), new Point(5, 6), new Point(9, 4), new Point(12, 6), new Point(15, 6), new Point(18, 9), new Point(17, 12), new Point(15, 14) }, .35f, FillMode.Alternate);
                    Lines(accent, 5, 17, 9, 17); Lines(accent, 12, 17, 16, 17); break;
                case "Fractal Noise":
                    Lines(pen, 10, 17, 10, 5); Lines(accent, 10, 12, 5, 9, 3, 5); Lines(accent, 10, 10, 15, 7, 17, 3);
                    Lines(pen, 5, 9, 5, 5); Lines(pen, 15, 7, 14, 3); Lines(lilac, 10, 7, 7, 4); Lines(goldPen, 10, 14, 15, 12);
                    Lines(dash, 3, 18, 17, 18); break;
                case "Checkerboard":
                    for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++)
                    {
                        if ((x + y) % 2 == 0) g.FillRectangle((x + y) % 4 == 0 ? green : purple, 3 + x * 4, 3 + y * 4, 3, 3);
                        else g.DrawRectangle(pen, 3 + x * 4, 3 + y * 4, 3, 3);
                    }
                    break;
                case "Lens Distortion":
                    g.DrawEllipse(pen, 4, 2, 12, 16); g.DrawEllipse(accent, 7, 5, 6, 10);
                    g.DrawBezier(accent, 6, 3, 3, 7, 3, 13, 6, 17); g.DrawBezier(accent, 14, 3, 17, 7, 17, 13, 14, 17);
                    Lines(pen, 10, 3, 10, 17); Lines(dash, 1, 10, 19, 10); break;
                case "Tunnel":
                    g.DrawRectangle(pen, 2, 2, 16, 16); g.DrawRectangle(accent, 5, 5, 10, 10); g.DrawRectangle(pen, 7, 7, 6, 6);
                    Lines(accent, 2, 2, 7, 7); Lines(accent, 18, 2, 13, 7); Lines(accent, 2, 18, 7, 13); Lines(accent, 18, 18, 13, 13);
                    g.FillEllipse(green, 9, 9, 2, 2); break;
                case "Marble":
                    Frame(2, 3, 16, 14);
                    g.DrawBezier(accent, 3, 5, 7, 2, 5, 10, 10, 9); g.DrawBezier(accent, 10, 9, 14, 8, 12, 15, 17, 15);
                    g.DrawBezier(lilac, 3, 11, 8, 7, 8, 16, 14, 13); g.DrawBezier(lilac, 14, 13, 16, 12, 16, 8, 18, 6); break;

                case "Emboss":
                    g.FillPolygon(purple, new[] { new Point(3, 3), new Point(13, 3), new Point(3, 13) });
                    Frame(3, 3, 14, 14); Lines(accent, 4, 4, 15, 15); Lines(lilac, 4, 15, 15, 4); break;
                case "Edge Detect":
                    Frame(3, 3, 14, 14); Lines(accent, 3, 8, 3, 3, 8, 3); Lines(accent, 12, 3, 17, 3, 17, 8);
                    Lines(accent, 3, 12, 3, 17, 8, 17); Lines(accent, 12, 17, 17, 17, 17, 12);
                    g.DrawEllipse(pen, 7, 7, 6, 6); g.FillEllipse(green, 9, 9, 2, 2); break;
                case "Pixelate Triangles":
                    Lines(pen, 3, 3, 17, 17); Lines(pen, 17, 3, 3, 17); Frame(3, 3, 14, 14);
                    g.FillPolygon(green, new[] { new Point(4, 4), new Point(9, 4), new Point(4, 9) });
                    g.FillPolygon(purple, new[] { new Point(11, 4), new Point(16, 4), new Point(16, 9) });
                    g.FillPolygon(gold, new[] { new Point(4, 11), new Point(4, 16), new Point(9, 16) });
                    g.FillPolygon(soft, new[] { new Point(11, 16), new Point(16, 11), new Point(16, 16) }); break;
                case "Emboss2":
                    Lines(pen, 10, 2, 18, 10, 10, 18, 2, 10, 10, 2); Lines(accent, 7, 3, 17, 10, 10, 17);
                    Lines(lilac, 3, 10, 10, 3); Lines(lilac, 7, 7, 13, 13); g.FillEllipse(green, 9, 9, 2, 2); break;
                case "Contour":
                    g.DrawClosedCurve(pen, new[] { new Point(3, 7), new Point(7, 3), new Point(13, 4), new Point(17, 9), new Point(13, 16), new Point(6, 16), new Point(2, 12) }, .35f, FillMode.Alternate);
                    g.DrawClosedCurve(lilac, new[] { new Point(5, 9), new Point(9, 5), new Point(13, 7), new Point(15, 11), new Point(11, 14), new Point(7, 13) }, .4f, FillMode.Alternate);
                    g.DrawClosedCurve(accent, new[] { new Point(8, 9), new Point(10, 7), new Point(12, 9), new Point(11, 12), new Point(8, 11) }, .4f, FillMode.Alternate); break;
                case "Edges Only":
                    Lines(accent, 2, 7, 2, 2, 7, 2); Lines(accent, 13, 2, 18, 2, 18, 7);
                    Lines(accent, 2, 13, 2, 18, 7, 18); Lines(accent, 13, 18, 18, 18, 18, 13);
                    g.DrawEllipse(dash, 6, 6, 8, 8); break;

                case "Add Noise":
                    Frame(3, 3, 14, 14); Plus(6, 7); Plus(14, 13);
                    g.FillEllipse(purple, 12, 5, 2, 2); g.FillEllipse(gold, 5, 13, 2, 2); g.FillEllipse(green, 14, 8, 2, 2); g.FillEllipse(purple, 9, 15, 1, 1); break;
                case "Median":
                    for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++)
                        g.DrawRectangle(x == 1 && y == 1 ? accent : pen, 3 + x * 5, 3 + y * 5, 4, 4);
                    g.FillEllipse(green, 8, 8, 4, 4); Lines(goldPen, 1, 10, 19, 10); break;
                case "Remove Noise":
                    g.FillEllipse(purple, 1, 3, 2, 2); g.FillEllipse(gold, 5, 6, 2, 2); g.FillEllipse(green, 2, 10, 2, 2); g.FillEllipse(purple, 6, 14, 2, 2); g.FillEllipse(gold, 1, 16, 1, 1);
                    Lines(pen, 8, 4, 14, 4, 12, 9, 12, 12, 8, 12, 8, 9, 8, 4);
                    g.DrawEllipse(accent, 9, 14, 9, 4); Lines(accent, 11, 18, 16, 18, 15, 16); break;
                case "Film Grain":
                    Frame(2, 3, 16, 14);
                    for (int x = 4; x < 17; x += 4) { g.DrawRectangle(pen, x, 4, 2, 2); g.DrawRectangle(pen, x, 14, 2, 2); }
                    g.FillEllipse(gold, 5, 8, 2, 2); g.FillEllipse(purple, 9, 11, 2, 2); g.FillEllipse(green, 12, 7, 2, 2); g.FillEllipse(gold, 15, 10, 1, 1); g.FillEllipse(purple, 7, 13, 1, 1); break;

                case "Chalk & Charcoal":
                    Lines(pen, 3, 16, 13, 3); Lines(lilac, 6, 17, 17, 5);
                    for (int i = 0; i < 6; i++) g.FillEllipse(gold, 4 + i * 2, 14 - i * 2, 1, 1);
                    Lines(accent, 2, 18, 8, 18); break;
                case "Ink Outline":
                    Lines(pen, 5, 8, 5, 4, 8, 2, 12, 2, 15, 5, 15, 8, 13, 16, 16, 16, 7, 16, 5, 8);
                    Lines(accent, 7, 9, 10, 6, 13, 9, 10, 12, 7, 9); g.FillEllipse(green, 9, 8, 2, 2); break;
                case "Pencil Sketch":
                    Lines(lilac, 2, 5, 18, 5); Lines(lilac, 2, 8, 15, 8); Lines(lilac, 2, 11, 18, 11); Lines(lilac, 2, 14, 16, 14);
                    Lines(pen, 5, 18, 7, 12, 16, 3, 18, 5, 9, 15, 5, 18); Lines(goldPen, 7, 12, 9, 15); break;
                case "Oil Painting":
                    g.DrawEllipse(pen, 2, 4, 14, 13); g.FillEllipse(gold, 4, 7, 3, 3); g.FillEllipse(green, 10, 5, 3, 3); g.FillEllipse(purple, 5, 12, 3, 3);
                    g.FillEllipse(ink, 11, 11, 3, 3); Lines(accent, 13, 3, 17, 8); Lines(pen, 11, 1, 13, 3); break;
                case "Watercolor":
                    g.DrawClosedCurve(lilac, new[] { new Point(3, 12), new Point(2, 8), new Point(6, 5), new Point(11, 6), new Point(16, 5), new Point(18, 10), new Point(15, 15), new Point(8, 17), new Point(4, 15) }, .4f, FillMode.Alternate);
                    g.FillEllipse(soft, 5, 8, 9, 7); g.DrawBezier(accent, 10, 1, 6, 5, 15, 5, 10, 10); g.DrawBezier(accent, 10, 1, 14, 5, 5, 5, 10, 10); break;
                case "Plastic Wrap":
                    g.FillPolygon(faint, new[] { new Point(3, 4), new Point(16, 2), new Point(18, 15), new Point(6, 18), new Point(2, 10) });
                    Lines(pen, 3, 4, 16, 2, 18, 15, 6, 18, 2, 10, 3, 4);
                    g.DrawBezier(accent, 4, 5, 9, 8, 7, 14, 15, 15); g.DrawBezier(lilac, 15, 3, 12, 8, 16, 9, 13, 13); Star(16, 5); break;
                case "Mosaic Tiles":
                    Frame(2, 2, 16, 16); Lines(pen, 10, 2, 10, 18); Lines(pen, 2, 10, 18, 10);
                    Lines(accent, 3, 3, 8, 3); Lines(accent, 3, 3, 3, 8); Lines(lilac, 12, 12, 17, 12); Lines(lilac, 12, 12, 12, 17);
                    g.FillPolygon(soft, new[] { new Point(3, 9), new Point(9, 3), new Point(9, 9) }); g.FillPolygon(warm, new[] { new Point(11, 11), new Point(17, 11), new Point(17, 17) }); break;
                case "Smudge":
                    g.DrawBezier(accent, 2, 14, 5, 5, 11, 6, 10, 12); g.DrawBezier(lilac, 10, 12, 9, 16, 15, 16, 18, 10);
                    g.DrawBezier(pen, 4, 16, 8, 10, 13, 11, 16, 6); g.FillEllipse(gold, 14, 3, 4, 4); g.FillEllipse(green, 2, 13, 2, 2); break;

                case "Frosted Glass":
                    Frame(2, 3, 16, 14); Lines(lilac, 3, 4, 17, 15); Lines(lilac, 8, 3, 17, 10);
                    Lines(accent, 10, 3, 10, 8); Lines(accent, 7, 5, 13, 5); Lines(accent, 8, 4, 12, 7); Lines(accent, 12, 4, 8, 7);
                    g.FillEllipse(gold, 4, 12, 2, 2); g.FillEllipse(green, 15, 7, 2, 2); break;
                case "Gaussian Blur+":
                    g.DrawCurve(lilac, new[] { new Point(2, 13), new Point(5, 12), new Point(7, 6), new Point(10, 3), new Point(13, 6), new Point(15, 12), new Point(18, 13) });
                    g.DrawCurve(accent, new[] { new Point(3, 15), new Point(6, 14), new Point(8, 8), new Point(10, 6), new Point(12, 8), new Point(14, 14), new Point(17, 15) });
                    Plus(16, 4); Lines(pen, 2, 17, 18, 17); break;
                case "Simple Blur":
                    g.FillRectangle(faint, 2, 4, 14, 12); g.FillRectangle(soft, 4, 2, 12, 14);
                    g.DrawRectangle(dash, 4, 4, 12, 12); Lines(accent, 6, 7, 14, 7); Lines(accent, 6, 10, 12, 10); Lines(accent, 6, 13, 14, 13); break;
                case "Selective Blur":
                    g.DrawEllipse(dash, 2, 2, 16, 16); g.DrawRectangle(pen, 6, 6, 8, 8); Lines(accent, 6, 10, 14, 10);
                    g.FillEllipse(purple, 1, 4, 2, 2); g.FillEllipse(gold, 17, 5, 2, 2); g.FillEllipse(green, 3, 16, 2, 2); g.FillEllipse(purple, 15, 16, 2, 2); break;

                case "Swap": Lines(pen, 4, 7, 16, 7, 13, 4); Lines(accent, 16, 13, 4, 13, 7, 16); break;

                case "Dream":
                    g.FillEllipse(faint, 2, 3, 14, 14); g.FillEllipse(purple, 3, 3, 11, 11);
                    g.FillEllipse(ink, 6, 2, 10, 10); g.DrawEllipse(lilac, 3, 3, 11, 11);
                    Lines(goldPen, 14, 3, 15, 5, 13, 5, 14, 3); Lines(accent, 3, 13, 4, 15, 2, 15, 3, 13);
                    g.FillEllipse(gold, 13, 12, 2, 2); break;
                case "Pastel":
                    g.FillPolygon(soft, new[] { new Point(2, 7), new Point(5, 3), new Point(13, 4), new Point(16, 7), new Point(13, 9), new Point(4, 9) });
                    g.FillPolygon(warm, new[] { new Point(3, 10), new Point(7, 7), new Point(15, 8), new Point(17, 11), new Point(13, 13), new Point(5, 13) });
                    g.FillPolygon(faint, new[] { new Point(2, 13), new Point(6, 10), new Point(14, 11), new Point(16, 15), new Point(11, 17), new Point(4, 16) });
                    Lines(lilac, 4, 5, 7, 4, 10, 5); Lines(goldPen, 6, 9, 9, 8, 12, 9); Lines(accent, 4, 14, 7, 13, 10, 14);
                    g.FillEllipse(gold, 15, 3, 2, 2); g.FillEllipse(purple, 2, 11, 2, 2); break;
                case "Splatter":
                    {
                        var splatterShape = new[] { new Point(8, 2), new Point(10, 6), new Point(14, 4), new Point(13, 8), new Point(18, 10), new Point(13, 12), new Point(15, 17), new Point(11, 14), new Point(8, 18), new Point(6, 13), new Point(2, 15), new Point(4, 11), new Point(1, 8), new Point(6, 7) };
                        g.FillPolygon(purple, splatterShape); g.DrawPolygon(pen, splatterShape);
                        g.FillEllipse(green, 2, 3, 3, 3); g.FillEllipse(gold, 16, 2, 2, 2); g.FillEllipse(green, 17, 15, 2, 2); g.FillEllipse(gold, 3, 17, 2, 2);
                        Lines(accent, 1, 12, 3, 11); Lines(goldPen, 12, 1, 13, 3); Lines(lilac, 18, 6, 19, 5); break;
                    }
                case "Bokeh Blur":
                    g.FillEllipse(faint, 1, 4, 10, 10); g.DrawEllipse(lilac, 1, 4, 10, 10);
                    g.FillEllipse(soft, 8, 7, 11, 11); g.DrawEllipse(accent, 8, 7, 11, 11);
                    g.FillEllipse(warm, 11, 1, 7, 7); g.DrawEllipse(goldPen, 11, 1, 7, 7);
                    g.DrawArc(lilac, 3, 6, 6, 6, 200, 80); g.DrawArc(accent, 10, 9, 7, 7, 200, 80); g.DrawArc(goldPen, 13, 3, 3, 3, 200, 80); break;
                case "Fragment Blur":
                    g.DrawRectangle(dash, 3, 3, 14, 14);
                    g.FillRectangle(faint, 1, 5, 8, 4); g.DrawRectangle(lilac, 1, 5, 8, 4);
                    g.FillRectangle(soft, 10, 1, 8, 4); g.DrawRectangle(accent, 10, 1, 8, 4);
                    g.FillRectangle(warm, 7, 9, 10, 4); g.DrawRectangle(goldPen, 7, 9, 10, 4);
                    g.FillRectangle(faint, 4, 14, 7, 4); g.DrawRectangle(pen, 4, 14, 7, 4);
                    Lines(pen, 3, 3, 5, 5); Lines(pen, 17, 3, 16, 5); Lines(pen, 10, 17, 11, 14); Lines(accent, 3, 17, 4, 16); break;
                case "Gradient Blocks":
                    {
                        int[] blockXs = { 1, 7, 13 };
                        int[] blockYs = { 11, 6, 1 };
                        using (var blockGradient = new LinearGradientBrush(new Rectangle(1, 1, 18, 17), lavender, EditorTheme.Accent, 0f))
                        {
                            for (int block = 0; block < blockXs.Length; block++)
                            {
                                int x = blockXs[block], y = blockYs[block];
                                g.FillPolygon(blockGradient, new[] { new Point(x, y), new Point(x + 2, y - 2), new Point(x + 6, y), new Point(x + 4, y + 2) });
                                g.FillPolygon(soft, new[] { new Point(x, y), new Point(x + 4, y + 2), new Point(x + 4, y + 6), new Point(x, y + 4) });
                                g.FillPolygon(warm, new[] { new Point(x + 4, y + 2), new Point(x + 6, y), new Point(x + 6, y + 4), new Point(x + 4, y + 6) });
                                Lines(pen, x, y, x + 2, y - 2, x + 6, y, x + 4, y + 2, x, y);
                                Lines(pen, x, y, x, y + 4, x + 4, y + 6, x + 6, y + 4, x + 6, y);
                                Lines(pen, x + 4, y + 2, x + 4, y + 6); Lines(accent, x + 1, y, x + 5, y);
                            }
                        }
                        break;
                    }
                case "Sketch Blur":
                    g.DrawClosedCurve(lilac, new[] { new Point(2, 5), new Point(7, 2), new Point(15, 3), new Point(18, 8), new Point(16, 15), new Point(10, 18), new Point(4, 16), new Point(2, 11) }, .45f, FillMode.Alternate);
                    g.DrawClosedCurve(pen, new[] { new Point(3, 6), new Point(8, 4), new Point(14, 4), new Point(16, 9), new Point(15, 14), new Point(10, 16), new Point(5, 15), new Point(3, 11) }, .4f, FillMode.Alternate);
                    Lines(lilac, 5, 7, 7, 9, 6, 11, 8, 13); Lines(lilac, 12, 6, 11, 9, 13, 11, 12, 13);
                    Lines(dash, 3, 18, 17, 18); Lines(accent, 15, 2, 17, 4); break;
                case "Crystalize":
                    {
                        var crystalShape = new[] { new Point(10, 1), new Point(16, 5), new Point(18, 12), new Point(11, 18), new Point(4, 15), new Point(2, 7) };
                        g.FillPolygon(faint, crystalShape); g.DrawPolygon(pen, crystalShape);
                        g.FillPolygon(soft, new[] { new Point(10, 1), new Point(16, 5), new Point(8, 8) });
                        g.FillPolygon(warm, new[] { new Point(8, 8), new Point(18, 12), new Point(11, 18) });
                        Lines(lilac, 10, 1, 8, 8, 2, 7); Lines(accent, 8, 8, 16, 5, 18, 12); Lines(goldPen, 8, 8, 11, 18, 4, 15);
                        Lines(accent, 15, 1, 15, 4); Lines(accent, 13, 2, 17, 2); break;
                    }
                case "Dents":
                    Lines(pen, 2, 4, 3, 4); g.DrawArc(pen, 3, 2, 5, 5, 0, 180);
                    Lines(pen, 8, 4, 10, 4); g.DrawArc(pen, 10, 2, 5, 5, 0, 180); Lines(pen, 15, 4, 18, 4);
                    Lines(pen, 2, 4, 2, 17, 18, 17, 18, 4);
                    Lines(lilac, 5, 10, 8, 12, 11, 10, 14, 12, 17, 10); Lines(accent, 5, 14, 8, 13, 11, 15, 14, 13); break;
                case "Jitter":
                    g.DrawRectangle(dash, 2, 4, 16, 12);
                    Lines(accent, 3, 3, 5, 5, 14, 4, 17, 6, 16, 14, 14, 16, 6, 15, 3, 13, 3, 3);
                    Lines(pen, 5, 8, 7, 7, 9, 9, 11, 7, 13, 8, 15, 7); Lines(lilac, 5, 12, 7, 11, 9, 13, 11, 11, 13, 12, 15, 11);
                    Lines(goldPen, 1, 7, 3, 7); Lines(goldPen, 17, 13, 19, 13); Lines(goldPen, 9, 1, 9, 3); Lines(goldPen, 11, 17, 11, 19); break;
                case "Morphology":
                    Star(4, 4); Lines(accent, 4, 9, 4, 12, 2, 10); Lines(accent, 4, 12, 6, 10); g.FillEllipse(green, 3, 15, 3, 3);
                    g.FillEllipse(ink, 13, 3, 4, 4); Lines(lilac, 15, 8, 15, 11, 13, 9); Lines(lilac, 15, 11, 17, 9);
                    Lines(accent, 10, 12, 13, 10, 16, 11, 19, 14, 17, 17, 13, 19, 10, 17, 10, 12); g.FillEllipse(soft, 12, 13, 6, 5); break;
                case "Stitch":
                    Lines(pen, 5, 2, 5, 18); Lines(dash, 7, 2, 7, 18);
                    for (int stitchY = 3; stitchY < 17; stitchY += 4)
                    {
                        Lines(accent, 5, stitchY, 7, stitchY + 2); Lines(lilac, 7, stitchY, 5, stitchY + 2);
                    }
                    g.DrawBezier(goldPen, 7, 18, 10, 18, 10, 15, 12, 15); g.FillEllipse(ink, 11, 14, 2, 2); break;
                case "Tile Reflection":
                    g.DrawRectangle(pen, 2, 2, 16, 7); Lines(pen, 10, 2, 10, 9);
                    g.FillPolygon(green, new[] { new Point(2, 2), new Point(10, 2), new Point(2, 9) }); g.FillEllipse(gold, 14, 4, 3, 3);
                    Lines(dash, 1, 10, 19, 10); g.DrawRectangle(lilac, 2, 11, 16, 7); Lines(lilac, 10, 11, 10, 18);
                    g.FillPolygon(faint, new[] { new Point(2, 18), new Point(10, 18), new Point(2, 11) }); g.FillEllipse(warm, 14, 13, 3, 3);
                    Lines(accent, 18, 8, 18, 12, 16, 10); Lines(accent, 18, 12, 19, 10); break;
                case "Twist":
                    g.DrawBezier(accent, 4, 2, 9, 5, 11, 15, 16, 18); g.DrawBezier(lilac, 16, 2, 11, 5, 9, 15, 4, 18);
                    Lines(pen, 4, 2, 4, 5); Lines(pen, 16, 2, 16, 5); Lines(pen, 4, 15, 4, 18); Lines(pen, 16, 15, 16, 18);
                    Lines(goldPen, 2, 8, 5, 8, 3, 6); Lines(goldPen, 2, 8, 5, 8, 3, 10);
                    Lines(goldPen, 18, 12, 15, 12, 17, 10); Lines(goldPen, 18, 12, 15, 12, 17, 14); break;
                case "Apply Mask":
                    Frame(2, 3, 16, 14); Checker(4, 6, 6);
                    g.FillEllipse(soft, 8, 5, 9, 10); g.DrawEllipse(accent, 8, 5, 9, 10); Lines(pen, 8, 10, 17, 10);
                    Lines(lilac, 11, 7, 15, 7); Lines(lilac, 11, 13, 15, 13);
                    Lines(goldPen, 15, 1, 15, 4, 13, 2); Lines(goldPen, 15, 4, 17, 2); break;
                case "Bevel Object":
                    g.FillPolygon(soft, new[] { new Point(10, 2), new Point(18, 6), new Point(10, 10), new Point(2, 6) });
                    g.FillPolygon(faint, new[] { new Point(2, 6), new Point(10, 10), new Point(10, 18), new Point(2, 14) });
                    g.FillPolygon(warm, new[] { new Point(10, 10), new Point(18, 6), new Point(18, 14), new Point(10, 18) });
                    Lines(pen, 10, 2, 18, 6, 18, 14, 10, 18, 2, 14, 2, 6, 10, 2);
                    Lines(pen, 2, 6, 10, 10, 18, 6); Lines(pen, 10, 10, 10, 18);
                    Lines(accent, 3, 6, 10, 10, 17, 6); Lines(lilac, 10, 3, 17, 6); Lines(goldPen, 3, 6, 10, 10, 10, 17); break;
                case "Paste Alpha":
                    Lines(pen, 4, 4, 16, 4, 16, 18, 4, 18, 4, 4); g.DrawRectangle(accent, 7, 2, 6, 4); Checker(6, 7, 6);
                    Lines(accent, 13, 8, 16, 16); Lines(accent, 13, 8, 10, 16); Lines(lilac, 11, 13, 15, 13);
                    Lines(goldPen, 17, 7, 19, 7); Lines(goldPen, 18, 6, 18, 8); break;
                case "Trail":
                    g.FillEllipse(faint, 1, 14, 6, 6); g.FillEllipse(soft, 5, 10, 7, 7); g.FillEllipse(warm, 10, 5, 8, 8);
                    g.DrawEllipse(pen, 11, 4, 7, 7); g.FillEllipse(green, 13, 6, 3, 3);
                    Lines(lilac, 1, 18, 6, 13); Lines(accent, 3, 18, 8, 13); Lines(goldPen, 5, 18, 10, 13); Lines(accent, 15, 2, 17, 4); break;
                case "Film":
                    Lines(pen, 3, 7, 17, 7, 17, 18, 3, 18, 3, 7); Lines(pen, 2, 3, 18, 3, 16, 7, 4, 7, 2, 3);
                    for (int filmX = 4; filmX < 16; filmX += 4) Lines(accent, filmX, 3, filmX + 1, 6);
                    g.FillPolygon(green, new[] { new Point(8, 10), new Point(8, 15), new Point(14, 12) });
                    Lines(lilac, 5, 10, 5, 14); Lines(lilac, 5, 14, 7, 14); break;
                case "Glow":
                    g.FillEllipse(faint, 1, 1, 18, 18); g.FillEllipse(soft, 4, 4, 12, 12); g.FillEllipse(warm, 7, 7, 6, 6);
                    Star(10, 10); g.FillEllipse(gold, 9, 9, 2, 2);
                    Lines(goldPen, 10, 0, 10, 2); Lines(goldPen, 0, 10, 2, 10); Lines(goldPen, 18, 10, 20, 10); Lines(goldPen, 10, 18, 10, 20);
                    Lines(lilac, 3, 3, 5, 5); Lines(lilac, 15, 15, 17, 17); break;
                case "Level Horizon / Plumb Bob":
                    g.DrawRectangle(pen, 1, 4, 11, 6); g.FillRectangle(faint, 3, 6, 7, 2); g.DrawEllipse(accent, 5, 5, 4, 4); g.FillEllipse(green, 6, 6, 2, 2);
                    Lines(lilac, 17, 2, 17, 11); Lines(pen, 14, 2, 20, 2);
                    g.FillPolygon(gold, new[] { new Point(17, 11), new Point(14, 17), new Point(20, 17) }); Lines(pen, 14, 17, 20, 17, 17, 11); break;
                case "Meme Maker":
                    Frame(2, 2, 16, 16); g.FillRectangle(gold, 4, 4, 12, 3); g.FillRectangle(purple, 3, 13, 14, 3);
                    Lines(pen, 5, 5, 15, 5); Lines(lilac, 5, 15, 15, 15);
                    g.FillEllipse(green, 7, 8, 2, 2); g.FillEllipse(green, 12, 8, 2, 2); g.DrawArc(pen, 7, 9, 7, 5, 0, 180); break;
                case "Red Eye Removal":
                    g.DrawBezier(pen, 1, 10, 5, 4, 15, 4, 19, 10); g.DrawBezier(pen, 1, 10, 5, 16, 15, 16, 19, 10); g.DrawEllipse(pen, 6, 6, 8, 8);
                    using (var redEye = new SolidBrush(Color.FromArgb(230, 244, 129, 137))) g.FillEllipse(redEye, 8, 8, 4, 4);
                    Lines(accent, 3, 3, 5, 5, 3, 7); Lines(accent, 17, 3, 15, 5, 17, 7); Lines(goldPen, 13, 14, 15, 16, 19, 11); break;
                case "Remove Dust":
                    Frame(2, 2, 12, 12);
                    g.FillEllipse(gold, 4, 5, 2, 2); g.FillEllipse(purple, 9, 4, 2, 2); g.FillEllipse(green, 6, 9, 2, 2); g.FillEllipse(gold, 10, 11, 1, 1);
                    g.FillPolygon(warm, new[] { new Point(7, 10), new Point(13, 16), new Point(17, 12), new Point(11, 6) });
                    Lines(pen, 7, 10, 13, 16, 17, 12, 11, 6, 7, 10); Lines(accent, 8, 11, 12, 15);
                    Lines(lilac, 14, 3, 18, 3, 18, 7); Lines(accent, 15, 16, 17, 18, 19, 15); break;
                case "Seam Carving - Horizontal":
                    Frame(2, 3, 16, 14); Lines(dash, 6, 3, 6, 17); Lines(dash, 14, 3, 14, 17);
                    g.DrawCurve(accent, new[] { new Point(2, 8), new Point(5, 6), new Point(8, 10), new Point(11, 8), new Point(14, 10), new Point(18, 8) });
                    Lines(accent, 2, 8, 4, 6); Lines(accent, 2, 8, 4, 10); Lines(accent, 18, 8, 16, 6); Lines(accent, 18, 8, 16, 10);
                    g.FillEllipse(green, 9, 7, 2, 2); break;
                case "Seam Carving - Vertical":
                    Frame(2, 3, 16, 14); Lines(dash, 3, 6, 17, 6); Lines(dash, 3, 14, 17, 14);
                    g.DrawCurve(goldPen, new[] { new Point(8, 2), new Point(6, 5), new Point(10, 8), new Point(8, 11), new Point(10, 14), new Point(8, 18) });
                    Lines(goldPen, 8, 2, 6, 4); Lines(goldPen, 8, 2, 10, 4); Lines(goldPen, 8, 18, 6, 16); Lines(goldPen, 8, 18, 10, 16);
                    g.FillEllipse(purple, 7, 9, 2, 2); break;
                case "Sharpen Landscape":
                    Lines(pen, 1, 14, 5, 7, 9, 12, 13, 4, 19, 14);
                    Lines(accent, 5, 7, 7, 9, 9, 7); Lines(accent, 9, 12, 11, 9, 13, 4); g.FillEllipse(gold, 15, 2, 3, 3);
                    Lines(lilac, 1, 17, 6, 15, 11, 17, 19, 15); Lines(lilac, 4, 19, 9, 18, 14, 19);
                    Lines(goldPen, 13, 1, 16, 3); Lines(goldPen, 18, 5, 19, 4); break;
                case "Soften Portrait":
                    g.FillEllipse(faint, 2, 2, 16, 16); g.FillEllipse(soft, 4, 4, 12, 12);
                    g.DrawEllipse(dash, 6, 2, 9, 10); g.DrawEllipse(pen, 7, 3, 7, 8);
                    g.DrawClosedCurve(pen, new[] { new Point(2, 18), new Point(3, 14), new Point(7, 12), new Point(10, 12), new Point(14, 12), new Point(18, 15), new Point(19, 18) }, .35f, FillMode.Alternate);
                    Lines(lilac, 8, 6, 9, 6); Lines(lilac, 12, 6, 13, 6); g.DrawArc(accent, 9, 7, 4, 3, 0, 180); break;
                case "Straighten":
                    g.DrawRectangle(dash, 1, 8, 18, 4);
                    g.TranslateTransform(10, 10); g.RotateTransform(-12); g.TranslateTransform(-10, -10);
                    Frame(4, 3, 12, 14); Lines(pen, 6, 13, 8, 9, 11, 11, 14, 7); g.ResetTransform();
                    g.DrawBezier(accent, 15, 2, 19, 6, 18, 11, 14, 13); Lines(accent, 14, 13, 14, 9); Lines(accent, 14, 13, 18, 12); break;
                case "Random Effect":
                    g.DrawRectangle(pen, 2, 3, 11, 14);
                    g.FillEllipse(green, 4, 5, 2, 2); g.FillEllipse(purple, 9, 5, 2, 2); g.FillEllipse(gold, 6, 9, 2, 2);
                    g.FillEllipse(green, 4, 13, 2, 2); g.FillEllipse(purple, 9, 13, 2, 2); Star(15, 8);
                    Lines(goldPen, 13, 16, 18, 16, 16, 14); Lines(goldPen, 18, 16, 16, 18); break;
                default:
                    if (!DrawAdditional(name, g, pen, accent, lilac, goldPen))
                    {
                        Lines(pen, 3, 15, 7, 15, 7, 5, 13, 5, 13, 10, 17, 10);
                        g.FillEllipse(gold, 15, 8, 4, 4);
                    }
                    break;
            }
        }
    }
}

