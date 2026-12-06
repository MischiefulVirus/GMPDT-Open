using System;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;

namespace PaintClone
{
    public static partial class Fx
    {
        private static Effect DenpaGlyphMosaic() => new()
        {
            Name = "Glyph Mosaic", Cat = "Denpa",
            DrawsOnEmptyLayer = true,
            Description = "Rebuilds the image from glyphs selected by local tone. Procedural terminal draws a seeded glyph field on transparency.",
            Ps = new[]
            {
                DenpaChoice("Alphabet", 0, "Lain-inspired Terminal", "Japanese", "Latin", "Cyrillic", "Binary", "Geometry", "Braille"),
                P("Cell size", 4, 80, 12),
                DenpaChoice("Color mode", 0, "Monochrome", "Sampled color", "Terminal green", "Transparent ink", "Procedural terminal"),
                DenpaChoice("Polarity", 0, "Light ink", "Dark ink"),
                P("Contrast %", 25, 250, 120), P("Glyph variation %", 0, 100, 15), P("Seed", 1, 99999, 42)
            },
            Run = RenderGlyphMosaic
        };

        private static int[] RenderGlyphMosaic(int[] source, int width, int height, double[] p)
        {
            string alphabet = (int)p[0] switch
            {
                1 => "。・イノシツハナカマネミホサヲ黒線網闇",
                2 => ".,:;!ilIrxoOazmwMW#@",
                3 => ".,:;гтслъчяюджфыЖЩЮШ",
                4 => ".:|01",
                5 => "·∙○□△◇+×⊕⊗◈▦◉■",
                6 => "⠁⠂⠉⠒⠓⠛⠪⠕⠟⠾⠿⣿",
                _ => "·.:|/01[]<>+×▒▓網線#@"
            };
            const int aw = 24, ah = 30;
            using var bitmap = Px.Make(aw, ah);
            using var g = Graphics.FromImage(bitmap);
            using var font = new Font((int)p[0] == 1 ? "Yu Gothic" : "Consolas", 22, FontStyle.Regular, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap };
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var atlas = alphabet.Prepend(' ').Select(symbol =>
            {
                g.Clear(Color.Black);
                g.DrawString(symbol.ToString(), font, Brushes.White, new RectangleF(0, 0, aw, ah), format);
                var mask = Array.ConvertAll(Px.Get(bitmap), pixel => (byte)R(pixel));
                return (Mask: mask, Density: mask.Sum(value => (int)value));
            }).OrderBy(glyph => glyph.Density).ToArray();

            int[] result = new int[source.Length];
            int cell = (int)p[1], style = (int)p[2], seed = (int)p[6], rows = (height + cell - 1) / cell;
            bool darkInk = p[3] != 0;
            double contrast = p[4] / 100, variation = p[5] / 100;
            bool procedural = style == 4;
            RenderRows(width * cell, rows, (lo, hi) =>
            {
                for (int row = lo; row < hi; row++)
                {
                    CheckRenderCancellation();
                    int y = row * cell, bottom = Math.Min(height, y + cell);
                    for (int x = 0; x < width; x += cell)
                    {
                        int right = Math.Min(width, x + cell);
                        long red = 0, green = 0, blue = 0, alpha = 0;
                        for (int sy = y; !procedural && sy < bottom; sy++)
                            for (int sx = x; sx < right; sx++)
                            {
                                int pixel = source[sy * width + sx], a = A(pixel);
                                red += R(pixel) * a; green += G(pixel) * a; blue += B(pixel) * a; alpha += a;
                            }
                        if (alpha == 0 && !procedural) continue;
                        int sample = alpha == 0 ? 0 : Pk(255, red / (double)alpha, green / (double)alpha, blue / (double)alpha);
                        double tone = procedural ? DenpaNoise(x / (double)cell * .23, row * .28, seed + 83)
                            : DenpaLuma(sample);
                        tone = DenpaClamp01((tone - .5) * contrast + .5);
                        if (darkInk && !procedural) tone = 1 - tone;
                        double target = DenpaClamp01(tone + (DenpaHash01(x / cell, row, seed) - .5) * variation * .35)
                            * atlas[^1].Density;
                        int index = 0;
                        while (index + 1 < atlas.Length &&
                            Math.Abs(atlas[index + 1].Density - target) <= Math.Abs(atlas[index].Density - target)) index++;
                        byte[] glyph = atlas[index].Mask;
                        int paper = darkInk ? unchecked((int)0xFFF2F1E9) : unchecked((int)0xFF0D1014);
                        int ink = style switch
                        {
                            1 => Pk(255, 48 + .81 * R(sample), 48 + .81 * G(sample), 48 + .81 * B(sample)),
                            2 or 4 => darkInk ? unchecked((int)0xFF164331) : unchecked((int)0xFF7DFFA3),
                            _ => darkInk ? unchecked((int)0xFF17181C) : unchecked((int)0xFFF3F1E9)
                        };
                        for (int sy = y; sy < bottom; sy++)
                            for (int sx = x; sx < right; sx++)
                            {
                                int i = sy * width + sx, a = procedural ? 255 : A(source[i]);
                                if (a == 0) continue;
                                int opacity = glyph[(sy - y) * ah / cell * aw + (sx - x) * aw / cell];
                                result[i] = style is 3 or 4 ? DenpaInk(ink, a * opacity / 65025d)
                                    : (Px.Lerp(paper, ink, opacity) & 0xFFFFFF) | (a << 24);
                            }
                    }
                }
            });
            return result;
        }
    }
}
