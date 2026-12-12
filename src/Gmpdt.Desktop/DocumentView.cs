// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
using GraphicsPath = System.Drawing.Drawing2D.GraphicsPath;
using PointF = System.Drawing.PointF;
using SD = System.Drawing;

namespace PaintClone
{
    /// <summary>Zoomable, pannable canvas rendering the document composite.</summary>
    public sealed class DocumentView : Control
    {
        public static readonly StyledProperty<IBrush> CanvasBackgroundProperty =
            AvaloniaProperty.Register<DocumentView, IBrush>(nameof(CanvasBackground),
                new SolidColorBrush(Color.Parse("#080808")));
        internal static readonly StyledProperty<IBrush> SurroundOverrideProperty =
            AvaloniaProperty.Register<DocumentView, IBrush>(nameof(SurroundOverride));
        static DocumentView() => AffectsRender<DocumentView>(CanvasBackgroundProperty, SurroundOverrideProperty);

        internal IBrush SurroundOverride
        {
            get => GetValue(SurroundOverrideProperty);
            set => SetValue(SurroundOverrideProperty, value);
        }

        public IBrush CanvasBackground
        {
            get => GetValue(CanvasBackgroundProperty);
            set => SetValue(CanvasBackgroundProperty, value);
        }
        private static readonly IBrush CheckerLight = new SolidColorBrush(Color.Parse("#575757"));
        private static readonly IBrush CheckerDark = new SolidColorBrush(Color.Parse("#3C3C3C"));
        private static readonly IPen PixelGrid = new Pen(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), 1);
        private static readonly IPen Border = new Pen(Brushes.Black, 1);
        private static readonly IPen AntsLight = new Pen(Brushes.White, 1);
        private static readonly IPen[] AntsDark = CreateAntPens();
        private static readonly IPen Ring = new Pen(new SolidColorBrush(Color.Parse("#dddddd")), 1);
        private static readonly IPen RingShadow = new Pen(new SolidColorBrush(Color.Parse("#202020")), 1);
        private static readonly IPen GradientOutline = new Pen(Brushes.Black, 3);
        private static readonly IPen GradientLine = new Pen(Brushes.White, 1);
        private static readonly IPen CurveGuide = new Pen(Brushes.White, 1, new DashStyle(new double[] { 4, 4 }, 0));

        private WriteableBitmap surface;
        private SD.Rectangle surfaceBounds;
        private WriteableBitmap editSurface;
        private SD.Rectangle editBounds;
        private double editFrameOriginalFraction;
        private (PointF Start, PointF End)? gradientGuide;
        private (PointF[] Points, bool Curve)? lineGuide;
        private SD.RectangleF? shapeGuide;
        private PointF? shapeGuideTail;
        private bool dirty = true;
        private bool fullRefreshPending = true;
        private Document surfaceDocument;
        private long surfaceRevision = -1;
        private bool surfaceSolo;
        private bool fitPending = true;
        private bool fitShrinkOnly;
        private Point pointer;
        private bool pointerInside;
        private readonly DispatcherTimer antTimer;
        private int antPhase;
        private GraphicsPath cachedOutline;
        private StreamGeometry selectionGeometry;
        private Matrix selectionTransform;
        private Matrix? selectionPreviewTransform;

        public DocumentView()
        {
            ClipToBounds = true;
            Focusable = true;
            antTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            antTimer.Tick += (_, _) =>
            {
                antPhase = (antPhase + 1) % AntsDark.Length;
                if (Document?.HasSel == true || SelectionPreview != null || SelectionPolygon != null) InvalidateVisual();
            };
        }

        public Document Document { get; set; }
        private bool showPixelGrid;
        internal bool ShowPixelGrid
        {
            get => showPixelGrid;
            set
            {
                if (showPixelGrid == value) return;
                showPixelGrid = value;
                InvalidateVisual();
            }
        }

