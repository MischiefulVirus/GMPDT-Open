// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using SkiaSharp;

namespace System.Drawing.Text
{
    public enum TextRenderingHint
    {
        SystemDefault = 0,
        SingleBitPerPixelGridFit = 1,
        SingleBitPerPixel = 2,
        AntiAliasGridFit = 3,
        AntiAlias = 4,
        ClearTypeGridFit = 5,
    }

    public sealed class InstalledFontCollection : IDisposable
    {
        public FontFamily[] Families
        {
            get
            {
                var families = System.Linq.Enumerable.ToArray(SKFontManager.Default.FontFamilies);
                var result = new FontFamily[families.Length];
                for (int i = 0; i < families.Length; i++) result[i] = new FontFamily(families[i]);
                return result;
            }
        }

        public void Dispose() { }
    }
}

namespace System.Drawing
{
    public sealed class FontFamily : IDisposable
    {
        internal readonly string FamilyName;

        public FontFamily(string name) { FamilyName = name; }
        public static FontFamily GenericSansSerif { get; } = new FontFamily("sans-serif");
        public static FontFamily GenericSerif { get; } = new FontFamily("serif");
        public static FontFamily GenericMonospace { get; } = new FontFamily("monospace");

        public string Name => FamilyName;
        public string GetName(int language) => FamilyName;
        public bool IsStyleAvailable(FontStyle style) => true;
        public void Dispose() { }
        public override string ToString() => FamilyName;
    }

    public sealed class Font : IDisposable, ICloneable
    {
        private static readonly ConcurrentDictionary<string, SKTypeface> Typefaces = new();

        public Font(string familyName, float emSize)
            : this(familyName, emSize, FontStyle.Regular, GraphicsUnit.Point) { }

        public Font(string familyName, float emSize, FontStyle style)
            : this(familyName, emSize, style, GraphicsUnit.Point) { }

        public Font(string familyName, float emSize, GraphicsUnit unit)
            : this(familyName, emSize, FontStyle.Regular, unit) { }

        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit)
        {
            Name = familyName; Size = emSize; Style = style; Unit = unit;
            FontFamily = new FontFamily(familyName);
        }

        public Font(Font prototype, FontStyle newStyle)
            : this(prototype.Name, prototype.Size, newStyle, prototype.Unit) { }

        public Font(Font prototype, float emSize)
            : this(prototype.Name, emSize, prototype.Style, prototype.Unit) { }

        public string Name { get; }
        public float Size { get; }
        public FontStyle Style { get; }
        public GraphicsUnit Unit { get; set; }
        public FontFamily FontFamily { get; set; }
        public bool Bold => (Style & FontStyle.Bold) != 0;
        public bool Italic => (Style & FontStyle.Italic) != 0;
        public bool Underline => (Style & FontStyle.Underline) != 0;
        public bool Strikeout => (Style & FontStyle.Strikeout) != 0;

        internal float PixelSize => Unit switch
        {
            GraphicsUnit.Point => Size * 96f / 72f,
            GraphicsUnit.Inch => Size * 96f,
            GraphicsUnit.Millimeter => Size * 96f / 25.4f,
            GraphicsUnit.Document => Size * 96f / 300f,
            _ => Size,
        };

        public float Height => (float)Math.Ceiling(-GetMetrics().Ascent + GetMetrics().Descent);

        public float GetHeight() => (float)Math.Ceiling(GetMetrics().Descent - GetMetrics().Ascent + GetMetrics().Leading);
        public float GetHeight(Graphics graphics) => GetHeight();
        public float GetHeight(float dpiY) => PixelSize;
        public float SizeInPoints => Unit switch
        {
            GraphicsUnit.Point => Size,
            GraphicsUnit.Pixel => Size * 72f / 96f,
            GraphicsUnit.Inch => Size * 72f,
            GraphicsUnit.Millimeter => Size * 72f / 25.4f,
            _ => Size * 72f / 96f,
        };

        public FontStyle GetStyle() => Style;

        internal SKFontMetrics GetMetrics()
        {
            using var paint = new SKPaint { Typeface = GetTypeface(), TextSize = PixelSize };
            return paint.FontMetrics;
        }

        internal SKTypeface GetTypeface()
        {
            string key = Name + "|" + (int)Style;
            return Typefaces.GetOrAdd(key, _ =>
            {
                var fontStyle = new SKFontStyle(
                    (Style & FontStyle.Bold) != 0 ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                    SKFontStyleWidth.Normal,
                    (Style & FontStyle.Italic) != 0 ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
                return SKTypeface.FromFamilyName(Name, fontStyle) ?? SKTypeface.Default;
            });
        }

        public object Clone() => new Font(Name, Size, Style, Unit);

        public void Dispose() { }
        public override string ToString() => $"{Name}, {Size}pt, {Style}";
    }

    public sealed class StringFormat : IDisposable, ICloneable
    {
        public StringFormat() { }
        public StringFormat(StringFormatFlags options) { FormatFlags = options; }
        public StringFormat(StringFormatFlags options, int language) { FormatFlags = options; }
        public StringFormat(StringFormat source)
        {
            if (source == null) return;
            FormatFlags = source.FormatFlags;
            Alignment = source.Alignment;
            LineAlignment = source.LineAlignment;
            Trimming = source.Trimming;
            DigitSubstitutionLanguage = source.DigitSubstitutionLanguage;
            DigitSubstitutionMethod = source.DigitSubstitutionMethod;
        }

        public static StringFormat GenericDefault => new StringFormat();
        public static StringFormat GenericTypographic => new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.None };

        public StringAlignment Alignment { get; set; } = StringAlignment.Near;
        public StringAlignment LineAlignment { get; set; } = StringAlignment.Near;
        public StringTrimming Trimming { get; set; } = StringTrimming.None;
        public StringFormatFlags FormatFlags { get; set; } = StringFormatFlags.NoWrap;
        public int DigitSubstitutionLanguage { get; set; }
        public StringDigitSubstitute DigitSubstitutionMethod { get; set; }

        public object Clone() => new StringFormat(FormatFlags)
        {
            Alignment = Alignment, LineAlignment = LineAlignment, Trimming = Trimming,
        };

        public void Dispose() { }
    }

    public enum StringDigitSubstitute
    {
        User = 0,
        None = 1,
        National = 2,
        Traditional = 3,
    }
}
