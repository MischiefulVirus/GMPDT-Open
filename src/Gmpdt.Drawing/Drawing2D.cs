// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using SkiaSharp;

namespace System.Drawing.Drawing2D
{
    public enum WrapMode
    {
        Tile = 0,
        TileFlipX = 1,
        TileFlipY = 2,
        TileFlipXY = 3,
        Clamp = 4,
    }

    public enum SmoothingMode
    {
        Default = 0,
        HighSpeed = 1,
        HighQuality = 2,
        None = 3,
        AntiAlias = 4,
        AntiAlias8x4 = 5,
        AntiAlias8x8 = 6,
    }

    public enum InterpolationMode
    {
        Default = 0,
        Low = 1,
        High = 2,
        Bilinear = 3,
        Bicubic = 4,
        NearestNeighbor = 5,
        HighQualityBilinear = 6,
        HighQualityBicubic = 7,
        Invalid = 8,
    }

    public enum CompositingMode
    {
        SourceOver = 0,
        SourceCopy = 1,
    }

    public enum CompositingQuality
    {
        Default = 0,
        HighSpeed = 1,
        HighQuality = 2,
        GammaCorrected = 3,
        AssumeLinear = 4,
        Invalid = 5,
    }

    public enum PixelOffsetMode
    {
        Default = 0,
        HighSpeed = 1,
        HighQuality = 2,
        None = 3,
        Half = 4,
        Invalid = 5,
    }

    public enum DashStyle
    {
        Solid = 0,
        Dash = 1,
        Dot = 2,
        DashDot = 3,
        DashDotDot = 4,
        Custom = 5,
    }

    public enum DashCap
    {
        Flat = 0,
        Round = 2,
        Triangle = 3,
    }

    public enum LineCap
    {
        Flat = 0,
        Square = 1,
        Round = 2,
        Triangle = 3,
        NoAnchor = 16,
        SquareAnchor = 17,
        RoundAnchor = 18,
        DiamondAnchor = 19,
        ArrowAnchor = 20,
        AnchorMask = 240,
        Custom = 255,
    }

    public enum LineJoin
    {
        Miter = 0,
        Bevel = 1,
        Round = 2,
        MiterClipped = 3,
    }

    public enum HatchStyle
    {
        Horizontal = 0, Vertical = 1, ForwardDiagonal = 2, BackwardDiagonal = 3, Cross = 4,
        DiagonalCross = 5, Percent05 = 6, Percent10 = 7, Percent20 = 8, Percent25 = 9,
        Percent30 = 10, Percent40 = 11, Percent50 = 12, Percent60 = 13, Percent70 = 14,
        Percent75 = 15, Percent80 = 16, Percent90 = 17, LightDownwardDiagonal = 18,
        LightUpwardDiagonal = 19, DarkDownwardDiagonal = 20, DarkUpwardDiagonal = 21,
        WideDownwardDiagonal = 22, WideUpwardDiagonal = 23, LightVertical = 24,
        LightHorizontal = 25, NarrowVertical = 26, NarrowHorizontal = 27, DarkVertical = 28,
        DarkHorizontal = 29, DashedDownwardDiagonal = 30, DashedUpwardDiagonal = 31,
        DashedHorizontal = 32, DashedVertical = 33, SmallConfetti = 34, LargeConfetti = 35,
        ZigZag = 36, Wave = 37, DiagonalBrick = 38, HorizontalBrick = 39, Weave = 40,
        Plaid = 41, Divot = 42, DottedGrid = 43, DottedDiamond = 44, Shingle = 45,
        Trellis = 46, Sphere = 47, SmallGrid = 48, SmallCheckerBoard = 49,
        LargeCheckerBoard = 50, OutlinedDiamond = 51, SolidDiamond = 52,
        LargeGrid = 4, Min = 0, Max = 4,
    }

    public enum MatrixOrder
    {
        Prepend = 0,
        Append = 1,
    }

    public enum FillMode
    {
        Alternate = 0,
        Winding = 1,
    }

