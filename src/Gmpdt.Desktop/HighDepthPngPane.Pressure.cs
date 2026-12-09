// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using Avalonia;
using Avalonia.Input;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private readonly Func<PenPressureSettings> getBrushPressure;
    private PenPressureSettings strokePressure;
    private float lastPressure = 1;

    private void StartBrushPressure(PointerPressedEventArgs e)
    {
        strokePressure = stroke != null && e.Pointer.Type == PointerType.Pen ? getBrushPressure() : default;
        lastPressure = strokePressure.Enabled ? e.GetCurrentPoint(preview).Properties.Pressure : 1;
    }

    private void DrawPressureSegment(HighDepthPng.PaintStroke active, Point from, Point to, float nextPressure)
    {
        // Match the ordinary pane's pressure curve and minimum width, without
        // sending the stroke or its alpha through the 8-bit display raster.
        active.DrawSegment(from.X, from.Y, to.X, to.Y, DynamicsAt(lastPressure), DynamicsAt(nextPressure));
        lastPressure = nextPressure;
    }

    private (double Width, double Opacity) DynamicsAt(float raw)
    {
        double mapped = strokePressure.Map(raw);
        return (strokePressure.Size ? .05 + .95 * mapped : 1, strokePressure.Opacity ? mapped : 1);
    }
}
