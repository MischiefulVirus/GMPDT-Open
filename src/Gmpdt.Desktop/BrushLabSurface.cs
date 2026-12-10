// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SD = System.Drawing;

namespace PaintClone;

/// <summary>A private paint buffer, never a document layer or history target.</summary>
internal sealed class BrushLabSurface : Control, IDisposable
{
    private static readonly IBrush Paper = new SolidColorBrush(Color.Parse("#F5F2EB"));
    private static readonly SD.Color Ink = SD.Color.FromArgb(31, 44, 57);
    private static readonly SD.Color SecondaryInk = SD.Color.FromArgb(36, 136, 148);
    private readonly int pixelWidth, pixelHeight;
    private readonly bool interactive;
    private SD.Bitmap pixels;
    private WriteableBitmap surface;
    private BrushPresetRaster stroke;
    private BrushDwellTimer dwell;
    private IPointer strokePointer;
    private BrushPreset preset;
    private PenPressureSettings pressure;
    private double diameter, hardness;
    private SD.PointF previous, filtered;
    private float speed, lastPressure;
    private ulong previousTimestamp;

    internal BrushLabSurface(int width, int height, bool interactive)
    {
        pixelWidth = width;
        pixelHeight = height;
        this.interactive = interactive;
        Height = height;
        ClipToBounds = true;
        Focusable = interactive;
        AutomationProperties.SetName(this, interactive ? "Brush stroke test pad" : "Live brush sample");
        pixels = new SD.Bitmap(width, height);
        surface = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        if (interactive) Clear();
    }

    internal float MousePressure { get; set; } = 1;

    internal void Configure(BrushPreset brush, PenPressureSettings settings, double size, double edgeHardness)
    {
        bool hadStroke = stroke != null;
        FinishStroke();
        if (interactive && hadStroke) Refresh();
        preset = brush;
        pressure = settings;
        diameter = Math.Clamp(size, .25, Math.Min(96, pixelHeight * .62));
        hardness = Math.Clamp(edgeHardness, 0, 100);
        if (!interactive) DrawSample();
    }

    internal void Clear()
    {
        if (pixels == null) return;
        FinishStroke();
        using (var graphics = SD.Graphics.FromImage(pixels))
            graphics.Clear(SD.Color.Transparent);
        Refresh();
    }

    internal void AddWetSwatches()
    {
        if (pixels == null) return;
        FinishStroke();
        PaintWetSwatches();
        Refresh();
    }

    private void PaintWetSwatches()
    {
        using var graphics = SD.Graphics.FromImage(pixels);
        using var peach = new SD.SolidBrush(SD.Color.FromArgb(255, 202, 171));
        using var mauve = new SD.SolidBrush(SD.Color.FromArgb(202, 169, 212));
        graphics.FillRectangle(peach, pixelWidth * .20f, pixelHeight * .20f, pixelWidth * .12f, pixelHeight * .60f);
        graphics.FillRectangle(mauve, pixelWidth * .58f, pixelHeight * .20f, pixelWidth * .12f, pixelHeight * .60f);
    }

    internal int[] ReadPixels() => Px.Get(pixels);

    private BrushPresetRaster CreateRaster() => new(pixels, pixelWidth, pixelHeight, preset,
        Ink, SecondaryInk, diameter, hardness, opacity: 1, antialias: true, pressure: pressure, usePresetPressure: true);

    private void DrawSample()
    {
        Clear();
        if (preset.Advanced?.WetPigment != null &&
            !(preset.Advanced.RepeatRibbon && preset.Materials is { Length: > 0 }))
            PaintWetSwatches();
        var sample = CreateRaster();
        const int steps = 56;
        for (int i = 0; i <= steps; ++i)
        {
            float t = i / (float)steps;
            float x = diameterMargin() + (pixelWidth - 2 * diameterMargin()) * t;
            float y = pixelHeight * (.49f + .195f * MathF.Sin(t * 2 * MathF.PI));
            float p = .2f + .8f * MathF.Sin(t * MathF.PI);
            sample.Add(new SD.PointF(x, y), p, t);
            if (i == steps / 2 && sample.UsesInkDwell) sample.ApplyInkDwell(sample.InkDwellLimit);
        }
        sample.Finish();
        Refresh();

        float diameterMargin() => Math.Max(24f, (float)diameter * .65f);
    }

