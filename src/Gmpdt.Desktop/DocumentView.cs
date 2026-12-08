// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using PointF = System.Drawing.PointF;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace PaintClone
{
    /// <summary>Zoomable, pannable canvas rendering the document composite.</summary>
    internal sealed class DocumentView : Control
    {
        private static readonly IBrush Backdrop = new SolidColorBrush(Color.Parse("#151515"));
        private static readonly IBrush CheckerLight = new SolidColorBrush(Color.Parse("#9a9a9a"));
        private static readonly IBrush CheckerDark = new SolidColorBrush(Color.Parse("#707070"));
        private static readonly IPen Border = new Pen(new SolidColorBrush(Color.Parse("#555555")), 1);
        private static readonly IPen AntsLight = new Pen(Brushes.White, 1, new DashStyle(new double[] { 4, 4 }, 0));
        private static readonly IPen AntsDark = new Pen(Brushes.Black, 1, new DashStyle(new double[] { 4, 4 }, 4));
        private static readonly IPen Ring = new Pen(new SolidColorBrush(Color.Parse("#dddddd")), 1);
        private static readonly IPen RingShadow = new Pen(new SolidColorBrush(Color.Parse("#202020")), 1);

        private WriteableBitmap surface;
        private bool dirty = true;
        private bool fitPending = true;
        private Point pointer;
        private bool pointerInside;

        public DocumentView()
        {
            ClipToBounds = true;
            Focusable = true;
        }

        public Document Document { get; set; }
        public double Zoom { get; private set; } = 1;
        public double PanX { get; set; }
        public double PanY { get; set; }
        public double BrushRadius { get; set; } = 6;
        public bool ShowBrushCursor { get; set; } = true;
        public Rect? SelectionPreview { get; set; }

        public Rect ImageRect => Document == null ? default
            : new Rect(PanX, PanY, Document.W * Zoom, Document.H * Zoom);

        public void Fit() { fitPending = true; InvalidateVisual(); }

        public void Refresh()
        {
            dirty = true;
            InvalidateVisual();
        }

        public void RefreshCursor() => InvalidateVisual();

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

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Backdrop, new Rect(Bounds.Size));
            if (Document == null) return;

            if (fitPending && Bounds.Width > 4 && Bounds.Height > 4)
            {
                fitPending = false;
                Zoom = Math.Clamp(Math.Min((Bounds.Width - 48) / Document.W, (Bounds.Height - 48) / Document.H), 0.02, 32);
                PanX = (Bounds.Width - Document.W * Zoom) / 2;
                PanY = (Bounds.Height - Document.H * Zoom) / 2;
            }

            var imageRect = ImageRect;
            DrawCheckerboard(context, imageRect);
            EnsureSurface();
            if (surface != null) context.DrawImage(surface, imageRect);
            context.DrawRectangle(null, Border, imageRect);

            var selection = SelectionPreview ?? SelectionBounds();
            if (selection is { } rect && rect.Width > 0 && rect.Height > 0)
            {
                var screen = new Rect(
                    PanX + rect.X * Zoom, PanY + rect.Y * Zoom, rect.Width * Zoom, rect.Height * Zoom);
                context.DrawRectangle(null, AntsDark, screen);
                context.DrawRectangle(null, AntsLight, screen.Deflate(1));
            }

            if (ShowBrushCursor && pointerInside && BrushRadius > 0 && imageRect.Contains(pointer))
            {
                double r = Math.Max(1.5, BrushRadius * Zoom);
                context.DrawEllipse(null, RingShadow, pointer, r + 0.5, r + 0.5);
                context.DrawEllipse(null, Ring, pointer, r, r);
            }
        }

        private Rect? SelectionBounds()
        {
            if (Document?.Mask == null) return null;
            var b = Document.SelBounds();
            return b.Width <= 0 ? null : new Rect(b.X, b.Y, b.Width, b.Height);
        }

        private static void DrawCheckerboard(DrawingContext context, Rect rect)
        {
            const double tile = 10;
            int tx = (int)Math.Ceiling(rect.Width / tile);
            int ty = (int)Math.Ceiling(rect.Height / tile);
            using (context.PushClip(rect))
            {
                if ((long)tx * ty > 120_000)
                {
                    context.FillRectangle(CheckerDark, rect);
                    return;
                }
                for (int y = 0; y < ty; y++)
                    for (int x = 0; x < tx; x++)
                        context.FillRectangle(((x + y) & 1) == 0 ? CheckerLight : CheckerDark,
                            new Rect(rect.X + x * tile, rect.Y + y * tile,
                                Math.Min(tile, rect.Right - (rect.X + x * tile)),
                                Math.Min(tile, rect.Bottom - (rect.Y + y * tile))));
            }
        }

        private void EnsureSurface()
        {
            if (Document == null || Document.W <= 0 || Document.H <= 0) return;
            if (surface != null && (surface.PixelSize.Width != Document.W || surface.PixelSize.Height != Document.H))
            {
                surface.Dispose();
                surface = null;
                dirty = true;
            }
            if (surface == null)
            {
                surface = new WriteableBitmap(new PixelSize(Document.W, Document.H), new Vector(96, 96),
                    PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                dirty = true;
            }
            if (!dirty) return;
            dirty = false;

            var composite = Document.Composite();
            var pixels = Px.Get(composite);
            using var frame = surface.Lock();
            int rowBytes = Document.W * 4;
            if (frame.RowBytes == rowBytes)
            {
                Marshal.Copy(pixels, 0, frame.Address, pixels.Length);
            }
            else
            {
                for (int y = 0; y < Document.H; y++)
                    Marshal.Copy(pixels, y * Document.W, IntPtr.Add(frame.Address, y * frame.RowBytes), Document.W);
            }
        }

        public void DisposeSurface()
        {
            surface?.Dispose();
            surface = null;
        }
    }
}
