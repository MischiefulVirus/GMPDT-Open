using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;

namespace PaintClone
{
    internal sealed record TextLayerData(string Content, float X, float Y, string Family, float Size,
        int Style, int Alignment, int Color, bool Antialias, float OutlineWidth, int OutlineColor,
        float LetterSpacing, float LineSpacing, bool Vertical)
    {
        // Older editable layers omit this flag and keep the original left-to-right columns.
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool RightToLeftColumns { get; init; }

        internal float ColumnX(int index, float advance) => X + (RightToLeftColumns ? -index : index) * advance;
        internal float ColumnsLeft(int count, float advance) => RightToLeftColumns ? ColumnX(count - 1, advance) : X;

        internal Font OpenFont()
        {
            float size = Math.Clamp(float.IsFinite(Size) ? Size : 24, 1, 500);
            string name = string.IsNullOrWhiteSpace(Family) ? "Arial" : Family;
            try { return new Font(name, size, (FontStyle)(Style & 15), GraphicsUnit.Point); }
            catch (ArgumentException) { return new Font(name, size, FontStyle.Regular, GraphicsUnit.Point); }
        }

        internal RectangleF Draw(Graphics graphics, bool render = true)
        {
            using var font = OpenFont();
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            var state = graphics.Save();
            graphics.TextRenderingHint = Antialias ? TextRenderingHint.AntiAliasGridFit : TextRenderingHint.SingleBitPerPixelGridFit;
            graphics.SmoothingMode = Antialias ? SmoothingMode.AntiAlias : SmoothingMode.None;
            try
            {
                using var ink = new SolidBrush(System.Drawing.Color.FromArgb(Color));
                using var outline = OutlineWidth > 0 ? new Pen(System.Drawing.Color.FromArgb(OutlineColor), OutlineWidth * 2)
                    { LineJoin = LineJoin.Round } : null;
                string[] lines = (Content ?? "").Replace("\r", "").Split('\n');
                float step = Math.Max(1, font.GetHeight(graphics) + LineSpacing);
                float width = 0, height = font.GetHeight(graphics);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (Vertical)
                    {
                        float x = ColumnX(i, step), y = Y;
                        foreach (string element in Elements(lines[i]))
                        {
                            DrawRun(element, x, y);
                            y += Math.Max(1, font.GetHeight(graphics) + LetterSpacing);
                        }
                        width = Math.Max(width, (i + 1) * step);
                        height = Math.Max(height, y - Y);
                        continue;
                    }

                    bool hasSpacing = Math.Abs(LetterSpacing) > .0001;
                    string[] elements = hasSpacing ? Elements(lines[i]).ToArray() : null;
                    float Measure(string value) => graphics.MeasureString(value, font, PointF.Empty, format).Width;
                    float measured = hasSpacing
                        ? elements.Sum(s => Math.Max(0, Measure(s) + LetterSpacing))
                        : Measure(lines[i]);
                    float lineX = X - (Alignment == 1 ? measured / 2 : Alignment == 2 ? measured : 0);
                    if (hasSpacing)
                    {
                        foreach (string element in elements)
                        {
                            DrawRun(element, lineX, Y + i * step);
                            lineX += Math.Max(0, Measure(element) + LetterSpacing);
                        }
                    }
                    else DrawRun(lines[i], lineX, Y + i * step);
                    width = Math.Max(width, measured);
                    height = Math.Max(height, (i + 1) * step);
                }
                float left = Vertical ? ColumnsLeft(lines.Length, step) : X - (Alignment == 1 ? width / 2 : Alignment == 2 ? width : 0);
                return new RectangleF(left, Y, Math.Max(width, 12), Math.Max(height, 14));

                void DrawRun(string value, float x, float y)
                {
                    if (!render || value.Length == 0) return;
                    if (outline == null)
                    {
                        graphics.DrawString(value, font, ink, new PointF(x, y), format);
                        return;
                    }
                    using var path = new GraphicsPath();
                    path.AddString(value, font.FontFamily, (int)font.Style, font.SizeInPoints * graphics.DpiY / 72f,
                        new PointF(x, y), format);
                    if (path.PointCount == 0) return;
                    graphics.DrawPath(outline, path);
                    graphics.FillPath(ink, path);
                }
            }
            finally { graphics.Restore(state); }
        }

        private static System.Collections.Generic.IEnumerable<string> Elements(string line)
        {
            var parts = StringInfo.GetTextElementEnumerator(line);
            while (parts.MoveNext()) yield return parts.GetTextElement();
        }
    }
}
