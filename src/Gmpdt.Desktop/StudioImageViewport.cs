// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SD = System.Drawing;

namespace PaintClone;

/// <summary>Display-only raster preview with an independently transformable camera.</summary>
internal sealed class StudioImageViewport : Control
{
    private static readonly IBrush Surround = new SolidColorBrush(Color.Parse("#24262A"));
    private static readonly IBrush Paper = new SolidColorBrush(Color.Parse("#44474F"));
    private static readonly IPen LocatorShadow = new Pen(Brushes.Black, 3);
    private static readonly IPen Locator = new Pen(Brushes.Cyan, 1);
    private Bitmap image;
    private int imageWidth;
    private int imageHeight;
    private IPointer panPointer;
    private Point panStart;
    private Vector offsetStart;
    private Rect? viewportOutline;
    private Camera camera = Camera.Default;

    internal StudioImageViewport() => ClipToBounds = true;

    internal readonly record struct Camera(double Magnification, Vector Offset, int QuarterTurns, bool Mirrored)
    {
        public static Camera Default => new(1, default, 0, false);
    }

    internal Camera ViewCamera
    {
        get => camera;
        set { camera = value; InvalidateVisual(); }
    }

    internal Bitmap Preview => image;
    internal bool PixelClickEnabled { get; set; }
    internal event Action<int, int> PixelClicked;

    internal void ShowImage(Bitmap bitmap, int width, int height)
    {
        image = bitmap;
        imageWidth = width;
        imageHeight = height;
        InvalidateVisual();
    }

    internal void SetViewportOutline(Rect? outline)
    {
        if (outline == viewportOutline) return;
        viewportOutline = outline;
        InvalidateVisual();
    }

    internal void FitImage() => ViewCamera = camera with { Magnification = 1, Offset = default };
    internal void RotateClockwise() => ViewCamera = camera with { QuarterTurns = (camera.QuarterTurns + 1) % 4 };
    internal void Mirror() => ViewCamera = camera with { Mirrored = !camera.Mirrored };

    internal void ZoomImage(double multiplier) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), multiplier);

    private void ZoomAt(Point anchor, double multiplier)
    {
        double old = camera.Magnification;
        double next = Math.Clamp(old * multiplier, .125, 32);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2) + camera.Offset;
        ViewCamera = camera with
        {
            Magnification = next,
            Offset = camera.Offset + (anchor - center) * (1 - next / old),
        };
    }

    internal Matrix ImageTransform()
    {
        bool rotated = camera.QuarterTurns % 2 != 0;
        double w = Math.Max(1, rotated ? imageHeight : imageWidth);
        double h = Math.Max(1, rotated ? imageWidth : imageHeight);
        double fit = Math.Max(.00001, Math.Min(Bounds.Width / w, Bounds.Height / h));
        double scale = fit * camera.Magnification;
        return Matrix.CreateTranslation(-imageWidth / 2.0, -imageHeight / 2.0) *
            Matrix.CreateScale(camera.Mirrored ? -scale : scale, scale) *
            Matrix.CreateRotation(camera.QuarterTurns * Math.PI / 2) *
            Matrix.CreateTranslation(Bounds.Width / 2 + camera.Offset.X, Bounds.Height / 2 + camera.Offset.Y);
    }

    internal bool TryImagePixel(Point point, out int x, out int y)
    {
        x = y = -1;
        if (image == null || !ImageTransform().TryInvert(out var inverse)) return false;
        Point sample = inverse.Transform(point);
        if (sample.X < 0 || sample.Y < 0 || sample.X >= imageWidth || sample.Y >= imageHeight) return false;
        (x, y) = ((int)sample.X, (int)sample.Y);
        return true;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Surround, new Rect(Bounds.Size));
        if (image == null) return;
        var rect = new Rect(0, 0, imageWidth, imageHeight);
        var transform = ImageTransform();
        using (context.PushTransform(transform))
        {
            context.FillRectangle(Paper, rect);
            context.DrawImage(image, rect);
        }

        if (viewportOutline is not { } outline) return;
        var mapped = outline.Intersect(rect);
        if (mapped.Width <= 0 || mapped.Height <= 0) return;
        // Only right-angle rotations are allowed, so the AABB is the actual outline.
        var viewRect = mapped.TransformToAABB(transform);
        context.DrawRectangle(null, LocatorShadow, viewRect);
        context.DrawRectangle(null, Locator, viewRect);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (image == null || e.Delta.Y == 0) return;
        ZoomAt(e.GetPosition(this), Math.Pow(1.2, e.Delta.Y));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (image == null) return;
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed && PixelClickEnabled)
        {
            if (TryImagePixel(point.Position, out int x, out int y))
                PixelClicked?.Invoke(x, y);
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed) return;
        panPointer = e.Pointer;
        panStart = point.Position;
        offsetStart = camera.Offset;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer != panPointer) return;
        ViewCamera = camera with { Offset = offsetStart + (e.GetPosition(this) - panStart) };
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer != panPointer) return;
        panPointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == panPointer) panPointer = null;
        base.OnPointerCaptureLost(e);
    }

    internal static WriteableBitmap MakePreview(SD.Bitmap source, int maxEdge)
    {
        double ratio = Math.Min(1, (double)maxEdge / Math.Max(source.Width, source.Height));
        int width = Math.Max(1, (int)(source.Width * ratio));
        int height = Math.Max(1, (int)(source.Height * ratio));
        using var scaled = ratio == 1 ? null : Px.Make(width, height);
        if (scaled != null)
        {
            using var graphics = SD.Graphics.FromImage(scaled);
            graphics.CompositingMode = SD.Drawing2D.CompositingMode.SourceCopy;
            graphics.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBilinear;
            graphics.DrawImage(source, new SD.Rectangle(0, 0, width, height),
                0, 0, source.Width, source.Height, SD.GraphicsUnit.Pixel);
        }

        var rgba = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        try
        {
            var pixels = Px.Get(scaled ?? source);
            using var frame = rgba.Lock();
            for (int y = 0; y < height; y++)
                Marshal.Copy(pixels, y * width, IntPtr.Add(frame.Address, y * frame.RowBytes), width);
            return rgba;
        }
        catch { rgba.Dispose(); throw; }
    }
}