        public double Zoom { get; private set; } = 1;
        public double PanX { get; set; }
        public double PanY { get; set; }
        public double BrushRadius { get; set; } = 6;
        public bool ShowBrushCursor { get; set; } = true;
        public (Rect Bounds, bool Ellipse)? SelectionPreview { get; set; }
        public PointF[] SelectionPolygon { get; set; }
        internal SD.PointF[] AreaPaintingPath { get; set; }
        internal SD.PointF? CloneSource { get; set; }
        internal Action<DrawingContext> RenderTextGuide { get; set; }
        internal Action<DrawingContext> RenderRulerGuide { get; set; }
        internal Action<DrawingContext> RenderWarpGuide { get; set; }
        internal Action<DrawingContext, Rect> RenderComicGuides { get; set; }
        internal Action<DrawingContext, Rect> RenderOnionSkin { get; set; }
        internal Action<DrawingContext, Rect> RenderOnionBackground { get; set; }
        internal Action<DrawingContext, Rect> RenderPaperPreview { get; set; }
        internal Action<DrawingContext, Rect> RenderVectorInkPreview { get; set; }
        internal Func<Document, bool> ShowOnlyActiveLayer { get; set; }
        private static readonly IPen CloneSourcePen = new Pen(Brushes.Red, 1);
        public event Action FitCompleted;

        public Rect ImageRect => Document == null ? default
            : new Rect(PanX, PanY, Document.W * Zoom, Document.H * Zoom);

        internal (double Zoom, double PanX, double PanY)? Viewport => fitPending ? null : (Zoom, PanX, PanY);

        internal void RestoreViewport((double Zoom, double PanX, double PanY) viewport)
        {
            fitPending = false;
            (Zoom, PanX, PanY) = viewport;
            InvalidateVisual();
        }

        public void Fit(bool shrinkOnly = false)
        {
            fitPending = true;
            fitShrinkOnly = shrinkOnly;
            InvalidateVisual();
        }

        public void Refresh()
        {
            fullRefreshPending = true;
            RefreshFromDocument();
        }

        // Only use when all pixel changes were registered with the document.
        internal void RefreshFromDocument()
        {
            dirty = true;
            InvalidateVisual();
        }

        public void RefreshCursor() => InvalidateVisual();

        internal void SetGradientGuide(PointF start, PointF end)
        {
            gradientGuide = (start, end);
            InvalidateVisual();
        }

        internal void SetLineGuide(PointF[] points, bool curve)
        {
            lineGuide = (points, curve);
            InvalidateVisual();
        }

        internal void SetShapeGuide(SD.RectangleF bounds, PointF? tail = null)
        {
            shapeGuide = bounds;
            shapeGuideTail = tail;
            InvalidateVisual();
        }

        // Keep the committed document mask intact while moving its visible outline.
        internal void SetSelectionTransformGuide(Matrix imageTransform, SD.RectangleF bounds)
        {
            selectionPreviewTransform = imageTransform;
            SetShapeGuide(bounds);
        }

        internal bool TryEditPreviewViewport(out SD.Rectangle bounds, out SD.Size size)
        {
            var image = ImageRect;
            var visible = new SD.Rectangle(0, 0, (int)Bounds.Width, (int)Bounds.Height);
            var imageBounds = SD.Rectangle.Round(new SD.RectangleF((float)image.X, (float)image.Y, (float)image.Width, (float)image.Height));
            return CanvasViewport.TryCreate(visible, imageBounds, Document.W, Document.H, 262144, out bounds, out size);
        }

        internal void SetEditFrame(SD.Bitmap image, SD.Rectangle bounds)
        {
            var size = new PixelSize(image.Width, image.Height);
            if (editSurface == null || editSurface.PixelSize != size)
            {
                editSurface?.Dispose();
                editSurface = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            }
            editBounds = bounds;
            editFrameOriginalFraction = 0;
            CopyToSurface(editSurface, image);
            InvalidateVisual();
        }

        // Comparing does not allocate a second preview or rebuild its pixels.
        internal void SetEditFrameWipe(double originalFraction)
        {
            if (editSurface == null || !double.IsFinite(originalFraction)) return;
            double clamped = Math.Clamp(originalFraction, 0.0, 1.0);
            if (editFrameOriginalFraction == clamped) return;
            editFrameOriginalFraction = clamped;
            InvalidateVisual();
        }

