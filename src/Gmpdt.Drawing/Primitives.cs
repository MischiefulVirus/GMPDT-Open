// SPDX-License-Identifier: GPL-3.0-or-later
// Cross-platform GDI+ compatibility surface for GMPDT. Types mirror the subset of
// System.Drawing.* used by the editor; rendering is implemented on SkiaSharp.
using System;
using SkiaSharp;

namespace System.Drawing
{
    public enum GraphicsUnit
    {
        World = 0,
        Display = 1,
        Pixel = 2,
        Point = 3,
        Inch = 4,
        Document = 5,
        Millimeter = 6,
    }

    public enum RotateFlipType
    {
        RotateNoneFlipNone = 0,
        Rotate90FlipNone = 1,
        Rotate180FlipNone = 2,
        Rotate270FlipNone = 3,
        RotateNoneFlipX = 4,
        Rotate90FlipX = 5,
        Rotate180FlipX = 6,
        Rotate270FlipX = 7,
        RotateNoneFlipY = 6,
        Rotate90FlipY = 7,
        Rotate180FlipY = 4,
        Rotate270FlipY = 5,
        RotateNoneFlipXY = 2,
        Rotate90FlipXY = 3,
        Rotate180FlipXY = 0,
        Rotate270FlipXY = 1,
    }

    public enum StringAlignment
    {
        Near = 0,
        Center = 1,
        Far = 2,
    }

    public enum StringTrimming
    {
        None = 0,
        Character = 1,
        Word = 2,
        EllipsisCharacter = 3,
        EllipsisWord = 4,
        EllipsisPath = 5,
    }

    [Flags]
    public enum StringFormatFlags
    {
        DirectionRightToLeft = 0x0001,
        DirectionVertical = 0x0002,
        FitBlackBox = 0x0004,
        DisplayFormatControl = 0x0020,
        NoFontFallback = 0x0400,
        MeasureTrailingSpaces = 0x0800,
        NoWrap = 0x1000,
        LineLimit = 0x2000,
        NoClip = 0x4000,
    }

    [Flags]
    public enum FontStyle
    {
        Regular = 0,
        Bold = 1,
        Italic = 2,
        Underline = 4,
        Strikeout = 8,
    }
}

namespace System.Drawing.Imaging
{
    /// <summary>32-bit ARGB pixel layouts. Only Format32bppArgb is used by GMPDT.</summary>
    public enum PixelFormat
    {
        Format32bppArgb = 0x00026200,
        Format32bppPArgb = 0x000E200B,
        Format32bppRgb = 0x00022009,
        Format24bppRgb = 0x00021808,
        Undefined = 0,
    }

    public sealed class ImageFormat
    {
        public static readonly ImageFormat MemoryBmp = new ImageFormat(new Guid("b96b3caa-0728-11d3-9d7b-0000f81ef32e"), "MemoryBMP");
        public static readonly ImageFormat Bmp = new ImageFormat(new Guid("b96b3cab-0728-11d3-9d7b-0000f81ef32e"), "BMP");
        public static readonly ImageFormat Emf = new ImageFormat(new Guid("b96b3cac-0728-11d3-9d7b-0000f81ef32e"), "EMF");
        public static readonly ImageFormat Wmf = new ImageFormat(new Guid("b96b3cad-0728-11d3-9d7b-0000f81ef32e"), "WMF");
        public static readonly ImageFormat Jpeg = new ImageFormat(new Guid("b96b3cae-0728-11d3-9d7b-0000f81ef32e"), "JPEG");
        public static readonly ImageFormat Png = new ImageFormat(new Guid("b96b3caf-0728-11d3-9d7b-0000f81ef32e"), "PNG");
        public static readonly ImageFormat Gif = new ImageFormat(new Guid("b96b3cb0-0728-11d3-9d7b-0000f81ef32e"), "GIF");
        public static readonly ImageFormat Tiff = new ImageFormat(new Guid("b96b3cb1-0728-11d3-9d7b-0000f81ef32e"), "TIFF");
        public static readonly ImageFormat Exif = new ImageFormat(new Guid("b96b3cb2-0728-11d3-9d7b-0000f81ef32e"), "EXIF");
        public static readonly ImageFormat Icon = new ImageFormat(new Guid("b96b3cb5-0728-11d3-9d7b-0000f81ef32e"), "Icon");

        internal ImageFormat(Guid guid, string name) { Guid = guid; Name = name; }
        public Guid Guid { get; }
        internal string Name { get; }
        public override string ToString() => Name;
        public override bool Equals(object obj) => obj is ImageFormat other && other.Guid == Guid;
        public override int GetHashCode() => Guid.GetHashCode();
    }

