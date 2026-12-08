// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using SkiaSharp;

namespace System.Drawing
{
    /// <summary>GDI+ Graphics replacement rendered through SkiaSharp onto a straight-alpha bitmap.</summary>
    public sealed class Graphics : IDisposable
    {
        private readonly SKCanvas canvas;
        private bool disposed;

        private SmoothingMode smoothing = SmoothingMode.None;
        private InterpolationMode interpolation = InterpolationMode.Bilinear;
        private CompositingMode compositing = CompositingMode.SourceOver;
        private CompositingQuality compositingQuality = CompositingQuality.Default;
        private PixelOffsetMode pixelOffset = PixelOffsetMode.Default;
        private TextRenderingHint textRenderingHint = TextRenderingHint.SystemDefault;

        internal Graphics(SKBitmap target)
        {
            Target = target;
            canvas = new SKCanvas(target);
        }

        internal SKBitmap Target { get; }

        public static Graphics FromImage(Image image) => new Graphics(image.Pixels);

        public SmoothingMode SmoothingMode { get => smoothing; set => smoothing = value; }
        public InterpolationMode InterpolationMode { get => interpolation; set => interpolation = value; }
        public CompositingMode CompositingMode { get => compositing; set => compositing = value; }
        public CompositingQuality CompositingQuality { get => compositingQuality; set => compositingQuality = value; }
        public PixelOffsetMode PixelOffsetMode { get => pixelOffset; set => pixelOffset = value; }
        public TextRenderingHint TextRenderingHint { get => textRenderingHint; set => textRenderingHint = value; }
        public float DpiX => 96f;
        public float DpiY => 96f;

        public Matrix Transform
        {
            get { var m = new Matrix(); m.SetFromSkia(canvas.TotalMatrix); return m; }
            set { canvas.SetMatrix(value.ToSkia()); }
        }

        private bool Antialias => smoothing is SmoothingMode.AntiAlias or SmoothingMode.HighQuality
            or SmoothingMode.AntiAlias8x4 or SmoothingMode.AntiAlias8x8;

        // ---------------------------------------------------------------- lifecycle
        public void Flush() { }
        public void Dispose() { if (disposed) return; disposed = true; canvas.Dispose(); }

        public GraphicsState Save()
        {
            var state = new GraphicsState
            {
                SaveCount = canvas.Save(),
                Smoothing = smoothing, Interpolation = interpolation, Compositing = compositing,
                CompositingQuality = compositingQuality, PixelOffset = pixelOffset, TextHint = textRenderingHint,
            };
            return state;
        }

        public void Restore(GraphicsState state)
        {
            if (state == null) return;
            canvas.RestoreToCount(state.SaveCount);
            smoothing = state.Smoothing;
            interpolation = state.Interpolation;
            compositing = state.Compositing;
            compositingQuality = state.CompositingQuality;
            pixelOffset = state.PixelOffset;
            textRenderingHint = state.TextHint;
        }

        public void ResetTransform() => canvas.ResetMatrix();

        public void TranslateTransform(float dx, float dy)
        {
            var t = SKMatrix.CreateTranslation(dx, dy);
            canvas.Concat(ref t);
        }

        public void ScaleTransform(float sx, float sy)
        {
            var t = SKMatrix.CreateScale(sx, sy);
            canvas.Concat(ref t);
        }

        public void RotateTransform(float degrees)
        {
            var t = SKMatrix.CreateRotationDegrees(degrees);
            canvas.Concat(ref t);
        }

        public void MultiplyTransform(Matrix matrix)
        {
            var t = matrix.ToSkia();
            canvas.Concat(ref t);
        }