        internal void ClearEditFrame()
        {
            editSurface?.Dispose();
            editSurface = null;
            editFrameOriginalFraction = 0;
            gradientGuide = null;
            lineGuide = null;
            shapeGuide = null;
            shapeGuideTail = null;
            selectionPreviewTransform = null;
            InvalidateVisual();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            antTimer.Start();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            antTimer.Stop();
            base.OnDetachedFromVisualTree(e);
        }

        public void ZoomAt(Point screen, double factor)
        {
            if (Document == null) return;
            double old = Zoom;
            double next = Math.Clamp(old * factor, 0.02, 64);
            if (Math.Abs(next - old) < 1e-9) return;
            double ix = (screen.X - PanX) / old, iy = (screen.Y - PanY) / old;
            Zoom = next;
            PanX = screen.X - ix * next;
            PanY = screen.Y - iy * next;
            InvalidateVisual();
        }

        public void SetActualSize(Point center)
        {
            if (Document == null) return;
            double ix = (center.X - PanX) / Zoom, iy = (center.Y - PanY) / Zoom;
            Zoom = 1;
            PanX = center.X - ix;
            PanY = center.Y - iy;
            InvalidateVisual();
        }

        public PointF? ToImage(Point screen)
        {
            if (Document == null) return null;
            float x = (float)((screen.X - PanX) / Zoom);
            float y = (float)((screen.Y - PanY) / Zoom);
            if (x < 0 || y < 0 || x >= Document.W || y >= Document.H) return null;
            return new PointF(x, y);
        }

        public PointF ToImageUnclamped(Point screen) => Document == null ? default
            : new PointF((float)((screen.X - PanX) / Zoom), (float)((screen.Y - PanY) / Zoom));

        public void TrackPointer(Point screen, bool inside)
        {
            pointer = screen;
            pointerInside = inside;
            InvalidateVisual();
        }

        protected override void OnPointerEntered(PointerEventArgs e)
        {
            pointerInside = true;
            InvalidateVisual();
            base.OnPointerEntered(e);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            pointerInside = false;
            InvalidateVisual();
            base.OnPointerExited(e);
        }

        private void DrawPixelGrid(DrawingContext context, Rect image)
        {
            var clip = image.Intersect(new Rect(Bounds.Size));
            if (clip.Width <= 0 || clip.Height <= 0) return;
            int minX = Math.Max(0, (int)Math.Ceiling((clip.Left - PanX) / Zoom));
            int maxX = Math.Min(Document.W, (int)Math.Floor((clip.Right - PanX) / Zoom));
            int minY = Math.Max(0, (int)Math.Ceiling((clip.Top - PanY) / Zoom));
            int maxY = Math.Min(Document.H, (int)Math.Floor((clip.Bottom - PanY) / Zoom));
            for (int x = minX; x <= maxX; x++)
            {
                var screen = PanX + x * Zoom;
                context.DrawLine(PixelGrid, new Point(screen, clip.Top), new Point(screen, clip.Bottom));
            }
            for (int y = minY; y <= maxY; y++)
            {
                var screen = PanY + y * Zoom;
                context.DrawLine(PixelGrid, new Point(clip.Left, screen), new Point(clip.Right, screen));
            }
        }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(SurroundOverride ?? CanvasBackground, new Rect(Bounds.Size));
            if (Document == null) return;

            if (fitPending && Bounds.Width > 4 && Bounds.Height > 4)
            {
                fitPending = false;
                Zoom = Math.Clamp(Math.Min((Bounds.Width - 60) / Document.W, (Bounds.Height - 60) / Document.H), 0.02,
                    fitShrinkOnly ? 1 : 64);
                PanX = (Bounds.Width - Document.W * Zoom) / 2;
                PanY = (Bounds.Height - Document.H * Zoom) / 2;
                Dispatcher.UIThread.Post(() => FitCompleted?.Invoke());
            }