    public sealed class ColorPalette
    {
        internal ColorPalette(int count)
        {
            Entries = new Color[count];
            for (int i = 0; i < count; i++)
            {
                byte v = (byte)i;
                Entries[i] = Color.FromArgb(255, v, v, v);
            }
        }

        public Color[] Entries { get; internal set; }
        public int Flags { get; internal set; }
    }

    public enum ColorMatrixFlags
    {
        Default = 0,
        SkipAlpha = 1,
        AltGrayscale = 2,
    }

    public enum ColorAdjustType
    {
        Default = 0,
        Bitmap = 1,
        Brush = 2,
        Pen = 3,
        Text = 4,
        Count = 5,
        Any = 6,
    }

    /// <summary>GDI+ 5x5 colour matrix laid out exactly like the Windows type.</summary>
    public sealed class ColorMatrix
    {
        public float Matrix00 = 1, Matrix01 = 0, Matrix02 = 0, Matrix03 = 0, Matrix04 = 0;
        public float Matrix10 = 0, Matrix11 = 1, Matrix12 = 0, Matrix13 = 0, Matrix14 = 0;
        public float Matrix20 = 0, Matrix21 = 0, Matrix22 = 1, Matrix23 = 0, Matrix24 = 0;
        public float Matrix30 = 0, Matrix31 = 0, Matrix32 = 0, Matrix33 = 1, Matrix34 = 0;
        public float Matrix40 = 0, Matrix41 = 0, Matrix42 = 0, Matrix43 = 0, Matrix44 = 1;

        public ColorMatrix() { }

        public float this[int row, int column]
        {
            get => ToArray()[row * 5 + column];
            set
            {
                switch (row * 5 + column)
                {
                    case 0: Matrix00 = value; break; case 1: Matrix01 = value; break;
                    case 2: Matrix02 = value; break; case 3: Matrix03 = value; break;
                    case 4: Matrix04 = value; break; case 5: Matrix10 = value; break;
                    case 6: Matrix11 = value; break; case 7: Matrix12 = value; break;
                    case 8: Matrix13 = value; break; case 9: Matrix14 = value; break;
                    case 10: Matrix20 = value; break; case 11: Matrix21 = value; break;
                    case 12: Matrix22 = value; break; case 13: Matrix23 = value; break;
                    case 14: Matrix24 = value; break; case 15: Matrix30 = value; break;
                    case 16: Matrix31 = value; break; case 17: Matrix32 = value; break;
                    case 18: Matrix33 = value; break; case 19: Matrix34 = value; break;
                    case 20: Matrix40 = value; break; case 21: Matrix41 = value; break;
                    case 22: Matrix42 = value; break; case 23: Matrix43 = value; break;
                    default: Matrix44 = value; break;
                }
            }
        }

        public float[][] Matrix => new[]
        {
            new[] { Matrix00, Matrix01, Matrix02, Matrix03, Matrix04 },
            new[] { Matrix10, Matrix11, Matrix12, Matrix13, Matrix14 },
            new[] { Matrix20, Matrix21, Matrix22, Matrix23, Matrix24 },
            new[] { Matrix30, Matrix31, Matrix32, Matrix33, Matrix34 },
            new[] { Matrix40, Matrix41, Matrix42, Matrix43, Matrix44 },
        };

        internal float[] ToArray() => new[]
        {
            Matrix00, Matrix01, Matrix02, Matrix03, Matrix04,
            Matrix10, Matrix11, Matrix12, Matrix13, Matrix14,
            Matrix20, Matrix21, Matrix22, Matrix23, Matrix24,
            Matrix30, Matrix31, Matrix32, Matrix33, Matrix34,
            Matrix40, Matrix41, Matrix42, Matrix43, Matrix44,
        };

        internal bool IsIdentity()
        {
            return Matrix00 == 1 && Matrix01 == 0 && Matrix02 == 0 && Matrix03 == 0 && Matrix04 == 0 &&
                   Matrix10 == 0 && Matrix11 == 1 && Matrix12 == 0 && Matrix13 == 0 && Matrix14 == 0 &&
                   Matrix20 == 0 && Matrix21 == 0 && Matrix22 == 1 && Matrix23 == 0 && Matrix24 == 0 &&
                   Matrix30 == 0 && Matrix31 == 0 && Matrix32 == 0 && Matrix33 == 1 && Matrix34 == 0 &&
                   Matrix40 == 0 && Matrix41 == 0 && Matrix42 == 0 && Matrix43 == 0 && Matrix44 == 1;
        }