    private void Refresh()
    {
        if (pixels == null || surface == null) return;
        var source = Px.Get(pixels);
        using var frame = surface.Lock();
        if (frame.RowBytes == pixelWidth * 4)
            Marshal.Copy(source, 0, frame.Address, source.Length);
        else
            for (int y = 0; y < pixelHeight; ++y)
                Marshal.Copy(source, y * pixelWidth, IntPtr.Add(frame.Address, y * frame.RowBytes), pixelWidth);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var target = new Rect(Bounds.Size);
        context.FillRectangle(Paper, target);
        if (surface != null)
            context.DrawImage(surface, new Rect(0, 0, pixelWidth, pixelHeight), target);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!interactive || pixels == null || preset == null || strokePointer != null ||
            !e.Properties.IsLeftButtonPressed ||
            (e.Pointer.Type == PointerType.Pen && e.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)) return;
        if (e.Pointer.Type == PointerType.Pen) e.PreventGestureRecognition();
        Focus();
        var point = ToImage(e.GetPosition(this));
        stroke = CreateRaster();
        strokePointer = e.Pointer;
        strokePointer.Capture(this);
        previous = filtered = point;
        previousTimestamp = e.Timestamp;
        speed = 0;
        lastPressure = e.Pointer.Type == PointerType.Pen ? e.Properties.Pressure : MousePressure;
        stroke.Add(point, lastPressure, 0);
        if (stroke.UsesInkDwell)
            dwell = new BrushDwellTimer(point, stroke.InkDwellLimit, elapsed =>
            {
                if (stroke?.ApplyInkDwell(elapsed) == true) Refresh();
            });
        Refresh();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (stroke == null || e.Pointer != strokePointer) return;
        double elapsed = e.Timestamp > previousTimestamp ? e.Timestamp - previousTimestamp : 0;
        if (e.Pointer.Type == PointerType.Pen)
        {
            // A move can contain a whole curve. Avalonia includes the endpoint
            // once and gives the batch one timestamp rather than timing each point.
            var samples = e.GetIntermediatePoints(this);
            double interval = elapsed / samples.Count;
            foreach (var sample in samples)
                AddMoveSample(sample.Position, sample.Properties.Pressure, interval);
        }
        else
        {
            AddMoveSample(e.GetPosition(this), MousePressure, elapsed);
        }
        previousTimestamp = Math.Max(previousTimestamp, e.Timestamp);
        Refresh();
        e.Handled = true;
    }

    private void AddMoveSample(Point position, float samplePressure, double elapsed)
    {
        var point = ToImage(position);
        if (elapsed > 0 && point != previous)
        {
            float dx = point.X - previous.X, dy = point.Y - previous.Y;
            float relative = Math.Clamp(MathF.Sqrt(dx * dx + dy * dy) / (float)Math.Max(8, elapsed), 0, 1);
            speed = speed * .4f + relative * .6f;
        }
        lastPressure = samplePressure;
        filtered = MainWindow.BrushFilterPoint(filtered, point, preset, smoothing: true);
        stroke.Add(filtered, lastPressure, speed);
        dwell?.Observe(point);
        previous = point;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (stroke == null || e.Pointer != strokePointer ||
            (e.Pointer.Type == PointerType.Pen && e.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)) return;
        var point = ToImage(e.GetPosition(this));
        if (point != filtered) stroke.Add(point, lastPressure, speed);
        FinishStroke();
        Refresh();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer != strokePointer) return;
        FinishStroke();
        Refresh();
    }

    private SD.PointF ToImage(Point point) => new(
        (float)Math.Clamp(point.X * pixelWidth / Math.Max(1, Bounds.Width), 0, pixelWidth - 1),
        (float)Math.Clamp(point.Y * pixelHeight / Math.Max(1, Bounds.Height), 0, pixelHeight - 1));

    private void FinishStroke()
    {
        dwell?.Stop();
        dwell = null;
        var current = stroke;
        var pointer = strokePointer;
        stroke = null;
        strokePointer = null;
        current?.Finish();
        if (pointer?.Captured == this) pointer.Capture(null);
    }

    public void Dispose()
    {
        FinishStroke();
        surface?.Dispose();
        pixels?.Dispose();
        surface = null;
        pixels = null;
    }
}