            var imageRect = ImageRect;
            DrawCheckerboard(context, imageRect);
            RenderOnionBackground?.Invoke(context, imageRect);
            if (TryGetSurfaceBounds(imageRect, out var window))
            {
                EnsureSurface(window);
                var target = new Rect(PanX + window.X * Zoom, PanY + window.Y * Zoom,
                    window.Width * Zoom, window.Height * Zoom);
                if (Zoom > 1.0 / Block || (long)window.Width * window.Height < OverviewThreshold ||
                    !DrawOverview(context, imageRect))
                    context.DrawImage(surface, target);
            }
            if (editSurface != null)
            {
                var bounds = editBounds;
                var destination = new Rect(PanX + bounds.X * Zoom, PanY + bounds.Y * Zoom, bounds.Width * Zoom, bounds.Height * Zoom);
                if (editFrameOriginalFraction < 1)
                {
                    var visible = destination.Intersect(new Rect(Bounds.Size));
                    if (visible.Width > 0 && visible.Height > 0)
                    {
                        double split = visible.X + visible.Width * editFrameOriginalFraction;
                        var after = new Rect(split, visible.Y, visible.Right - split, visible.Height);
                        // The processed frame is a full composite, including transparency, so
                        // repaint the checkerboard only on the revealed side before drawing it.
                        using (context.PushClip(after))
                        {
                            DrawCheckerboard(context, after, imageRect);
                            context.DrawImage(editSurface, destination);
                        }
                        if (editFrameOriginalFraction > 0)
                        {
                            var top = new Point(split, visible.Top);
                            var bottom = new Point(split, visible.Bottom);
                            context.DrawLine(GradientOutline, top, bottom);
                            context.DrawLine(GradientLine, top, bottom);
                        }
                    }
                }
            }
            RenderVectorInkPreview?.Invoke(context, imageRect);
            RenderOnionSkin?.Invoke(context, imageRect);
            RenderPaperPreview?.Invoke(context, imageRect);
            if (ShowPixelGrid && Zoom >= 8)
                DrawPixelGrid(context, imageRect);
            context.DrawRectangle(null, Border, imageRect);