    public enum PathPointType
    {
        Start = 0,
        Line = 1,
        Bezier = 3,
        Bezier3 = 3,
        PathTypeMask = 7,
        DashMode = 16,
        PathMarker = 32,
        CloseSubpath = 128,
    }

    /// <summary>GDI+ affine matrix using the row-vector convention (x' = x*M11 + y*M21 + DX).</summary>
    public sealed class Matrix : IDisposable
    {
        internal float M11 = 1, M12, M21, M22 = 1, DX, DY;

        public Matrix() { }

        public Matrix(float m11, float m12, float m21, float m22, float dx, float dy)
        {
            M11 = m11; M12 = m12; M21 = m21; M22 = m22; DX = dx; DY = dy;
        }

        public Matrix(Rectangle rect, PointF[] plgpts)
        {
            if (plgpts == null || plgpts.Length < 3) throw new ArgumentException("A polygon needs at least three points.");
            // Map the rectangle corners (TL, TR, BL) to the first three polygon points.
            var src = new[] { new PointF(rect.Left, rect.Top), new PointF(rect.Right, rect.Top), new PointF(rect.Left, rect.Bottom) };
            var m = TryAffine(src, plgpts, out var map) ? map : SKMatrix.CreateIdentity();
            SetFromSkia(m);
        }

        /// <summary>Computes the affine map sending three source points onto three destination points.</summary>
        internal static bool TryAffine(PointF[] src, PointF[] dst, out SKMatrix map)
        {
            map = SKMatrix.CreateIdentity();
            float u1x = src[1].X - src[0].X, u1y = src[1].Y - src[0].Y;
            float u2x = src[2].X - src[0].X, u2y = src[2].Y - src[0].Y;
            float det = u1x * u2y - u2x * u1y;
            if (Math.Abs(det) < 1e-9f) return false;
            float v1x = dst[1].X - dst[0].X, v1y = dst[1].Y - dst[0].Y;
            float v2x = dst[2].X - dst[0].X, v2y = dst[2].Y - dst[0].Y;
            float a = (v1x * u2y - v2x * u1y) / det;
            float b = (v2x * u1x - v1x * u2x) / det;
            float c = (v1y * u2y - v2y * u1y) / det;
            float d = (v2y * u1x - v1y * u2x) / det;
            float dx = dst[0].X - (a * src[0].X + b * src[0].Y);
            float dy = dst[0].Y - (c * src[0].X + d * src[0].Y);
            map = new SKMatrix(a, b, dx, c, d, dy, 0, 0, 1);
            return true;
        }

        public float[] Elements => new[] { M11, M12, M21, M22, DX, DY };
        public bool IsIdentity => M11 == 1 && M12 == 0 && M21 == 0 && M22 == 1 && DX == 0 && DY == 0;
        public bool IsInvertible => Math.Abs(M11 * M22 - M12 * M21) > 1e-9f;

        public void Dispose() { }

        public void Reset() { M11 = M22 = 1; M12 = M21 = DX = DY = 0; }

        public void Translate(float offsetX, float offsetY, MatrixOrder order = MatrixOrder.Prepend)
        {
            var t = new Matrix(1, 0, 0, 1, offsetX, offsetY);
            Multiply(t, order);
        }

        public void Scale(float scaleX, float scaleY, MatrixOrder order = MatrixOrder.Prepend)
        {
            Multiply(new Matrix(scaleX, 0, 0, scaleY, 0, 0), order);
        }

        public void Rotate(float angle, MatrixOrder order = MatrixOrder.Prepend)
        {
            double radians = angle * Math.PI / 180.0;
            float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
            Multiply(new Matrix(cos, sin, -sin, cos, 0, 0), order);
        }

        public void Multiply(Matrix matrix, MatrixOrder order = MatrixOrder.Prepend)
        {
            if (order == MatrixOrder.Append) Compose(this, matrix); else Compose(matrix, this);
        }

