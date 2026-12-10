// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private const double MinimumPrecisionZoom = 0.001;
    private const double MaximumPrecisionZoom = 16;
    private ScrollViewer? precisionViewport;
    private PrecisionCanvasBackdrop? precisionSurround;
    private NumericUpDown? precisionZoomPercent;
    private Button? precisionFitButton;
    private bool precisionFit = true;
    private double precisionManualZoom = 1;
    private bool synchronizingPrecisionZoom;
    private bool precisionViewportLayoutQueued;
    private Vector precisionSavedOffset;
    private Vector? precisionPendingOffset;

    private Control CreatePrecisionZoomControls()
    {
        precisionZoomPercent = Number("Precision zoom percentage", .1m, 1600, 100, 25, "0.##");
        precisionZoomPercent.MinWidth = 78;
        ToolTip.SetTip(precisionZoomPercent, "Display zoom only. Ctrl+wheel also zooms; scrolling does not change stored pixels.");
        precisionZoomPercent.ValueChanged += (_, args) =>
        {
            if (synchronizingPrecisionZoom || IsBusy || args.NewValue is not { } level) return;
            SetPrecisionManualZoom((double)level / 100);
        };
        precisionFitButton = new Button { Content = "Fit" };
        AutomationProperties.SetName(precisionFitButton, "Fit precision canvas");
        precisionFitButton.Click += (_, _) =>
        {
            if (closed || IsBusy || Png == null) return;
            precisionFit = true;
            precisionSavedOffset = default;
            precisionPendingOffset = default(Vector);
            UpdatePrecisionViewportGeometry();
            QueuePrecisionViewportLayout();
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { Labeled("Zoom %", precisionZoomPercent), precisionFitButton },
        };
    }

    private Control CreatePrecisionViewport(CanvasSurroundMenu? surroundMenu)
    {
        var viewer = new ScrollViewer
        {
            Content = CreatePrecisionSelectionSurface(),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        precisionViewport = viewer;
        AutomationProperties.SetName(viewer, "Precision canvas viewport");
        viewer.ScrollChanged += (_, e) =>
        {
            precisionSurround?.InvalidateVisual();
            if (viewer.IsAttachedToVisualTree() && precisionPendingOffset == null && !precisionFit)
                precisionSavedOffset = viewer.Offset;
            if (precisionFit && (e.ViewportDelta.X != 0 || e.ViewportDelta.Y != 0))
                QueuePrecisionViewportLayout();
        };
        viewer.SizeChanged += (_, _) =>
        {
            if (precisionFit) QueuePrecisionViewportLayout();
        };
        viewer.AttachedToVisualTree += (_, _) =>
        {
            precisionPendingOffset = precisionFit ? default(Vector) : precisionSavedOffset;
            QueuePrecisionViewportLayout();
        };
        viewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPrecisionViewportWheel, RoutingStrategies.Tunnel);
        if (surroundMenu == null) return viewer;

        var surrounding = new PrecisionCanvasBackdrop(preview)
        {
            Name = "PrecisionCanvasSurround", Child = viewer,
            ClipToBounds = true,
        };
        preview.SizeChanged += (_, _) => surrounding.InvalidateVisual();
        precisionSurround = surrounding;
        ApplyCanvasSurround(surroundMenu.BrushOverride);
        surroundMenu.Attach(surrounding, point =>
        {
            if (closed || IsBusy || project == null || HasActiveStroke || HasPrecisionSelectionGesture ||
                HasPrecisionPolygonDraft || HasGradientGesture || !new Rect(viewer.Viewport).Contains(point)) return null;
            var origin = preview.TranslatePoint(default, surrounding);
            return origin is { } topLeft && !new Rect(topLeft, preview.Bounds.Size).Contains(point) ? project : null;
        });
        return surrounding;
    }

    internal void ApplyCanvasSurround(IBrush? brush)
    {
        precisionSurround?.SetSurround(brush);
    }

    private void OnPrecisionViewportWheel(object? sender, PointerWheelEventArgs e)
    {
        if (HasActiveStroke || HasPrecisionSelectionGesture || HasGradientGesture)
        {
            e.Handled = true; // Keep the mapping fixed until the pointer is released.
            return;
        }
        if (closed || IsBusy || precisionViewport == null || Png == null ||
            (e.KeyModifiers & KeyModifiers.Control) == 0 || e.Delta.Y == 0) return;
        SetPrecisionManualZoom(EffectivePrecisionZoom() * Math.Pow(1.2, e.Delta.Y), e.GetPosition(precisionViewport));
        e.Handled = true;
    }

    private void ResetPrecisionViewport()
    {
        precisionFit = true;
        precisionManualZoom = 1;
        precisionSavedOffset = default;
        precisionPendingOffset = default(Vector);
        QueuePrecisionViewportLayout();
    }

    private void RefreshPrecisionViewportTools()
    {
        bool enabled = !closed && !IsBusy && Png != null;
        if (precisionZoomPercent != null) precisionZoomPercent.IsEnabled = enabled;
        if (precisionFitButton != null) precisionFitButton.IsEnabled = enabled;
    }

    private double EffectivePrecisionZoom()
    {
        if (Png is not { } image) return 1;
        if (!precisionFit) return precisionManualZoom;
        var viewport = precisionViewport?.Viewport ?? default;
        // The original single-pixel display size and bounded preview are
        // still the upper limits when fitting; shrink for small windows.
        double width = viewport.Width > 0 ? Math.Min(viewport.Width, 760) : 760;
        double height = viewport.Height > 0 ? Math.Min(viewport.Height, 510) : 510;
        return Math.Min(1, Math.Min(width / image.Width, height / image.Height));
    }

    private void UpdatePrecisionViewportGeometry()
    {
        if (Png is not { } image) return;
        double level = EffectivePrecisionZoom();
        double width = image.Width * level;
        double height = image.Height * level;
        if (preview.Width != width) preview.Width = width;
        if (preview.Height != height) preview.Height = height;
        if (precisionZoomPercent is { } field)
        {
            // Report a fitted sub-0.1% view correctly despite clamping manual
            // input to a small, positive minimum.
            decimal percent = (decimal)Math.Round(level * 100, 2);
            synchronizingPrecisionZoom = true;
            try
            {
                field.Minimum = precisionFit ? Math.Min(.1m, percent) : .1m;
                if (field.Value != percent) field.Value = percent;
            }
            finally { synchronizingPrecisionZoom = false; }
        }
    }

    private void SetPrecisionManualZoom(double requested, Point? pointer = null)
    {
        if (Png == null || precisionViewport is not { } viewer || IsBusy ||
            !double.IsFinite(requested)) return;

        double old = EffectivePrecisionZoom();
        if (old <= 0) return;
        double next = Math.Clamp(requested, MinimumPrecisionZoom, MaximumPrecisionZoom);
        var pivot = pointer ?? new Point(viewer.Viewport.Width / 2, viewer.Viewport.Height / 2);
        double factor = next / old;
        Vector offset = precisionPendingOffset ?? viewer.Offset;
        precisionPendingOffset = new Vector(
            (offset.X + pivot.X) * factor - pivot.X,
            (offset.Y + pivot.Y) * factor - pivot.Y);
        precisionFit = false;
        precisionManualZoom = next;
        UpdatePrecisionViewportGeometry();
        QueuePrecisionViewportLayout();
    }

    private void QueuePrecisionViewportLayout()
    {
        if (precisionViewportLayoutQueued || precisionViewport == null) return;
        precisionViewportLayoutQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            precisionViewportLayoutQueued = false;
            if (closed || precisionViewport is not { } viewer || !viewer.IsAttachedToVisualTree()) return;
            UpdatePrecisionViewportGeometry();
            if (precisionPendingOffset is not { } wanted) return;
            viewer.UpdateLayout();
            if (!viewer.IsAttachedToVisualTree()) return;
            var extent = viewer.Extent;
            var viewport = viewer.Viewport;
            viewer.Offset = new Vector(
                Math.Clamp(wanted.X, 0, Math.Max(0, extent.Width - viewport.Width)),
                Math.Clamp(wanted.Y, 0, Math.Max(0, extent.Height - viewport.Height)));
            precisionSavedOffset = viewer.Offset;
            precisionPendingOffset = null;
        }, DispatcherPriority.Loaded);
    }
}