        /// <summary>Builds the 4x5 RGBA matrix SkiaSharp expects. Skia translation is 0..1.</summary>
        internal SKColorFilter ToColorFilter()
        {
            // GDI+ rows are R, G, B, A; the fifth column is a 0..255 bias. Skia wants RGBA rows
            // with a 0..1 bias, so the bias is scaled down and the GDI+ grey row is dropped.
            var m = new float[]
            {
                Matrix00, Matrix01, Matrix02, Matrix03, Matrix04 / 255f,
                Matrix10, Matrix11, Matrix12, Matrix13, Matrix14 / 255f,
                Matrix20, Matrix21, Matrix22, Matrix23, Matrix24 / 255f,
                Matrix30, Matrix31, Matrix32, Matrix33, Matrix34 / 255f,
            };
            return SKColorFilter.CreateColorMatrix(m);
        }
    }

    public sealed class ImageAttributes : IDisposable
    {
        internal ColorMatrix ColorMatrix;
        internal Drawing2D.WrapMode? WrapMode;

        public void SetColorMatrix(ColorMatrix matrix) => ColorMatrix = matrix;
        public void SetColorMatrix(ColorMatrix matrix, ColorMatrixFlags flags, ColorAdjustType type) => ColorMatrix = matrix;
        public void SetWrapMode(Drawing2D.WrapMode mode) => WrapMode = mode;
        public void SetWrapMode(Drawing2D.WrapMode mode, Color color) => WrapMode = mode;
        public void SetWrapMode(Drawing2D.WrapMode mode, Color color, bool clamp) => WrapMode = mode;
        public void Clear() { ColorMatrix = null; WrapMode = null; }
        public void Dispose() { }
    }

    public sealed class Encoder
    {
        public static readonly Encoder ColorDepth = new Encoder(new Guid("66087055-ad66-4c7c-9a18-38a2310b8337"));
        public static readonly Encoder Compression = new Encoder(new Guid("e09d739d-ccd4-44ee-8eba-3fbf8be4fc58"));
        public static readonly Encoder LuminanceTable = new Encoder(new Guid("edb33bce-0266-4a77-b904-27216099e717"));
        public static readonly Encoder Quality = new Encoder(new Guid("1d5be4b5-fa4a-452d-9cdd-5db35105e7eb"));
        public static readonly Encoder RenderMethod = new Encoder(new Guid("6d42c53a-229a-4825-8bb7-5c99e2b9a8b8"));
        public static readonly Encoder ScanMethod = new Encoder(new Guid("3a4e2661-3109-4e56-8536-42c570e3ba24"));
        public static readonly Encoder Transformation = new Encoder(new Guid("8d0eb2d1-a58e-4ea8-aa14-108074b7b6f9"));
        public static readonly Encoder Version = new Encoder(new Guid("24d18c76-814a-41a4-bf53-1c219cccf797"));

        internal Encoder(Guid guid) { Guid = guid; }
        public Guid Guid { get; }
    }

    public sealed class EncoderParameter
    {
        public EncoderParameter(Encoder encoder, long value) { Encoder = encoder; Values = new[] { value }; }
        public EncoderParameter(Encoder encoder, long value1, long value2) { Encoder = encoder; Values = new[] { value1, value2 }; }
        public EncoderParameter(Encoder encoder, int value) { Encoder = encoder; Values = new[] { (long)value }; }
        internal Encoder Encoder;
        internal long[] Values;
        internal long Value => Values != null && Values.Length > 0 ? Values[0] : 0;
    }

    public sealed class EncoderParameters : IDisposable
    {
        public EncoderParameters() : this(1) { }
        public EncoderParameters(int count) { Param = new EncoderParameter[count]; }
        public EncoderParameter[] Param { get; set; }
        public void Dispose() { }
    }

    public sealed class ImageCodecInfo
    {
        internal ImageCodecInfo(ImageFormat format, string mime, string extension, string name)
        {
            FormatID = format.Guid;
            MimeType = mime;
            FilenameExtension = extension;
            CodecName = name;
        }

        public Guid FormatID { get; }
        public string MimeType { get; }
        public string FilenameExtension { get; }
        public string CodecName { get; }
        public Guid Clsid { get; } = Guid.Empty;

        private static readonly ImageCodecInfo[] Encoders =
        {
            new ImageCodecInfo(ImageFormat.Bmp, "image/bmp", "*.Bmp", "BMP"),
            new ImageCodecInfo(ImageFormat.Jpeg, "image/jpeg", "*.Jpg", "JPEG"),
            new ImageCodecInfo(ImageFormat.Gif, "image/gif", "*.Gif", "GIF"),
            new ImageCodecInfo(ImageFormat.Tiff, "image/tiff", "*.Tif", "TIFF"),
            new ImageCodecInfo(ImageFormat.Png, "image/png", "*.Png", "PNG"),
        };

        public static ImageCodecInfo[] GetImageEncoders() => (ImageCodecInfo[])Encoders.Clone();
        public static ImageCodecInfo[] GetImageDecoders() => (ImageCodecInfo[])Encoders.Clone();
    }
}
