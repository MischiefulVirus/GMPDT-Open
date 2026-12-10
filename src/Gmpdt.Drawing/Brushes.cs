// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using SkiaSharp;

namespace System.Drawing
{
    public abstract class Brush : IDisposable, ICloneable
    {
        internal abstract void ConfigurePaint(SKPaint paint, SKRect bounds);

        public abstract object Clone();

        public void Dispose() { }
    }

    public sealed class SolidBrush : Brush
    {
        public SolidBrush(Color color) { Color = color; }
        public Color Color { get; set; }

        internal override void ConfigurePaint(SKPaint paint, SKRect bounds) => paint.Color = DrawingConvert.ToSkia(Color);
        public override object Clone() => new SolidBrush(Color);
    }

    public enum LinearGradientMode
    {
        Horizontal = 0,
        Vertical = 1,
        ForwardDiagonal = 2,
        BackwardDiagonal = 3,
    }

    public sealed class LinearGradientBrush : Brush
    {
        private readonly RectangleF bounds;
        private readonly Color color1, color2;
        private readonly float angle;
        private readonly bool useAngle;

        public LinearGradientBrush(Rectangle rect, Color color1, Color color2, float angle)
            : this(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), color1, color2, angle) { }

        public LinearGradientBrush(Rectangle box, Color color1, Color color2, LinearGradientMode mode)
            : this(new RectangleF(box.X, box.Y, box.Width, box.Height), color1, color2, (float)mode * 90f) { }

        public LinearGradientBrush(RectangleF rect, Color color1, Color color2, float angle)
        {
            bounds = rect; this.color1 = color1; this.color2 = color2; this.angle = angle;
            useAngle = true;
        }

        internal override void ConfigurePaint(SKPaint paint, SKRect drawBounds)
        {
            var rect = bounds.Width > 0 && bounds.Height > 0 ? bounds : new RectangleF(drawBounds.Left, drawBounds.Top, drawBounds.Width, drawBounds.Height);
            float radians = (useAngle ? angle : 0f) * (float)Math.PI / 180f;
            float dx = (float)Math.Cos(radians), dy = (float)Math.Sin(radians);
            float cx = rect.X + rect.Width / 2f, cy = rect.Y + rect.Height / 2f;
            float length = Math.Abs(rect.Width * dx) + Math.Abs(rect.Height * dy);
            var start = new SKPoint(cx - dx * length / 2f, cy - dy * length / 2f);
            var end = new SKPoint(cx + dx * length / 2f, cy + dy * length / 2f);
            paint.Shader = SKShader.CreateLinearGradient(start, end,
                new[] { DrawingConvert.ToSkia(color1), DrawingConvert.ToSkia(color2) }, null, SKShaderTileMode.Clamp);
        }