        private void Compose(Matrix a, Matrix b)
        {
            // Result = a * b under the row-vector convention.
            float m11 = a.M11 * b.M11 + a.M12 * b.M21;
            float m12 = a.M11 * b.M12 + a.M12 * b.M22;
            float m21 = a.M21 * b.M11 + a.M22 * b.M21;
            float m22 = a.M21 * b.M12 + a.M22 * b.M22;
            float dx = a.DX * b.M11 + a.DY * b.M21 + b.DX;
            float dy = a.DX * b.M12 + a.DY * b.M22 + b.DY;
            M11 = m11; M12 = m12; M21 = m21; M22 = m22; DX = dx; DY = dy;
        }

        public void Invert()
        {
            float det = M11 * M22 - M12 * M21;
            if (Math.Abs(det) < 1e-9f) throw new InvalidOperationException("The matrix is not invertible.");
            float m11 = M22 / det, m12 = -M12 / det, m21 = -M21 / det, m22 = M11 / det;
            float dx = (M21 * DY - M22 * DX) / det;
            float dy = (M12 * DX - M11 * DY) / det;
            M11 = m11; M12 = m12; M21 = m21; M22 = m22; DX = dx; DY = dy;
        }

        public PointF[] TransformPoints(PointF[] pts)
        {
            var result = new PointF[pts.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                float x = pts[i].X, y = pts[i].Y;
                result[i] = new PointF(x * M11 + y * M21 + DX, x * M12 + y * M22 + DY);
            }
            return result;
        }

        public object Clone() => new Matrix(M11, M12, M21, M22, DX, DY);

        internal SKMatrix ToSkia() => new SKMatrix
        {
            ScaleX = M11,
            SkewY = M12,
            SkewX = M21,
            ScaleY = M22,
            TransX = DX,
            TransY = DY,
            Persp0 = 0,
            Persp1 = 0,
            Persp2 = 1,
        };

        internal void SetFromSkia(SKMatrix m)
        {
            M11 = m.ScaleX; M12 = m.SkewY; M21 = m.SkewX; M22 = m.ScaleY; DX = m.TransX; DY = m.TransY;
        }

        internal void SetTo(Matrix other)
        {
            M11 = other.M11; M12 = other.M12; M21 = other.M21; M22 = other.M22; DX = other.DX; DY = other.DY;
        }
    }

    /// <summary>GraphicsPath backed by an SkiaSharp path. Figures are built like GDI+.</summary>
    public sealed class GraphicsPath : IDisposable
    {
        internal readonly SKPath Path = new SKPath();
        private SKPoint? current;
        private FillMode fillMode = FillMode.Alternate;

        public GraphicsPath() { }
        public GraphicsPath(FillMode fillMode) { FillMode = fillMode; }

        public FillMode FillMode
        {
            get => fillMode;
            set { fillMode = value; Path.FillType = value == FillMode.Winding ? SKPathFillType.Winding : SKPathFillType.EvenOdd; }
        }

        public int PointCount => Path.PointCount;
        public PointF[] PathPoints => throw new NotSupportedException("PathPoints enumeration is not provided by the native port.");

        public void StartFigure() { current = null; }
        public void CloseFigure() { Path.Close(); current = null; }
        public void CloseAllFigures() { Path.Close(); current = null; }
        public void Reset() { Path.Reset(); current = null; }

        public void AddLine(float x1, float y1, float x2, float y2)
        {
            if (current == null) Path.MoveTo(x1, y1);
            else if (current.Value.X != x1 || current.Value.Y != y1) Path.LineTo(x1, y1);
            Path.LineTo(x2, y2);
            current = new SKPoint(x2, y2);
        }

        public void AddLine(PointF p1, PointF p2) => AddLine(p1.X, p1.Y, p2.X, p2.Y);
        public void AddLines(PointF[] points)
        {
            for (int i = 0; i + 1 < points.Length; i += 1) AddLine(points[i], points[i + 1]);
        }

        public void AddRectangle(Rectangle rect) => AddRectangle(rect.X, rect.Y, rect.Width, rect.Height);
        public void AddRectangle(RectangleF rect) => AddRectangle(rect.X, rect.Y, rect.Width, rect.Height);

