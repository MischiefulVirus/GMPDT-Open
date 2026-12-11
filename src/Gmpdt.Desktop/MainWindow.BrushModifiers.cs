// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace PaintClone;

public sealed partial class MainWindow
{
    private IPointer brushSizeDragPointer;
    private double brushSizeDragStartX;
    private decimal brushSizeDragStartValue;

    private bool TryBeginBrushModifier(PointerPressedEventArgs e, Point point, PointerUpdateKind update)
    {
        // Only exact Alt with a mouse on a regular raster tool. Preserve pen,
        // mask, draft, vector ink, and Pencil's alternate right-button behavior.
        if (e.KeyModifiers != KeyModifiers.Alt || e.Pointer.Type != PointerType.Mouse ||
            tool is not (PaintTool.Brush or PaintTool.Pencil) || painting || selecting ||
            HasCanvasDraft || EditingLayerMask || InkWidthPicker || EditableInkBrush ||
            view.ToImage(point) is not { } hit)
            return false;

        if (update == PointerUpdateKind.LeftButtonPressed)
        {
            view.Focus();
            SampleColor(hit);
            return true;
        }
        if (tool != PaintTool.Brush || update != PointerUpdateKind.RightButtonPressed)
            return false;

        view.Focus();
        brushSizeDragStartValue = this.FindControl<NumericUpDown>("BrushSize").Value ?? (decimal)brushSize;
        brushSizeDragStartX = point.X;
        brushSizeDragPointer = e.Pointer;
        e.PreventGestureRecognition();
        e.Pointer.Capture(view);
        return true;
    }

    private void MoveBrushSizeDrag(Point point) =>
        SetBrushSizeDragValue(brushSizeDragStartValue + (decimal)Math.Round((point.X - brushSizeDragStartX) / 2));

    private void SetBrushSizeDragValue(decimal value)
    {
        var size = this.FindControl<NumericUpDown>("BrushSize");
        size.Value = Math.Clamp(value, size.Minimum, size.Maximum);
    }

    private void EndBrushSizeDrag()
    {
        var pointer = brushSizeDragPointer;
        brushSizeDragPointer = null;
        if (pointer != null && pointer.Captured == view)
            pointer.Capture(null);
    }
}