            var outline = GetSelectionGeometry();
            if (outline != null) DrawAnts(context, outline);
            if (SelectionPreview is { } preview && preview.Bounds.Width > 0 && preview.Bounds.Height > 0)
            {
                var rect = preview.Bounds;
                var screen = new Rect(
                    PanX + rect.X * Zoom, PanY + rect.Y * Zoom, rect.Width * Zoom, rect.Height * Zoom);
                DrawAnts(context, preview.Ellipse ? new EllipseGeometry(screen) : new RectangleGeometry(screen));
            }
            if (SelectionPolygon is { Length: > 1 } polygon)
            {
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(ToScreen(polygon[0]), false);
                    for (int index = 1; index < polygon.Length; index++)
                        path.LineTo(ToScreen(polygon[index]));
                    path.EndFigure(true);
                }
                DrawAnts(context, geometry);
            }

            RenderComicGuides?.Invoke(context, imageRect);
            RenderRulerGuide?.Invoke(context);
            RenderWarpGuide?.Invoke(context);
            MainWindow.RenderAreaPaintingPath(this, context);
            if (CloneSource is { } source)
            {
                var cross = ToScreen(source);
                context.DrawLine(CloneSourcePen, new Point(cross.X - 6, cross.Y), new Point(cross.X + 6, cross.Y));
                context.DrawLine(CloneSourcePen, new Point(cross.X, cross.Y - 6), new Point(cross.X, cross.Y + 6));
            }
            RenderTextGuide?.Invoke(context);

            if (gradientGuide is { } guide)
            {
                var start = new Point(PanX + guide.Start.X * Zoom, PanY + guide.Start.Y * Zoom);
                var end = new Point(PanX + guide.End.X * Zoom, PanY + guide.End.Y * Zoom);
                context.DrawLine(GradientOutline, start, end);
                context.DrawLine(GradientLine, start, end);
                context.DrawEllipse(Brushes.Black, GradientLine, start, 4, 4);
                if (start != end) context.DrawEllipse(Brushes.Black, GradientLine, end, 4, 4);
            }
            if (lineGuide is { } line)
            {
                if (line.Curve)
                {
                    context.DrawLine(CurveGuide, ToScreen(line.Points[0]), ToScreen(line.Points[2]));
                    context.DrawLine(CurveGuide, ToScreen(line.Points[1]), ToScreen(line.Points[3]));
                }
                for (int index = 0; index < (line.Curve ? 4 : 2); index++)
                {
                    var handle = ToScreen(line.Points[index]);
                    context.DrawRectangle(Brushes.Black, GradientLine, new Rect(handle.X - 4, handle.Y - 4, 8, 8));
                }
            }
            if (shapeGuide is { } shape)
            {
                var rect = new Rect(ToScreen(shape.Location), new Size(shape.Width * Zoom, shape.Height * Zoom));
                if (rect.Width > 0 && rect.Height > 0)
                {
                    context.DrawRectangle(null, GradientOutline, rect);
                    context.DrawRectangle(null, CurveGuide, rect);
                }
                foreach (var handle in new[] { rect.TopLeft, rect.TopRight, rect.BottomRight, rect.BottomLeft })
                    context.DrawRectangle(Brushes.Black, GradientLine, new Rect(handle.X - 4, handle.Y - 4, 8, 8));
                if (shapeGuideTail is { } tip)
                    context.DrawEllipse(Brushes.Black, GradientLine, ToScreen(tip), 5, 5);
            }

            if (ShowBrushCursor && pointerInside && BrushRadius > 0 && imageRect.Contains(pointer))
            {
                double r = Math.Max(1.5, BrushRadius * Zoom);
                context.DrawEllipse(null, RingShadow, pointer, r + 0.5, r + 0.5);
                context.DrawEllipse(null, Ring, pointer, r, r);
            }
        }

        private Point ToScreen(PointF point) => new(PanX + point.X * Zoom, PanY + point.Y * Zoom);

        private StreamGeometry GetSelectionGeometry()
        {
            var outline = Document.Outline();
            bool changed = !ReferenceEquals(cachedOutline, outline);
            if (changed)
            {
                cachedOutline = outline;
                selectionGeometry = outline == null ? null : CreateSelectionGeometry(outline);
            }
            if (selectionGeometry == null) return null;

            var transform = (selectionPreviewTransform ?? Matrix.Identity) * Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(PanX, PanY);
            if (changed || transform != selectionTransform)
            {
                selectionTransform = transform;
                selectionGeometry.Transform = new MatrixTransform(transform);
            }
            return selectionGeometry;
        }

        private static StreamGeometry CreateSelectionGeometry(GraphicsPath outline)
        {
            // Document.Outline produces a separate open line figure for each boundary segment.
            var geometry = new StreamGeometry();
            using var context = geometry.Open();
            using var path = outline.Path.CreateRawIterator();
            Span<SKPoint> points = stackalloc SKPoint[4];
            SKPathVerb verb;
            while ((verb = path.Next(points)) != SKPathVerb.Done)
            {
                if (verb != SKPathVerb.Line) continue;
                context.BeginFigure(new Point(points[0].X, points[0].Y), isFilled: false);
                context.LineTo(new Point(points[1].X, points[1].Y));
                context.EndFigure(isClosed: false);
            }
            return geometry;
        }

        private static IPen[] CreateAntPens()
        {
            var pens = new IPen[8];
            for (int phase = 0; phase < pens.Length; phase++)
                pens[phase] = new Pen(Brushes.Black, 1, new DashStyle(new double[] { 4, 4 }, phase));
            return pens;
        }

        private void DrawAnts(DrawingContext context, Geometry geometry)
        {
            context.DrawGeometry(null, AntsLight, geometry);
            context.DrawGeometry(null, AntsDark[antPhase], geometry);
        }

        private static void DrawCheckerboard(DrawingContext context, Rect rect, Rect? anchor = null)
        {
            const double tile = 8;
            var origin = anchor ?? rect;
            int startX = (int)Math.Floor((rect.X - origin.X) / tile);
            int startY = (int)Math.Floor((rect.Y - origin.Y) / tile);
            int endX = (int)Math.Ceiling((rect.Right - origin.X) / tile);
            int endY = (int)Math.Ceiling((rect.Bottom - origin.Y) / tile);
            using (context.PushClip(rect))
            {
                if (Math.Ceiling(origin.Width / tile) * Math.Ceiling(origin.Height / tile) > 120_000)
                {
                    context.FillRectangle(CheckerDark, rect);
                    return;
                }
                for (int y = startY; y < endY; y++)
                    for (int x = startX; x < endX; x++)
                        context.FillRectangle(((x + y) & 1) == 0 ? CheckerLight : CheckerDark,
                            new Rect(origin.X + x * tile, origin.Y + y * tile, tile, tile));
            }
        }

        private bool TryGetSurfaceBounds(Rect image, out SD.Rectangle window)
        {
            window = new SD.Rectangle(0, 0, Document.W, Document.H);
            if (window.IsEmpty) return false;
            if (Zoom < 1 || ((long)Document.W * Document.H <= 16_777_216 &&
                Document.W <= 8192 && Document.H <= 8192)) return true;

            var visible = image.Intersect(new Rect(Bounds.Size));
            if (visible.Width <= 0 || visible.Height <= 0) return false;

            // At actual size and above, the display only needs the visible pixels. Keep
            // a margin for panning and for interpolation at the boundary of the crop.
            const int overscan = 128;
            var needed = SD.Rectangle.FromLTRB(
                Math.Max(0, (int)Math.Floor((visible.Left - PanX) / Zoom) - 2),
                Math.Max(0, (int)Math.Floor((visible.Top - PanY) / Zoom) - 2),
                Math.Min(Document.W, (int)Math.Ceiling((visible.Right - PanX) / Zoom) + 2),
                Math.Min(Document.H, (int)Math.Ceiling((visible.Bottom - PanY) / Zoom) + 2));
            if (surface != null && surfaceBounds != window &&
                window.Contains(surfaceBounds) && surfaceBounds.Contains(needed))
            {
                window = surfaceBounds;
                return true;
            }

            needed.Inflate(overscan, overscan);
            window.Intersect(needed);
            return !window.IsEmpty;
        }

        private const int Block = 4;
        // The 744 x 670 DIP sweep still saved ~30 ms of image drawing near
        // 10 MP visible. Keep smaller views on the ordinary surface.
        private const long OverviewThreshold = 10_000_000;
        private PixelSize overviewSourceSize;
        private WriteableBitmap overview;
        private SD.Rectangle pendingOverview;
        private bool repairInStrips;

        internal static bool UseOverview(Rect image, Size viewport, double zoom, double scaling)
        {
            // A complete block must still fit in one physical pixel. Count only
            // the source pixels inside the viewport, independent of overscan.
            if (zoom <= 0 || scaling <= 0 || zoom * scaling * Block > 1) return false;
            var visible = image.Intersect(new Rect(viewport));
            return visible.Width * visible.Height >= OverviewThreshold * zoom * zoom;
        }

        private bool DrawOverview(DrawingContext context, Rect image)
        {
            if (!UseOverview(image, Bounds.Size, Zoom, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1))
                return false;

            var size = surface.PixelSize;
            if (overview == null)
            {
                overview = new WriteableBitmap(new PixelSize((size.Width + Block - 1) / Block,
                    (size.Height + Block - 1) / Block), new Vector(96, 96),
                    PixelFormat.Bgra8888, AlphaFormat.Premul);
                overviewSourceSize = size;
                pendingOverview = surfaceBounds;
            }
            if (!pendingOverview.IsEmpty)
            {
                // A broad invalidation while zoomed in must not turn the first
                // wheel tick back into a synchronous full-image filter. Repair
                // a strip per active draw and show the current main surface
                // until every strip is valid. No timer or speculative redraw.
                var area = pendingOverview;
                if (repairInStrips && (long)area.Width * area.Height > OverviewThreshold)
                {
                    int rows = Math.Max(Block, (int)(OverviewThreshold / area.Width) / Block * Block);
                    area.Height = rows;
                    UpdateOverview(surface, overview, area);
                    pendingOverview = SD.Rectangle.FromLTRB(area.Left, area.Bottom, area.Right, pendingOverview.Bottom);
                    return false;
                }
                UpdateOverview(surface, overview, area);
                pendingOverview = default;
                repairInStrips = false;
            }
            context.DrawImage(overview, new Rect(0, 0, size.Width / (double)Block, size.Height / (double)Block), image);
            return true;
        }

        internal static unsafe void UpdateOverview(WriteableBitmap source, WriteableBitmap target, SD.Rectangle area)
        {
            using var input = source.Lock();
            using var output = target.Lock();
            if (!new SD.Rectangle(0, 0, input.Size.Width, input.Size.Height).Contains(area) ||
                output.Size.Width != (input.Size.Width + Block - 1) / Block ||
                output.Size.Height != (input.Size.Height + Block - 1) / Block)
                throw new ArgumentOutOfRangeException(nameof(area));

            var size = input.Size;
            var src = input.Address;
            var dst = output.Address;
            int stride = input.RowBytes, pitch = output.RowBytes;
            int first = area.Top / Block, end = (area.Bottom + Block - 1) / Block;
            if ((long)area.Width * area.Height >= 1_000_000)
                System.Threading.Tasks.Parallel.For(first, end, FilterRow);
            else
                for (int y = first; y < end; y++) FilterRow(y);

            void FilterRow(int y)
            {
                uint* row = (uint*)((byte*)dst + (long)y * pitch);
                int height = Math.Min(Block, size.Height - y * Block);
                for (int x = area.Left / Block; x * Block < area.Right; x++)
                {
                    int width = Math.Min(Block, size.Width - x * Block);
                    int count = width * height;
                    int b = 0, g = 0, r = 0, a = 0;
                    for (int j = 0; j < height; j++)
                    {
                        byte* p = (byte*)src + (long)(y * Block + j) * stride + x * Block * 4;
                        for (int i = 0; i < width; i++, p += 4)
                        {
                            int alpha = p[3];
                            b += p[0] * alpha;
                            g += p[1] * alpha;
                            r += p[2] * alpha;
                            a += alpha;
                        }
                    }
                    int divisor = count * 255;
                    row[x] = (uint)(((a + count / 2) / count << 24) |
                        ((r + divisor / 2) / divisor << 16) | ((g + divisor / 2) / divisor << 8) |
                        (b + divisor / 2) / divisor);
                }
            }
        }

        private void EnsureSurface(SD.Rectangle window)
        {
            bool solo = ShowOnlyActiveLayer?.Invoke(Document) == true;
            if (overview != null)
            {
                // Keep dirty coordinates before the main surface acknowledges them.
                // No overview pixel work or bitmap locks while zoomed in.
                if (!ReferenceEquals(Document, surfaceDocument) ||
                    Document.W != overviewSourceSize.Width || Document.H != overviewSourceSize.Height)
                    DisposeOverview();
                else if (fullRefreshPending || solo != surfaceSolo || surfaceRevision != Document.DisplayRevision)
                {
                    var damage = !fullRefreshPending && !solo && !surfaceSolo
                        ? Document.DisplayRegionSince(surfaceRevision) : null;
                    var changed = damage ?? new SD.Rectangle(0, 0, Document.W, Document.H);
                    pendingOverview = pendingOverview.IsEmpty ? changed : SD.Rectangle.Union(pendingOverview, changed);
                    repairInStrips = true;
                }
            }
            if (surface != null && window != surfaceBounds)
            {
                surface.Dispose();
                surface = null;
            }
            if (surface == null)
            {
                surface = new WriteableBitmap(new PixelSize(window.Width, window.Height), new Vector(96, 96),
                    PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                surfaceBounds = window;
                dirty = fullRefreshPending = true;
            }
            bool reuse = !fullRefreshPending && ReferenceEquals(Document, surfaceDocument) && solo == surfaceSolo;
            long revision = Document.DisplayRevision;
            if (reuse && (!dirty || surfaceRevision == revision))
            {
                dirty = false;
                return;
            }

            if (solo)
            {
                using var preview = CreateSoloLayerPreview(Document);
                CopyToSurfaceWindow(surface, preview, window, window);
            }
            else
            {
                SD.Rectangle area = reuse && Document.DisplayRegionSince(surfaceRevision) is { } region
                    ? SD.Rectangle.Intersect(window, region) : window;
                if (area.Width > 0 && area.Height > 0)
                    CopyToSurfaceWindow(surface, Document.Composite(), window, area);
            }
            Document.AcknowledgeDisplayRevision(revision);
            surfaceDocument = Document;
            surfaceRevision = revision;
            surfaceSolo = solo;
            dirty = fullRefreshPending = false;
        }

        internal static SD.Bitmap CreateSoloLayerPreview(Document document)
        {
            var layer = document.Active.View(document.Active.Bmp);
            layer.Visible = true;
            layer.Settings = layer.Settings with { Clipped = false };
            return Document.Compose(new[] { layer }, document.W, document.H);
        }

        internal static void CopyToSurface(WriteableBitmap target, SD.Bitmap source, SD.Rectangle? region = null)
        {
            var full = new SD.Rectangle(0, 0, source.Width, source.Height);
            CopyToSurfaceWindow(target, source, full, region ?? full);
        }

        private static unsafe void CopyToSurfaceWindow(WriteableBitmap target, SD.Bitmap source,
            SD.Rectangle window, SD.Rectangle area)
        {
            // Both surfaces carry straight BGRA bytes. A raw copy avoids an intermediate
            // int array without premultiplying or losing RGB in fully transparent pixels.
            var bounds = new SD.Rectangle(0, 0, source.Width, source.Height);
            if (!bounds.Contains(window) || !window.Contains(area) || area.Width <= 0 || area.Height <= 0)
                throw new ArgumentOutOfRangeException(nameof(area));
            int rowBytes = checked(area.Width * sizeof(int));
            int canvasRowBytes = checked(window.Width * sizeof(int));
            var pixels = source.LockBits(area, SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                using var frame = target.Lock();
                if (frame.Size.Width != window.Width || frame.Size.Height != window.Height ||
                    pixels.Width != area.Width || pixels.Height != area.Height ||
                    pixels.Scan0 == IntPtr.Zero || frame.Address == IntPtr.Zero ||
                    Math.Abs((long)pixels.Stride) < rowBytes || frame.RowBytes < canvasRowBytes)
                    throw new InvalidOperationException("Invalid canvas bitmap layout.");

                byte* destination = (byte*)frame.Address + (long)(area.Y - window.Y) * frame.RowBytes +
                    (long)(area.X - window.X) * sizeof(int);
                if (pixels.Stride == rowBytes && frame.RowBytes == rowBytes)
                {
                    long bytes = (long)rowBytes * area.Height;
                    Buffer.MemoryCopy((void*)pixels.Scan0, destination, bytes, bytes);
                    return;
                }

                for (int y = 0; y < area.Height; y++)
                    Buffer.MemoryCopy((byte*)pixels.Scan0 + (long)y * pixels.Stride,
                        destination + (long)y * frame.RowBytes, rowBytes, rowBytes);
            }
            finally { source.UnlockBits(pixels); }
        }

        private void DisposeOverview()
        {
            overview?.Dispose();
            overview = null;
            repairInStrips = false;
            pendingOverview = default;
        }

        public void DisposeSurface()
        {
            DisposeOverview();
            surface?.Dispose();
            surface = null;
            surfaceBounds = default;
            surfaceDocument = null;
        }
    }
}