        public void AddRectangle(float x, float y, float w, float h)
        {
            Path.MoveTo(x, y);
            Path.LineTo(x + w, y);
            Path.LineTo(x + w, y + h);
            Path.LineTo(x, y + h);
            Path.Close();
            current = null;
        }

        public void AddEllipse(Rectangle rect) => AddEllipse(rect.X, rect.Y, rect.Width, rect.Height);
        public void AddEllipse(RectangleF rect) => AddEllipse(rect.X, rect.Y, rect.Width, rect.Height);

        public void AddEllipse(float x, float y, float w, float h)
        {
            Path.AddOval(new SKRect(x, y, x + w, y + h));
            current = null;
        }

        public void AddArc(Rectangle rect, float startAngle, float sweepAngle)
            => AddArc(rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void AddArc(RectangleF rect, float startAngle, float sweepAngle)
            => AddArc(rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle)
        {
            double radians = startAngle * Math.PI / 180.0;
            float cx = x + w / 2f, cy = y + h / 2f;
            float startX = cx + (w / 2f) * (float)Math.Cos(radians);
            float startY = cy + (h / 2f) * (float)Math.Sin(radians);
            if (current == null) Path.MoveTo(startX, startY);
            Path.ArcTo(new SKRect(x, y, x + w, y + h), startAngle, sweepAngle, false);
            double endRadians = (startAngle + sweepAngle) * Math.PI / 180.0;
            current = new SKPoint(cx + (w / 2f) * (float)Math.Cos(endRadians),
                cy + (h / 2f) * (float)Math.Sin(endRadians));
        }

        public void AddBezier(PointF p1, PointF p2, PointF p3, PointF p4)
            => AddBezier(p1.X, p1.Y, p2.X, p2.Y, p3.X, p3.Y, p4.X, p4.Y);

        public void AddBezier(float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4)
        {
            if (current == null) Path.MoveTo(x1, y1);
            Path.CubicTo(x2, y2, x3, y3, x4, y4);
            current = new SKPoint(x4, y4);
        }

        public void AddPolygon(PointF[] points)
        {
            if (points == null || points.Length < 2) return;
            Path.MoveTo(points[0].X, points[0].Y);
            for (int i = 1; i < points.Length; i++) Path.LineTo(points[i].X, points[i].Y);
            Path.Close();
            current = null;
        }

        public void AddPolygon(Point[] points)
        {
            if (points == null) return;
            var mapped = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++) mapped[i] = new PointF(points[i].X, points[i].Y);
            AddPolygon(mapped);
        }

        public void AddCurve(PointF[] points) => AddCurve(points, 0.5f);

        public void AddCurve(PointF[] points, float tension)
        {
            if (points == null || points.Length < 2) return;
            CatmullRom(points, tension, closed: false);
        }

        public void AddClosedCurve(PointF[] points) => AddCurve(points, 0.5f);

        public void AddClosedCurve(PointF[] points, float tension)
        {
            if (points == null || points.Length < 2) return;
            CatmullRom(points, tension, closed: true);
        }

        private void CatmullRom(PointF[] pts, float tension, bool closed)
        {
            Path.MoveTo(pts[0].X, pts[0].Y);
            int n = pts.Length;
            for (int i = 0; i < (closed ? n : n - 1); i++)
            {
                PointF p0 = pts[(i - 1 + n) % n], p1 = pts[i], p2 = pts[(i + 1) % n];
                PointF p3 = closed ? pts[(i + 2) % n] : pts[Math.Min(i + 2, n - 1)];
                if (!closed && i == 0) p0 = p1;
                if (!closed && i + 2 > n - 1) p3 = p2;
                float c1x = p1.X + (p2.X - p0.X) * tension / 3f;
                float c1y = p1.Y + (p2.Y - p0.Y) * tension / 3f;
                float c2x = p2.X - (p3.X - p1.X) * tension / 3f;
                float c2y = p2.Y - (p3.Y - p1.Y) * tension / 3f;
                Path.CubicTo(c1x, c1y, c2x, c2y, p2.X, p2.Y);
            }
            if (closed) Path.Close();
            current = null;
        }