        public void SetClip(Rectangle rect) => SetClip(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));
        public void SetClip(RectangleF rect) => canvas.ClipRect(new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom), SKClipOperation.Intersect, Antialias);
        public void SetClip(GraphicsPath path) => canvas.ClipPath(path.Path, SKClipOperation.Intersect, Antialias);
        public void ExcludeClip(Rectangle rect) => ExcludeClip(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));
        public void ExcludeClip(RectangleF rect) => canvas.ClipRect(new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom), SKClipOperation.Difference, Antialias);
        public void ResetClip() { }

        // ---------------------------------------------------------------- paint setup
        private SKPaint FillPaint(Brush brush, SKRect bounds)
        {
            var paint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                IsAntialias = Antialias,
                BlendMode = compositing == CompositingMode.SourceCopy ? SKBlendMode.Src : SKBlendMode.SrcOver,
            };
            if (brush is SolidBrush solid) paint.Color = DrawingConvert.ToSkia(solid.Color);
            else brush?.ConfigurePaint(paint, bounds);
            return paint;
        }

        private SKPaint StrokePaint(Pen pen) => pen.CreatePaint(Antialias) is { } paint
            ? (compositing == CompositingMode.SourceCopy ? WithSourceCopy(paint) : paint)
            : null;

        private static SKPaint WithSourceCopy(SKPaint paint)
        {
            paint.BlendMode = SKBlendMode.Src;
            return paint;
        }

        // ---------------------------------------------------------------- primitives
        public void Clear(Color color) => canvas.Clear(DrawingConvert.ToSkia(color));

        public void FillRectangle(Brush brush, Rectangle rect) => FillRectangle(brush, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));
        public void FillRectangle(Brush brush, RectangleF rect) => FillRectangle(brush, rect.X, rect.Y, rect.Width, rect.Height);
        public void FillRectangle(Brush brush, int x, int y, int width, int height) => FillRectangle(brush, (float)x, y, width, height);

        public void FillRectangle(Brush brush, float x, float y, float width, float height)
        {
            if (brush == null || width <= 0 || height <= 0) return;
            var rect = new SKRect(x, y, x + width, y + height);
            using var paint = FillPaint(brush, rect);
            canvas.DrawRect(rect, paint);
        }

        public void DrawRectangle(Pen pen, Rectangle rect) => DrawRectangle(pen, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));
        public void DrawRectangle(Pen pen, RectangleF rect) => DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
        public void DrawRectangle(Pen pen, int x, int y, int width, int height) => DrawRectangle(pen, (float)x, y, width, height);

        public void DrawRectangle(Pen pen, float x, float y, float width, float height)
        {
            if (pen == null) return;
            using var paint = StrokePaint(pen);
            canvas.DrawRect(new SKRect(x, y, x + width, y + height), paint);
        }

        public void FillEllipse(Brush brush, Rectangle rect) => FillEllipse(brush, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));
        public void FillEllipse(Brush brush, RectangleF rect) => FillEllipse(brush, rect.X, rect.Y, rect.Width, rect.Height);
        public void FillEllipse(Brush brush, int x, int y, int width, int height) => FillEllipse(brush, (float)x, y, width, height);

        public void FillEllipse(Brush brush, float x, float y, float width, float height)
        {
            if (brush == null || width <= 0 || height <= 0) return;
            var rect = new SKRect(x, y, x + width, y + height);
            using var paint = FillPaint(brush, rect);
            canvas.DrawOval(rect, paint);
        }

        public void DrawEllipse(Pen pen, Rectangle rect) => DrawEllipse(pen, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));
        public void DrawEllipse(Pen pen, RectangleF rect) => DrawEllipse(pen, rect.X, rect.Y, rect.Width, rect.Height);
        public void DrawEllipse(Pen pen, int x, int y, int width, int height) => DrawEllipse(pen, (float)x, y, width, height);

        public void DrawEllipse(Pen pen, float x, float y, float width, float height)
        {
            if (pen == null) return;
            using var paint = StrokePaint(pen);
            canvas.DrawOval(new SKRect(x, y, x + width, y + height), paint);
        }

        public void DrawLine(Pen pen, PointF p1, PointF p2) => DrawLine(pen, p1.X, p1.Y, p2.X, p2.Y);
        public void DrawLine(Pen pen, Point p1, Point p2) => DrawLine(pen, p1.X, p1.Y, p2.X, p2.Y);
        public void DrawLine(Pen pen, int x1, int y1, int x2, int y2) => DrawLine(pen, (float)x1, y1, x2, y2);

        public void DrawLine(Pen pen, float x1, float y1, float x2, float y2)
        {
            if (pen == null) return;
            using var paint = StrokePaint(pen);
            canvas.DrawLine(x1, y1, x2, y2, paint);
        }

        public void DrawLines(Pen pen, PointF[] points)
        {
            for (int i = 0; i + 1 < points.Length; i++) DrawLine(pen, points[i], points[i + 1]);
        }

        public void DrawLines(Pen pen, Point[] points)
        {
            for (int i = 0; i + 1 < points.Length; i++) DrawLine(pen, points[i], points[i + 1]);
        }

        public void DrawLines(Pen pen, PointF[] points, int offset, int count)
        {
            for (int i = offset; i + 1 < offset + count; i++) DrawLine(pen, points[i], points[i + 1]);
        }

        public void DrawPolygon(Pen pen, PointF[] points) => DrawPolygon(pen, ToSkia(points), true);
        public void DrawPolygon(Pen pen, Point[] points) => DrawPolygon(pen, ToSkia(ToF(points)), true);

        private void DrawPolygon(Pen pen, SKPoint[] points, bool close)
        {
            if (pen == null || points.Length < 2) return;
            using var path = new SKPath();
            path.MoveTo(points[0]);
            for (int i = 1; i < points.Length; i++) path.LineTo(points[i]);
            if (close) path.Close();
            using var paint = StrokePaint(pen);
            canvas.DrawPath(path, paint);
        }

        public void FillPolygon(Brush brush, PointF[] points) => FillPolygon(brush, points, FillMode.Alternate);
        public void FillPolygon(Brush brush, Point[] points) => FillPolygon(brush, ToF(points), FillMode.Alternate);
        public void FillPolygon(Brush brush, PointF[] points, FillMode fillMode) => FillPolygon(brush, ToSkia(points), fillMode);
        public void FillPolygon(Brush brush, Point[] points, FillMode fillMode) => FillPolygon(brush, ToF(points), fillMode);

        private void FillPolygon(Brush brush, SKPoint[] points, FillMode fillMode)
        {
            if (brush == null || points.Length < 3) return;
            using var path = new SKPath { FillType = fillMode == FillMode.Winding ? SKPathFillType.Winding : SKPathFillType.EvenOdd };
            path.MoveTo(points[0]);
            for (int i = 1; i < points.Length; i++) path.LineTo(points[i]);
            path.Close();
            using var paint = FillPaint(brush, path.Bounds);
            canvas.DrawPath(path, paint);
        }

        public void DrawBezier(Pen pen, PointF p1, PointF p2, PointF p3, PointF p4)
            => DrawBezier(pen, p1.X, p1.Y, p2.X, p2.Y, p3.X, p3.Y, p4.X, p4.Y);

        public void DrawBezier(Pen pen, float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4)
        {
            if (pen == null) return;
            using var path = new SKPath();
            path.MoveTo(x1, y1);
            path.CubicTo(x2, y2, x3, y3, x4, y4);
            using var paint = StrokePaint(pen);
            canvas.DrawPath(path, paint);
        }

        public void DrawArc(Pen pen, Rectangle rect, float startAngle, float sweepAngle)
            => DrawArc(pen, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        public void DrawArc(Pen pen, RectangleF rect, float startAngle, float sweepAngle)
            => DrawArc(pen, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        public void DrawArc(Pen pen, float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            if (pen == null) return;
            using var path = ArcPath(x, y, width, height, startAngle, sweepAngle, pie: false);
            using var paint = StrokePaint(pen);
            canvas.DrawPath(path, paint);
        }

        public void FillPie(Brush brush, Rectangle rect, float startAngle, float sweepAngle)
            => FillPie(brush, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        public void FillPie(Brush brush, float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            if (brush == null) return;
            using var path = ArcPath(x, y, width, height, startAngle, sweepAngle, pie: true);
            using var paint = FillPaint(brush, path.Bounds);
            canvas.DrawPath(path, paint);
        }

        public void DrawPie(Pen pen, Rectangle rect, float startAngle, float sweepAngle)
            => DrawPie(pen, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        public void DrawPie(Pen pen, float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            if (pen == null) return;
            using var path = ArcPath(x, y, width, height, startAngle, sweepAngle, pie: true);
            using var paint = StrokePaint(pen);
            canvas.DrawPath(path, paint);
        }

        private static SKPath ArcPath(float x, float y, float width, float height, float startAngle, float sweepAngle, bool pie)
        {
            var path = new SKPath();
            float cx = x + width / 2f, cy = y + height / 2f;
            if (pie) path.MoveTo(cx, cy);
            else
            {
                double radians = startAngle * Math.PI / 180.0;
                path.MoveTo(cx + width / 2f * (float)Math.Cos(radians), cy + height / 2f * (float)Math.Sin(radians));
            }
            path.ArcTo(new SKRect(x, y, x + width, y + height), startAngle, sweepAngle, false);
            if (pie) path.Close();
            return path;
        }

        public void DrawCurve(Pen pen, PointF[] points) => DrawCurve(pen, points, 0.5f);
        public void DrawCurve(Pen pen, Point[] points) => DrawCurve(pen, ToF(points), 0.5f);
        public void DrawCurve(Pen pen, PointF[] points, float tension) => DrawCurve(pen, points, 0, points.Length, tension);

        public void DrawCurve(Pen pen, PointF[] points, int offset, int numberOfSegments, float tension)
        {
            if (pen == null || points.Length < 2) return;
            using var path = SplinePath(points, tension, closed: false);
            using var paint = StrokePaint(pen);
            canvas.DrawPath(path, paint);
        }

        public void DrawClosedCurve(Pen pen, PointF[] points) => DrawClosedCurve(pen, points, 0.5f, FillMode.Alternate);
        public void DrawClosedCurve(Pen pen, Point[] points) => DrawClosedCurve(pen, ToF(points), 0.5f, FillMode.Alternate);
        public void DrawClosedCurve(Pen pen, PointF[] points, float tension, FillMode fillMode)
        {
            if (pen == null || points.Length < 2) return;
            using var path = SplinePath(points, tension, closed: true);
            using var paint = StrokePaint(pen);
            canvas.DrawPath(path, paint);
        }

        public void FillClosedCurve(Brush brush, PointF[] points) => FillClosedCurve(brush, points, FillMode.Alternate, 0.5f);
        public void FillClosedCurve(Brush brush, PointF[] points, FillMode fillMode, float tension)
        {
            if (brush == null || points.Length < 3) return;
            using var path = SplinePath(points, tension, closed: true);
            path.FillType = fillMode == FillMode.Winding ? SKPathFillType.Winding : SKPathFillType.EvenOdd;
            using var paint = FillPaint(brush, path.Bounds);
            canvas.DrawPath(path, paint);
        }

        private static SKPath SplinePath(PointF[] points, float tension, bool closed)
        {
            var path = new SKPath();
            if (points.Length == 0) return path;
            path.MoveTo(points[0].X, points[0].Y);
            int n = points.Length;
            for (int i = 0; i < (closed ? n : n - 1); i++)
            {
                PointF p1 = points[i], p2 = points[(i + 1) % n];
                PointF p0 = i == 0 ? p1 : points[i - 1];
                PointF p3 = i + 2 < n ? points[i + 2] : p2;
                float c1x = p1.X + (p2.X - p0.X) * tension / 3f;
                float c1y = p1.Y + (p2.Y - p0.Y) * tension / 3f;
                float c2x = p2.X - (p3.X - p1.X) * tension / 3f;
                float c2y = p2.Y - (p3.Y - p1.Y) * tension / 3f;
                path.CubicTo(c1x, c1y, c2x, c2y, p2.X, p2.Y);
            }
            if (closed) path.Close();
            return path;
        }

        public void DrawPath(Pen pen, GraphicsPath path)
        {
            if (pen == null || path == null) return;
            using var paint = StrokePaint(pen);
            canvas.DrawPath(path.Path, paint);
        }

        public void FillPath(Brush brush, GraphicsPath path)
        {
            if (brush == null || path == null) return;
            using var paint = FillPaint(brush, path.Path.Bounds);
            canvas.DrawPath(path.Path, paint);
        }

        // ---------------------------------------------------------------- images
        public void DrawImage(Image image, int x, int y) => DrawImageCore(image, new SKRect(x, y, x + image.Width, y + image.Height),
            new SKRect(0, 0, image.Width, image.Height), null, unscaled: true);
        public void DrawImage(Image image, float x, float y) => DrawImageCore(image, new SKRect(x, y, x + image.Width, y + image.Height),
            new SKRect(0, 0, image.Width, image.Height), null, unscaled: true);
        public void DrawImage(Image image, Point point) => DrawImage(image, point.X, point.Y);
        public void DrawImage(Image image, PointF point) => DrawImage(image, point.X, point.Y);

        public void DrawImage(Image image, Rectangle rect) => DrawImageCore(image,
            new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom), new SKRect(0, 0, image.Width, image.Height), null, false);

        public void DrawImage(Image image, RectangleF rect) => DrawImageCore(image,
            new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom), new SKRect(0, 0, image.Width, image.Height), null, false);

        public void DrawImage(Image image, int x, int y, int width, int height) => DrawImageCore(image,
            new SKRect(x, y, x + width, y + height), new SKRect(0, 0, image.Width, image.Height), null, false);

        public void DrawImage(Image image, Rectangle destRect, Rectangle srcRect, GraphicsUnit srcUnit) => DrawImageCore(image,
            new SKRect(destRect.Left, destRect.Top, destRect.Right, destRect.Bottom),
            new SKRect(srcRect.Left, srcRect.Top, srcRect.Right, srcRect.Bottom), null, false);

        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit) => DrawImageCore(image,
            new SKRect(destRect.Left, destRect.Top, destRect.Right, destRect.Bottom),
            new SKRect(srcRect.Left, srcRect.Top, srcRect.Right, srcRect.Bottom), null, false);

        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit)
            => DrawImage(image, destRect, srcX, srcY, srcWidth, srcHeight, srcUnit, null);

        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttr)
            => DrawImageCore(image, new SKRect(destRect.Left, destRect.Top, destRect.Right, destRect.Bottom),
                new SKRect(srcX, srcY, srcX + srcWidth, srcY + srcHeight), imageAttr, false);

        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit)
            => DrawImage(image, destRect, srcX, srcY, srcWidth, srcHeight, srcUnit, null);

        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttr)
            => DrawImageCore(image, new SKRect(destRect.Left, destRect.Top, destRect.Right, destRect.Bottom),
                new SKRect(srcX, srcY, srcX + srcWidth, srcY + srcHeight), imageAttr, false);

        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit)
            => DrawImage(image, destPoints, srcRect, srcUnit, null);

        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes imageAttr)
        {
            if (destPoints == null || destPoints.Length < 3) return;
            var src = new[]
            {
                new PointF(srcRect.Left, srcRect.Top),
                new PointF(srcRect.Right, srcRect.Top),
                new PointF(srcRect.Left, srcRect.Bottom),
            };
            if (!Matrix.TryAffine(src, destPoints, out var map))
            {
                DrawImageCore(image, new SKRect(srcRect.Left, srcRect.Top, srcRect.Right, srcRect.Bottom),
                    new SKRect(srcRect.Left, srcRect.Top, srcRect.Right, srcRect.Bottom), imageAttr, false);
                return;
            }
            canvas.Save();
            canvas.Concat(ref map);
            try
            {
                DrawImageCore(image, new SKRect(srcRect.Left, srcRect.Top, srcRect.Right, srcRect.Bottom),
                    new SKRect(srcRect.Left, srcRect.Top, srcRect.Right, srcRect.Bottom), imageAttr, false);
            }
            finally { canvas.Restore(); }
        }

        public void DrawImageUnscaled(Image image, int x, int y) => DrawImageUnscaled(image, new Rectangle(x, y, image.Width, image.Height));
        public void DrawImageUnscaled(Image image, Point point) => DrawImageUnscaled(image, point.X, point.Y);
        public void DrawImageUnscaled(Image image, Rectangle rect) => DrawImageCore(image,
            new SKRect(rect.Left, rect.Top, rect.Left + image.Width, rect.Top + image.Height),
            new SKRect(0, 0, image.Width, image.Height), null, unscaled: true);

        private void DrawImageCore(Image image, SKRect dest, SKRect src, ImageAttributes attributes, bool unscaled)
        {
            if (image == null) return;
            using var paint = new SKPaint
            {
                BlendMode = compositing == CompositingMode.SourceCopy ? SKBlendMode.Src : SKBlendMode.SrcOver,
                FilterQuality = unscaled ? SKFilterQuality.None : MapQuality(interpolation),
            };
            if (attributes?.ColorMatrix != null && !attributes.ColorMatrix.IsIdentity())
                paint.ColorFilter = attributes.ColorMatrix.ToColorFilter();
            canvas.DrawBitmap(image.Pixels, src, dest, paint);
        }

        private static SKFilterQuality MapQuality(InterpolationMode mode) => mode switch
        {
            InterpolationMode.NearestNeighbor => SKFilterQuality.None,
            InterpolationMode.High or InterpolationMode.Bicubic or InterpolationMode.HighQualityBilinear
                or InterpolationMode.HighQualityBicubic => SKFilterQuality.High,
            _ => SKFilterQuality.Low,
        };

        // ---------------------------------------------------------------- text
        public void DrawString(string text, Font font, Brush brush, float x, float y)
            => DrawString(text, font, brush, x, y, null);

        public void DrawString(string text, Font font, Brush brush, PointF point)
            => DrawString(text, font, brush, point.X, point.Y, null);

        public void DrawString(string text, Font font, Brush brush, PointF point, StringFormat format)
            => DrawString(text, font, brush, point.X, point.Y, format);

        public void DrawString(string text, Font font, Brush brush, float x, float y, StringFormat format)
        {
            if (string.IsNullOrEmpty(text) || font == null || brush == null) return;
            using var paint = TextPaint(font, brush);
            var metrics = paint.FontMetrics;
            float lineHeight = LineHeight(metrics);
            var lines = SplitLines(text);
            float baseline = y - metrics.Ascent;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                float lineX = x;
                if (format != null)
                {
                    float width = paint.MeasureText(line);
                    lineX = AlignX(format.Alignment, x, width, 0);
                }
                canvas.DrawText(line, lineX, baseline + i * lineHeight, paint);
            }
        }

        public void DrawString(string text, Font font, Brush brush, RectangleF layoutRect)
            => DrawString(text, font, brush, layoutRect, null);

        public void DrawString(string text, Font font, Brush brush, Rectangle rect, StringFormat format)
            => DrawString(text, font, brush, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), format);

        public void DrawString(string text, Font font, Brush brush, RectangleF layoutRect, StringFormat format)
        {
            if (string.IsNullOrEmpty(text) || font == null || brush == null) return;
            using var paint = TextPaint(font, brush);
            var metrics = paint.FontMetrics;
            float lineHeight = LineHeight(metrics);
            bool noWrap = format != null && (format.FormatFlags & StringFormatFlags.NoWrap) != 0;
            var lines = noWrap ? SplitLines(text) : WrapText(text, paint, layoutRect.Width);
            float totalHeight = lines.Length * lineHeight;
            float top = layoutRect.Top;
            if (format != null)
            {
                if (format.LineAlignment == StringAlignment.Center) top += (layoutRect.Height - totalHeight) / 2f;
                else if (format.LineAlignment == StringAlignment.Far) top += layoutRect.Height - totalHeight;
            }
            float baseline = top - metrics.Ascent;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (format != null && format.Trimming != StringTrimming.None && !noWrap)
                    line = Trim(paint, line, layoutRect.Width);
                float width = paint.MeasureText(line);
                float lineX = layoutRect.Left;
                if (format != null) lineX = AlignX(format.Alignment, layoutRect.Left, width, layoutRect.Width);
                canvas.DrawText(line, lineX, baseline + i * lineHeight, paint);
            }
        }

        public SizeF MeasureString(string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return new SizeF(0, font?.Height ?? 0);
            using var paint = TextPaint(font, Brushes.Black);
            var metrics = paint.FontMetrics;
            var lines = SplitLines(text);
            float width = 0;
            foreach (var line in lines) width = Math.Max(width, paint.MeasureText(line));
            return new SizeF(width, lines.Length * LineHeight(metrics));
        }

        public SizeF MeasureString(string text, Font font, int width)
        {
            using var paint = TextPaint(font, Brushes.Black);
            var lines = WrapText(text, paint, width);
            var metrics = paint.FontMetrics;
            float measured = 0;
            foreach (var line in lines) measured = Math.Max(measured, paint.MeasureText(line));
            return new SizeF(Math.Min(measured + 1, width), lines.Length * LineHeight(metrics));
        }

        public SizeF MeasureString(string text, Font font, SizeF layoutArea, StringFormat format)
        {
            using var paint = TextPaint(font, Brushes.Black);
            bool noWrap = format != null && (format.FormatFlags & StringFormatFlags.NoWrap) != 0;
            var lines = noWrap ? SplitLines(text) : WrapText(text, paint, layoutArea.Width);
            var metrics = paint.FontMetrics;
            float width = 0;
            foreach (var line in lines) width = Math.Max(width, paint.MeasureText(line));
            return new SizeF(width, lines.Length * LineHeight(metrics));
        }

        public SizeF MeasureString(string text, Font font, PointF origin, StringFormat format)
            => MeasureString(text, font, new SizeF(float.MaxValue, float.MaxValue), format);

        public SizeF MeasureString(string text, Font font, float width, StringFormat format)
            => MeasureString(text, font, new SizeF(width, float.MaxValue), format);

        private SKPaint TextPaint(Font font, Brush brush)
        {
            var paint = new SKPaint
            {
                IsAntialias = true,
                Typeface = font.GetTypeface(),
                TextSize = font.PixelSize,
                Color = SKColors.Black,
            };
            if (brush is SolidBrush solid) paint.Color = DrawingConvert.ToSkia(solid.Color);
            else brush?.ConfigurePaint(paint, new SKRect(0, 0, font.PixelSize * 8, font.PixelSize * 2));
            return paint;
        }

        private static float LineHeight(SKFontMetrics metrics) => Math.Max(1f, metrics.Descent - metrics.Ascent + metrics.Leading);

        private static float AlignX(StringAlignment alignment, float left, float width, float boxWidth) => alignment switch
        {
            StringAlignment.Center => left + (boxWidth - width) / 2f,
            StringAlignment.Far => left + boxWidth - width,
            _ => left,
        };

        private static string[] SplitLines(string text)
        {
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            return normalized.Split('\n');
        }

        private static string[] WrapText(string text, SKPaint paint, float maxWidth)
        {
            var result = new List<string>();
            foreach (var paragraph in SplitLines(text))
            {
                if (paragraph.Length == 0) { result.Add(string.Empty); continue; }
                var words = paragraph.Split(' ');
                var current = new System.Text.StringBuilder();
                foreach (var word in words)
                {
                    var candidate = current.Length == 0 ? word : current + " " + word;
                    if (current.Length > 0 && maxWidth > 0 && paint.MeasureText(candidate) > maxWidth)
                    {
                        result.Add(current.ToString());
                        current.Clear();
                        current.Append(word);
                    }
                    else
                    {
                        if (current.Length > 0) current.Append(' ');
                        current.Append(word);
                    }
                }
                if (current.Length > 0) result.Add(current.ToString());
            }
            return result.Count == 0 ? new[] { string.Empty } : result.ToArray();
        }

        private static string Trim(SKPaint paint, string line, float maxWidth)
        {
            if (maxWidth <= 0 || paint.MeasureText(line) <= maxWidth) return line;
            const string ellipsis = "\u2026";
            int length = line.Length;
            while (length > 0 && paint.MeasureText(line.Substring(0, length) + ellipsis) > maxWidth) length--;
            return line.Substring(0, length) + ellipsis;
        }

        private static SKPoint[] ToSkia(PointF[] points)
        {
            var result = new SKPoint[points.Length];
            for (int i = 0; i < points.Length; i++) result[i] = new SKPoint(points[i].X, points[i].Y);
            return result;
        }

        private static PointF[] ToF(Point[] points)
        {
            var result = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++) result[i] = points[i];
            return result;
        }
    }
}