        public override object Clone() => new LinearGradientBrush(bounds, color1, color2, angle);
    }

    public sealed class TextureBrush : Brush
    {
        private readonly SKBitmap bitmap;
        private SKMatrix transform = SKMatrix.CreateIdentity();
        private readonly Drawing2D.WrapMode wrap;

        public TextureBrush(Image image) : this(image, Drawing2D.WrapMode.Tile) { }

        public TextureBrush(Image image, Drawing2D.WrapMode wrapMode)
        {
            bitmap = image.Pixels;
            wrap = wrapMode;
        }

        public void TranslateTransform(float dx, float dy)
        {
            var t = SKMatrix.CreateTranslation(dx, dy);
            var result = SKMatrix.CreateIdentity();
            SKMatrix.Concat(ref result, transform, t);
            transform.ScaleX = result.ScaleX;
            transform.SkewX = result.SkewX;
            transform.SkewY = result.SkewY;
            transform.ScaleY = result.ScaleY;
            transform.TransX = result.TransX;
            transform.TransY = result.TransY;
        }

        public Image Image => new Image(bitmap);

        internal override void ConfigurePaint(SKPaint paint, SKRect bounds)
        {
            var mode = wrap == Drawing2D.WrapMode.Clamp ? SKShaderTileMode.Clamp : SKShaderTileMode.Repeat;
            var matrix = transform;
            SKMatrix.Concat(ref matrix, SKMatrix.CreateTranslation(-bounds.Left, -bounds.Top), transform);
            paint.Shader = SKShader.CreateBitmap(bitmap, mode, mode, matrix);
        }

        public override object Clone() => new TextureBrush(Image);
    }

    public sealed class HatchBrush : Brush
    {
        private static readonly ConcurrentDictionary<string, SKBitmap> Tiles = new();

        public HatchBrush(Drawing2D.HatchStyle hatchStyle, Color foreColor)
            : this(hatchStyle, foreColor, Color.Transparent) { }

        public HatchBrush(Drawing2D.HatchStyle hatchStyle, Color foreColor, Color backColor)
        {
            HatchStyle = hatchStyle;
            ForegroundColor = foreColor;
            BackgroundColor = backColor;
        }

        public Drawing2D.HatchStyle HatchStyle { get; }
        public Color ForegroundColor { get; }
        public Color BackgroundColor { get; }

        internal override void ConfigurePaint(SKPaint paint, SKRect bounds)
        {
            var tile = Tiles.GetOrAdd($"{HatchStyle}|{ForegroundColor.ToArgb()}|{BackgroundColor.ToArgb()}",
                _ => BuildTile(HatchStyle, ForegroundColor, BackgroundColor));
            paint.Shader = SKShader.CreateBitmap(tile, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat,
                SKMatrix.CreateTranslation(bounds.Left, bounds.Top));
        }

        public override object Clone() => new HatchBrush(HatchStyle, ForegroundColor, BackgroundColor);

        private static SKBitmap BuildTile(Drawing2D.HatchStyle style, Color fore, Color back)
        {
            const int size = 16;
            var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
            var tile = new SKBitmap(info);
            using var canvas = new SKCanvas(tile);
            using var forePaint = new SKPaint { Color = DrawingConvert.ToSkia(fore), IsAntialias = false, StrokeWidth = 1 };
            using var backPaint = new SKPaint { Color = DrawingConvert.ToSkia(back), IsAntialias = false };
            canvas.Clear(DrawingConvert.ToSkia(back));

            int kind = (int)style;
            switch (kind)
            {
                case 0: for (int y = 0; y < size; y += 2) canvas.DrawLine(0, y, size, y, forePaint); break;
                case 1: for (int x = 0; x < size; x += 2) canvas.DrawLine(x, 0, x, size, forePaint); break;
                case 2: for (int i = -size; i < size; i += 4) canvas.DrawLine(i, 0, i + size, size, forePaint); break;
                case 3: for (int i = 0; i < 2 * size; i += 4) canvas.DrawLine(i, 0, i - size, size, forePaint); break;
                case 4: case 48: for (int x = 0; x < size; x += 2) { canvas.DrawLine(x, 0, x, size, forePaint); canvas.DrawLine(0, x, size, x, forePaint); } break;
                case 5: for (int i = -size; i < size; i += 4) { canvas.DrawLine(i, 0, i + size, size, forePaint); canvas.DrawLine(i + size, 0, i, size, forePaint); } break;
                case 6: case 7: case 8: case 9: case 10: case 11: case 12: case 13: case 14: case 15: case 16: case 17:
                {
                    int density = new[] { 0, 0, 0, 0, 0, 0, 5, 10, 20, 25, 30, 40, 50, 60, 70, 75, 80, 90 }[kind];
                    int count = size * size * density / 100;
                    var random = new Random(1000 + kind);
                    for (int i = 0; i < count; i++)
                        canvas.DrawPoint(random.Next(size), random.Next(size), forePaint);
                    break;
                }
                case 49: for (int y = 0; y < size; y += 4) for (int x = 0; x < size; x += 4) if (((x / 4) + (y / 4)) % 2 == 0) canvas.DrawRect(x, y, 4, 4, forePaint); break;
                case 50: for (int y = 0; y < size; y += 8) for (int x = 0; x < size; x += 8) if (((x / 8) + (y / 8)) % 2 == 0) canvas.DrawRect(x, y, 8, 8, forePaint); break;
                case 36: for (int x = 0; x < size; x += 4) { canvas.DrawLine(x, 0, x + 4, 4, forePaint); canvas.DrawLine(x + 4, 4, x + 8, 0, forePaint); } break;
                case 37: for (int y = 0; y < size; y += 4) for (int x = 0; x < size; x += 8) { canvas.DrawLine(x, y + 2, x + 4, y, forePaint); canvas.DrawLine(x + 4, y, x + 8, y + 2, forePaint); } break;
                case 43: for (int y = 0; y < size; y += 4) for (int x = 0; x < size; x += 4) canvas.DrawPoint(x, y, forePaint); break;
                case 51: case 52: for (int y = -size; y < size * 2; y += 8) { canvas.DrawLine(-y, y, -y + size, y + size, forePaint); canvas.DrawLine(-y + size, y, -y, y + size, forePaint); } break;
                default:
                    // Unimplemented GDI+ hatches fall back to a diagonal weave rather than a solid fill.
                    for (int i = -size; i < size; i += 4) canvas.DrawLine(i, 0, i + size, size, forePaint);
                    break;
            }
            return tile;
        }
    }

    public sealed class Pen : IDisposable, ICloneable
    {
        public Pen(Color color) : this(color, 1f) { }
        public Pen(Color color, float width) { Color = color; Width = width; }

        public Color Color { get; set; }
        public float Width { get; set; }
        public Drawing2D.DashStyle DashStyle { get; set; } = Drawing2D.DashStyle.Solid;
        public float[] DashPattern { get; set; }
        public float DashOffset { get; set; }
        public Drawing2D.LineCap StartCap { get; set; } = Drawing2D.LineCap.Flat;
        public Drawing2D.LineCap EndCap { get; set; } = Drawing2D.LineCap.Flat;
        public Drawing2D.DashCap DashCap { get; set; } = Drawing2D.DashCap.Flat;
        public Drawing2D.LineJoin LineJoin { get; set; } = Drawing2D.LineJoin.Miter;
        public float MiterLimit { get; set; } = 10f;
        public Brush Brush { get; set; }

        internal SKPaint CreatePaint(bool antialias)
        {
            var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = Math.Max(0.01f, Width),
                IsAntialias = antialias,
                Color = DrawingConvert.ToSkia(Color),
                StrokeCap = StartCap switch
                {
                    Drawing2D.LineCap.Round or Drawing2D.LineCap.RoundAnchor => SKStrokeCap.Round,
                    Drawing2D.LineCap.Square or Drawing2D.LineCap.SquareAnchor => SKStrokeCap.Square,
                    _ => SKStrokeCap.Butt,
                },
                StrokeJoin = LineJoin switch
                {
                    Drawing2D.LineJoin.Round => SKStrokeJoin.Round,
                    Drawing2D.LineJoin.Bevel => SKStrokeJoin.Bevel,
                    _ => SKStrokeJoin.Miter,
                },
                StrokeMiter = MiterLimit,
            };
            if (Brush is SolidBrush solid) paint.Color = DrawingConvert.ToSkia(solid.Color);

            ReadOnlySpan<float> pattern = DashPattern is { } customPattern ? customPattern : GetStandardDashPattern(DashStyle);
            if (!pattern.IsEmpty)
            {
                var intervals = new float[pattern.Length];
                for (int i = 0; i < pattern.Length; i++) intervals[i] = Math.Max(0.01f, pattern[i] * Width);
                paint.PathEffect = SKPathEffect.CreateDash(intervals, DashOffset * Width);
            }
            return paint;
        }

        // Avalonia can preview the exact patterns used by the canvas pen without duplicating the ratios.
        internal static ReadOnlySpan<float> GetStandardDashPattern(Drawing2D.DashStyle style) => style switch
        {
            Drawing2D.DashStyle.Dash => [3f, 1f],
            Drawing2D.DashStyle.Dot => [1f, 1f],
            Drawing2D.DashStyle.DashDot => [3f, 1f, 1f, 1f],
            Drawing2D.DashStyle.DashDotDot => [3f, 1f, 1f, 1f, 1f, 1f],
            _ => [],
        };

        public object Clone() => new Pen(Color, Width)
        {
            DashStyle = DashStyle, DashPattern = DashPattern == null ? null : (float[])DashPattern.Clone(),
            DashOffset = DashOffset, StartCap = StartCap, EndCap = EndCap, DashCap = DashCap,
            LineJoin = LineJoin, MiterLimit = MiterLimit, Brush = Brush,
        };

        public void Dispose() { }
    }

    public static class Brushes
    {
        public static Brush Transparent { get; } = new SolidBrush(Color.Transparent);
        public static Brush Black { get; } = new SolidBrush(Color.Black);
        public static Brush White { get; } = new SolidBrush(Color.White);
        public static Brush Gray { get; } = new SolidBrush(Color.Gray);
        public static Brush Silver { get; } = new SolidBrush(Color.Silver);
        public static Brush Red { get; } = new SolidBrush(Color.Red);
        public static Brush Green { get; } = new SolidBrush(Color.Green);
        public static Brush Blue { get; } = new SolidBrush(Color.Blue);
        public static Brush Yellow { get; } = new SolidBrush(Color.Yellow);
        public static Brush Magenta { get; } = new SolidBrush(Color.Magenta);
        public static Brush Cyan { get; } = new SolidBrush(Color.Cyan);
        public static Brush LightGray { get; } = new SolidBrush(Color.LightGray);
        public static Brush DarkGray { get; } = new SolidBrush(Color.DarkGray);
    }

    public static class Pens
    {
        public static Pen Black { get; } = new Pen(Color.Black);
        public static Pen White { get; } = new Pen(Color.White);
        public static Pen Gray { get; } = new Pen(Color.Gray);
        public static Pen Red { get; } = new Pen(Color.Red);
    }

    internal static class DrawingConvert
    {
        public static SKColor ToSkia(Color color) => new SKColor(color.R, color.G, color.B, color.A);
        public static Color ToColor(SKColor color) => Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
    }
}