        public void AddPath(GraphicsPath addingPath, bool connect)
        {
            Path.AddPath(addingPath.Path, 0, 0);
        }

        public void AddString(string text, System.Drawing.FontFamily family, int style, float emSize,
            System.Drawing.Point origin, System.Drawing.StringFormat format)
            => AddString(text, family, style, emSize, new System.Drawing.PointF(origin.X, origin.Y), format);

        public void AddString(string text, System.Drawing.FontFamily family, int style, float emSize,
            System.Drawing.Rectangle rect, System.Drawing.StringFormat format)
            => AddString(text, family, style, emSize,
                new System.Drawing.RectangleF(rect.X, rect.Y, rect.Width, rect.Height), format);

        public void AddString(string text, System.Drawing.FontFamily family, int style, float emSize,
            System.Drawing.PointF origin, System.Drawing.StringFormat format)
        {
            if (string.IsNullOrEmpty(text) || family == null) return;
            using var paint = TextPaint(family, style, emSize);
            var metrics = paint.FontMetrics;
            float lineHeight = Math.Max(1f, metrics.Descent - metrics.Ascent + metrics.Leading);
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                using var glyphs = paint.GetTextPath(lines[i].AsSpan(), origin.X, origin.Y + i * lineHeight);
                if (glyphs != null) Path.AddPath(glyphs, SKPathAddMode.Append);
            }
            current = null;
        }

        public void AddString(string text, System.Drawing.FontFamily family, int style, float emSize,
            System.Drawing.RectangleF rect, System.Drawing.StringFormat format)
        {
            if (string.IsNullOrEmpty(text) || family == null) return;
            using var paint = TextPaint(family, style, emSize);
            var metrics = paint.FontMetrics;
            float lineHeight = Math.Max(1f, metrics.Descent - metrics.Ascent + metrics.Leading);
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            float width = 0;
            foreach (var line in lines) width = Math.Max(width, paint.MeasureText(line));
            float x = rect.Left;
            if (format != null && format.Alignment == System.Drawing.StringAlignment.Center) x += (rect.Width - width) / 2f;
            else if (format != null && format.Alignment == System.Drawing.StringAlignment.Far) x += rect.Width - width;
            float top = rect.Top;
            float height = lines.Length * lineHeight;
            if (format != null && format.LineAlignment == System.Drawing.StringAlignment.Center) top += (rect.Height - height) / 2f;
            else if (format != null && format.LineAlignment == System.Drawing.StringAlignment.Far) top += rect.Height - height;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                using var glyphs = paint.GetTextPath(lines[i].AsSpan(), x, top - metrics.Ascent + i * lineHeight);
                if (glyphs != null) Path.AddPath(glyphs, SKPathAddMode.Append);
            }
            current = null;
        }

        private static SKPaint TextPaint(System.Drawing.FontFamily family, int style, float emSize)
        {
            var fontStyle = new SKFontStyle(
                (style & (int)System.Drawing.FontStyle.Bold) != 0 ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                SKFontStyleWidth.Normal,
                (style & (int)System.Drawing.FontStyle.Italic) != 0 ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            return new SKPaint
            {
                Typeface = SKTypeface.FromFamilyName(family.Name, fontStyle) ?? SKTypeface.Default,
                TextSize = emSize,
                IsAntialias = true,
            };
        }

        public void Transform(Matrix matrix)
        {
            Path.Transform(matrix.ToSkia());
            current = null;
        }

        public void Flatten() { }

        public void Flatten(Matrix matrix, float flatness)
        {
            if (matrix != null) Path.Transform(matrix.ToSkia());
        }

        public RectangleF GetBounds()
        {
            var bounds = Path.Bounds;
            return new RectangleF(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        }

        public void Dispose() => Path.Dispose();
    }

    public sealed class GraphicsState
    {
        internal int SaveCount;
        internal SmoothingMode Smoothing;
        internal InterpolationMode Interpolation;
        internal CompositingMode Compositing;
        internal CompositingQuality CompositingQuality;
        internal PixelOffsetMode PixelOffset;
        internal Text.TextRenderingHint TextHint;
    }
}
