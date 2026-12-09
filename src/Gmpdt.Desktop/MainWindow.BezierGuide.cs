// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly Pen BezierCurvePen = new(new SolidColorBrush(Color.FromRgb(240, 183, 252)), 1.5, DashStyle.Dash);
    private static readonly Pen BezierHandlePen = new(new SolidColorBrush(Color.FromRgb(193, 125, 216)), 1);
    private static readonly Pen BezierPlacementPen = new(new SolidColorBrush(Color.FromRgb(203, 157, 252)), 1, DashStyle.Dot);
    private readonly List<SD.PointF> bezierPlacement = new(4);
    private Document? bezierInteractionDocument;
    private BezierSnapGuide? editingBezier;
    private SD.PointF? bezierPendingPoint;
    private int bezierDragIndex = -1;
    private IPointer? bezierDragPointer;

    private void InitializeBezierGuides(MenuItem menu)
    {
        var curve = new MenuItem { Header = "_Bézier Snap Guide" };
        AutomationProperties.SetName(curve, "Bézier Snap Guide");
        menu.Items.Add(curve);
        var place = Command("Place Bézier Guide", ArmBezierPlacement);
        var edit = Command("Edit Bézier Handles", ArmBezierEdit);
        var apply = Command("Apply Handle Edits", CommitBezierEdit);
        var clear = Command("Remove Bézier Guide", () =>
        {
            CancelDrawingGuidePlacement();
            if (ActiveDrawingGuides is { } guides) guides.Curve = null;
            view.InvalidateVisual();
        });
        curve.Items.Add(new Separator());
        curve.Items.Add(new MenuItem { Header = "Session only · not saved in guide presets", IsEnabled = false });

        curve.SubmenuOpened += (_, _) =>
        {
            bool canEdit = doc != null && !HasCanvasDraft;
            place.IsEnabled = canEdit;
            edit.IsEnabled = canEdit && ActiveDrawingGuides?.Curve != null;
            clear.IsEnabled = doc != null && ActiveDrawingGuides?.Curve != null;
            apply.IsEnabled = canEdit && bezierInteractionDocument == doc && editingBezier is { IsUsable: true };
        };

        view.AddHandler(InputElement.PointerReleasedEvent, OnBezierGuidePointerReleased, RoutingStrategies.Tunnel);
        view.PointerCaptureLost += (_, e) =>
        {
            if (bezierDragPointer != e.Pointer) return;
            bezierDragPointer = null;
            bezierDragIndex = -1;
        };

        MenuItem Command(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            AutomationProperties.SetName(item, label);
            item.Click += (_, _) => action();
            curve.Items.Add(item);
            return item;
        }
    }

    private void ArmBezierPlacement()
    {
        if (doc == null || HasCanvasDraft || ActiveDrawingGuides is not { } guides) return;
        CancelDrawingGuidePlacement();
        EndInteractions();
        guides.Visible = true;
        bezierInteractionDocument = doc;
        view.Focus();
        UpdateBezierPlacementHint();
        view.InvalidateVisual();
    }

    private void ArmBezierEdit()
    {
        if (doc == null || HasCanvasDraft || ActiveDrawingGuides is not { Curve: { } saved } guides) return;
        CancelDrawingGuidePlacement();
        EndInteractions();
        guides.Visible = true;
        bezierInteractionDocument = doc;
        editingBezier = saved;
        view.Focus();
        this.FindControl<TextBlock>("StatusLeft")!.Text = "Drag a Bézier handle. Enter applies, Esc cancels.";
        view.InvalidateVisual();
    }

    private void UpdateBezierPlacementHint()
    {
        string point = bezierPlacement.Count switch
        {
            0 => "starting endpoint",
            1 => "first control point",
            2 => "second control point",
            _ => "ending endpoint",
        };
        this.FindControl<TextBlock>("StatusLeft")!.Text = $"Click the {point} for the Bézier guide (Esc cancels)";
    }

    private void CommitBezierEdit()
    {
        if (doc == null || bezierInteractionDocument != doc || ActiveDrawingGuides is not { } guides ||
            editingBezier is not { IsUsable: true } curve) return;
        guides.Curve = curve;
        CancelDrawingGuidePlacement();
    }

    private bool CancelBezierInteraction()
    {
        if (bezierInteractionDocument == null) return false;
        bezierInteractionDocument = null;
        bezierPlacement.Clear();
        bezierPendingPoint = null;
        editingBezier = null;
        EndBezierDrag();
        return true;
    }

    private void EndBezierDrag()
    {
        var pointer = bezierDragPointer;
        bezierDragPointer = null;
        bezierDragIndex = -1;
        if (pointer?.Captured == view) pointer.Capture(null);
    }

    private bool HandleBezierGuidePress(PointerPressedEventArgs e)
    {
        if (bezierInteractionDocument == null) return false;
        if (bezierInteractionDocument != doc || HasCanvasDraft)
        {
            CancelDrawingGuidePlacement();
            return false;
        }

        var point = e.GetPosition(view);
        var update = e.GetCurrentPoint(view).Properties.PointerUpdateKind;
        if (update == PointerUpdateKind.RightButtonPressed)
        {
            CancelDrawingGuidePlacement();
            return true;
        }
        if (update != PointerUpdateKind.LeftButtonPressed) return false;
        if (editingBezier is { } editing)
        {
            if (bezierDragPointer != null) return true;
            double bestDistance = 81;
            for (int i = 0; i < 4; i++)
            {
                var handle = editing[i];
                var screen = RulerToView(handle.X, handle.Y);
                double dx = point.X - screen.X, dy = point.Y - screen.Y;
                double distance = dx * dx + dy * dy;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bezierDragIndex = i;
            }
            if (bezierDragIndex >= 0)
            {
                bezierDragPointer = e.Pointer;
                e.Pointer.Capture(view);
            }
            return true;
        }

        if (view.ToImage(point) is { } image)
        {
            bezierPlacement.Add(image);
            if (bezierPlacement.Count == 4)
            {
                var guide = new BezierSnapGuide(bezierPlacement[0], bezierPlacement[1], bezierPlacement[2], bezierPlacement[3]);
                if (guide.IsUsable && ActiveDrawingGuides is { } guides) guides.Curve = guide;
                CancelDrawingGuidePlacement();
                return true;
            }
            UpdateBezierPlacementHint();
            view.InvalidateVisual();
        }
        return true;
    }

    private bool HandleBezierGuideMove(PointerEventArgs e)
    {
        if (bezierInteractionDocument == null || bezierInteractionDocument != doc) return false;
        if (editingBezier != null)
        {
            if (bezierDragPointer == e.Pointer) MoveBezierHandle(e.GetPosition(view));
        }
        else
        {
            var point = view.ToImage(e.GetPosition(view));
            if (point != bezierPendingPoint)
            {
                bezierPendingPoint = point;
                view.InvalidateVisual();
            }
        }
        return true;
    }

    private void MoveBezierHandle(Point screen)
    {
        if (editingBezier is not { } editing || bezierDragIndex < 0 || doc == null) return;
        var image = view.ToImageUnclamped(screen);
        if (!float.IsFinite(image.X) || !float.IsFinite(image.Y)) return;
        // Controls can extend past the canvas but cannot become arbitrarily large.
        var bounded = new SD.PointF(Math.Clamp(image.X, -doc.W * 4f, doc.W * 5f), Math.Clamp(image.Y, -doc.H * 4f, doc.H * 5f));
        editingBezier = editing.WithPoint(bezierDragIndex, bounded);
        view.InvalidateVisual();
    }

    private void OnBezierGuidePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (bezierDragPointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        if (bezierInteractionDocument == doc) MoveBezierHandle(e.GetPosition(view));
        EndBezierDrag();
        e.Handled = true;
    }

    private void HandleBezierPointerExit()
    {
        if (!bezierPendingPoint.HasValue) return;
        bezierPendingPoint = null;
        view.InvalidateVisual();
    }

    private void RenderBezierCurve(DrawingContext context, CanvasDrawingGuides state)
    {
        BezierSnapGuide? shown = bezierInteractionDocument == doc ? editingBezier ?? state.Curve : state.Curve;
        if (bezierInteractionDocument == doc && editingBezier == null && bezierPlacement.Count == 3 &&
            bezierPendingPoint is { } end)
            shown = new BezierSnapGuide(bezierPlacement[0], bezierPlacement[1], bezierPlacement[2], end);
        if (shown is not { IsUsable: true } curve) return;

        var graphics = new StreamGeometry();
        using (var writer = graphics.Open())
        {
            writer.BeginFigure(Screen(curve.Start), false);
            writer.CubicBezierTo(Screen(curve.Control1), Screen(curve.Control2), Screen(curve.End));
            writer.EndFigure(false);
        }
        context.DrawGeometry(null, BezierCurvePen, graphics);
    }

    private void RenderBezierHandles(DrawingContext context)
    {
        if (bezierInteractionDocument == null || bezierInteractionDocument != doc) return;
        if (editingBezier is { } editing)
        {
            context.DrawLine(BezierHandlePen, Screen(editing.Start), Screen(editing.Control1));
            context.DrawLine(BezierHandlePen, Screen(editing.End), Screen(editing.Control2));
            for (int index = 0; index < 4; index++)
                context.DrawEllipse(ScaleBackground, BezierHandlePen, Screen(editing[index]), 5, 5);
            return;
        }
        for (int i = 0; i < bezierPlacement.Count; i++)
        {
            var point = Screen(bezierPlacement[i]);
            context.DrawEllipse(ScaleBackground, BezierHandlePen, point, 4, 4);
            if (i > 0) context.DrawLine(BezierPlacementPen, Screen(bezierPlacement[i - 1]), point);
        }
        if (bezierPendingPoint is { } candidate)
        {
            var point = Screen(candidate);
            context.DrawEllipse(null, BezierHandlePen, point, 4, 4);
            if (bezierPlacement.Count > 0)
                context.DrawLine(BezierPlacementPen, Screen(bezierPlacement[^1]), point);
        }
    }

    private Point Screen(SD.PointF point) => RulerToView(point.X, point.Y);
}
