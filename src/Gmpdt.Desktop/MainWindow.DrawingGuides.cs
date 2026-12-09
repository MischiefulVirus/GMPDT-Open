// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private const double ScaleThickness = 23;
    private static readonly IBrush ScaleBackground = new SolidColorBrush(Color.FromRgb(37, 37, 37));
    private static readonly IBrush ScaleForeground = new SolidColorBrush(Color.FromRgb(226, 226, 226));
    private static readonly Pen ScaleTicks = new(ScaleForeground, 1);
    private static readonly Pen OrthogonalGuidePen = new(new SolidColorBrush(Color.FromArgb(200, 62, 224, 211)), 1, DashStyle.Dash);
    private static readonly Pen PerspectiveGuidePen = new(new SolidColorBrush(Color.FromArgb(150, 250, 172, 78)), 1, DashStyle.Dash);
    private static readonly Pen GuidePreviewPen = new(new SolidColorBrush(Color.FromArgb(235, 162, 248, 238)), 1);
    private readonly ConditionalWeakTable<Document, CanvasDrawingGuides> placedDrawingGuides = new();
    private (CanvasGuideKind Kind, Document Document)? pendingDrawingGuide;
    private SD.PointF? pendingGuidePosition;
    private bool rulerScaleDialogOpen;

    internal CanvasDrawingGuides? ActiveDrawingGuides => doc == null ? null : placedDrawingGuides.GetValue(doc, static _ => new CanvasDrawingGuides());

    private DrawingRulerStroke? CreatePaintGuideStroke(SD.PointF down)
    {
        if (CurrentDrawingRuler.Kind != RulerKind.Off) return CreateDrawingRulerStroke(down);
        var document = doc;
        if (document == null) return null;
        return ActiveDrawingGuides?.Begin(down, view.Zoom, document.W, document.H) is { } projection
            ? new DrawingRulerStroke(rulerSettings, document.W, document.H, down, projection)
            : null;
    }

    private void InitializeDrawingGuides()
    {
        var menu = this.FindControl<MenuItem>("DrawingGuidesMenu")!;
        MenuItem Command(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }

        MenuItem Toggle(string header, Action<CanvasDrawingGuides, bool> set)
        {
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.CheckBox };
            item.Click += (_, _) =>
            {
                if (ActiveDrawingGuides is not { } guides) return;
                set(guides, item.IsChecked);
                view.InvalidateVisual();
            };
            menu.Items.Add(item);
            return item;
        }

        var placeHorizontal = Command("Place _Horizontal Guide", () => ArmDrawingGuide(CanvasGuideKind.Horizontal));
        var placeVertical = Command("Place _Vertical Guide", () => ArmDrawingGuide(CanvasGuideKind.Vertical));
        var placeVanishingPoint = Command("Place Vanishing _Point", () => ArmDrawingGuide(CanvasGuideKind.VanishingPoint));
        var remove = Command("_Remove Last Guide", () =>
        {
            if (ActiveDrawingGuides is not { Items.Count: > 0 } guides) return;
            CancelDrawingGuidePlacement();
            guides.Items.RemoveAt(guides.Items.Count - 1);
            view.InvalidateVisual();
        });
        var clear = Command("_Clear Guides", () =>
        {
            CancelDrawingGuidePlacement();
            if (ActiveDrawingGuides is { } guides)
            {
                guides.Items.Clear();
                guides.Curve = null;
                guides.Box = null;
                guides.Scene = null;
            }
            view.InvalidateVisual();
        });

        menu.Items.Add(new Separator());
        var show = Toggle("_Show Guides", (guides, value) =>
        {
            guides.Visible = value;
            if (!value) CancelDrawingGuidePlacement();
        });
        var snap = Toggle("_Snap Brush and Eraser", (guides, value) => guides.Snap = value);
        var rulers = Toggle("Show Canvas R_ulers", (guides, value) => guides.ShowScale = value);
        var units = new MenuItem { Header = "Ruler _Units…" };
        units.Click += async (_, _) => await ConfigureCanvasRuler();
        menu.Items.Add(units);
        InitializeBezierGuides(menu);
        InitializePerspectiveBoxGuides(menu);
        InitializePerspectiveScenes(menu);
        var presets = new MenuItem { Header = "Guide _Presets…" };
        AutomationProperties.SetName(presets, "Guide Presets");
        presets.Click += async (_, _) => await ShowDrawingGuideProfiles();
        menu.Items.Add(presets);
        menu.SubmenuOpened += (_, _) =>
        {
            var guides = ActiveDrawingGuides;
            placeHorizontal.IsEnabled = placeVertical.IsEnabled = guides is { Items.Count: < CanvasDrawingGuides.MaxGuides } && !HasCanvasDraft;
            placeVanishingPoint.IsEnabled = placeHorizontal.IsEnabled &&
                guides!.Items.FindAll(item => item.Kind == CanvasGuideKind.VanishingPoint).Count < CanvasDrawingGuides.MaxVanishingPoints;
            remove.IsEnabled = guides is { Items.Count: > 0 };
            clear.IsEnabled = remove.IsEnabled || guides?.Curve != null || guides?.Box != null || guides?.Scene != null;
            show.IsEnabled = snap.IsEnabled = rulers.IsEnabled = units.IsEnabled = presets.IsEnabled = guides != null;
            show.IsChecked = guides?.Visible == true;
            snap.IsChecked = guides?.Snap == true;
            rulers.IsChecked = guides?.ShowScale == true;
        };

        view.AddHandler(InputElement.PointerPressedEvent, OnDrawingGuidePointerPressed, RoutingStrategies.Tunnel);
        view.AddHandler(InputElement.PointerMovedEvent, OnDrawingGuidePointerMoved, RoutingStrategies.Tunnel);
        view.PointerExited += (_, _) =>
        {
            HandleBezierPointerExit();
            if (!pendingGuidePosition.HasValue) return;
            pendingGuidePosition = null;
            view.InvalidateVisual();
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && editingBezier != null)
            {
                CommitBezierEdit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && (pendingDrawingGuide != null || bezierInteractionDocument != null || perspectiveBoxMoveDocument != null))
            {
                CancelDrawingGuidePlacement();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }

    private void ArmDrawingGuide(CanvasGuideKind kind)
    {
        if (doc == null || HasCanvasDraft || ActiveDrawingGuides is not { } guides) return;
        CancelDrawingGuidePlacement();
        EndInteractions();
        guides.Visible = true;
        pendingDrawingGuide = (kind, doc);
        pendingGuidePosition = null;
        view.Focus();
        this.FindControl<TextBlock>("StatusLeft")!.Text = kind switch
        {
            CanvasGuideKind.Horizontal => "Click the canvas to place a horizontal guide (Esc cancels)",
            CanvasGuideKind.Vertical => "Click the canvas to place a vertical guide (Esc cancels)",
            _ => "Click to place a vanishing point (Esc cancels)",
        };
        view.InvalidateVisual();
    }

    private void CancelDrawingGuidePlacement()
    {
        bool canceledBezier = CancelBezierInteraction();
        bool canceledBox = CancelPerspectiveBoxMove();
        if (!pendingDrawingGuide.HasValue && !canceledBezier && !canceledBox) return;
        pendingDrawingGuide = null;
        pendingGuidePosition = null;
        UpdateStatus();
        view.InvalidateVisual();
    }

    private void OnDrawingGuidePointerMoved(object? sender, PointerEventArgs e)
    {
        if (HandlePerspectiveBoxMove(e) || HandleBezierGuideMove(e)) { e.Handled = true; return; }
        if (pendingDrawingGuide is not { } pending || pending.Document != doc) return;
        var at = e.GetPosition(view);
        SD.PointF? next = pending.Kind == CanvasGuideKind.VanishingPoint
            ? view.ToImageUnclamped(at)
            : view.ToImage(at);
        if (pendingGuidePosition == next) return;
        pendingGuidePosition = next;
        view.InvalidateVisual();
    }

    private void OnDrawingGuidePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (HandlePerspectiveBoxPress(e) || HandleBezierGuidePress(e)) { e.Handled = true; return; }
        if (doc == null || ActiveDrawingGuides is not { } guides) return;
        var point = e.GetPosition(view);
        var update = e.GetCurrentPoint(view).Properties.PointerUpdateKind;
        if (pendingDrawingGuide is { } pending)
        {
            if (pending.Document != doc || HasCanvasDraft)
            {
                CancelDrawingGuidePlacement();
                return;
            }
            if (update == PointerUpdateKind.RightButtonPressed)
            {
                CancelDrawingGuidePlacement();
                e.Handled = true;
                return;
            }
            if (update != PointerUpdateKind.LeftButtonPressed) return;
            SD.PointF? image = pending.Kind == CanvasGuideKind.VanishingPoint
                ? view.ToImageUnclamped(point)
                : view.ToImage(point);
            if (image is { } position)
            {
                guides.Add(pending.Kind, position);
                CancelDrawingGuidePlacement();
            }
            e.Handled = true;
            return;
        }

        if (!guides.ShowScale || update != PointerUpdateKind.LeftButtonPressed || HasCanvasDraft ||
            (point.X >= ScaleThickness && point.Y >= ScaleThickness)) return;

        // A click in a ruler places a line on the corresponding coordinate; don't
        // also paint behind the overlay. The corner has no axis.
        var rulerPoint = view.ToImageUnclamped(point);
        if (point.X >= ScaleThickness && rulerPoint.X >= 0 && rulerPoint.X < doc.W)
            guides.Visible |= guides.Add(CanvasGuideKind.Vertical, rulerPoint);
        else if (point.Y >= ScaleThickness && rulerPoint.Y >= 0 && rulerPoint.Y < doc.H)
            guides.Visible |= guides.Add(CanvasGuideKind.Horizontal, rulerPoint);

        view.InvalidateVisual();
        e.Handled = true;
    }

    internal async Task ConfigureCanvasRuler()
    {
        if (rulerScaleDialogOpen || windowClosed || ActiveDrawingGuides is not { } guides) return;
        var units = new ComboBox
        {
            ItemsSource = new[] { "Pixels", "Centimeters", "Inches" }, SelectedIndex = (int)guides.Unit, MinWidth = 180,
        };
        var ppi = RulerNumber((decimal)guides.Dpi, 1, 9600, "0.##");
        AutomationProperties.SetName(units, "Ruler units");
        AutomationProperties.SetName(ppi, "Pixels per inch");
        var defaults = new TextBlock
        {
            Text = "Pixels per inch applies only to this tab’s ruler display. It does not resample the image or change export settings.",
            TextWrapping = TextWrapping.Wrap,
        };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Children = { ok, cancel },
        };
        var dialog = new Window
        {
            Title = "Canvas ruler units", Width = 380, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 8,
                Children = { new TextBlock { Text = "Ruler units" }, units,
                    new TextBlock { Text = "Pixels per inch" }, ppi, defaults, buttons },
            },
        };
        ok.Click += (_, _) =>
        {
            if (units.SelectedIndex < 0 || ppi.Value is not { } dpi) return;
            dialog.Close(((CanvasRulerUnit)units.SelectedIndex, (double)dpi));
        };
        cancel.Click += (_, _) => dialog.Close();
        rulerScaleDialogOpen = true;
        try
        {
            var result = await dialog.ShowDialog<(CanvasRulerUnit Unit, double Dpi)?>(this);
            if (!windowClosed && result is { } value)
            {
                guides.Unit = value.Unit;
                guides.Dpi = Math.Clamp(value.Dpi, 1, 9600);
                guides.ShowScale = true;
                view.InvalidateVisual();
            }
        }
        finally { rulerScaleDialogOpen = false; }
    }

    private void RenderCanvasDrawingGuides(DrawingContext context)
    {
        if (view.Document is not { } document || ActiveDrawingGuides is not { } guides) return;
        var rect = view.ImageRect;
        if (guides.Visible)
        {
            using (context.PushClip(rect))
            {
                foreach (var guide in guides.Items)
                    RenderPlacedGuide(context, guide, document, false);
                RenderBezierCurve(context, guides);
                if (pendingDrawingGuide is { } pending && pending.Document == document && pendingGuidePosition is { } position)
                    RenderPlacedGuide(context, new CanvasGuide(pending.Kind, position), document, true);
            }

            RenderBezierHandles(context);

            // Off-canvas points are still visible if they are inside the viewport.
            foreach (var guide in guides.Items)
            {
                if (guide.Kind != CanvasGuideKind.VanishingPoint) continue;
                var point = RulerToView(guide.Position.X, guide.Position.Y);
                context.DrawEllipse(null, PerspectiveGuidePen, point, 5, 5);
            }
            if (pendingDrawingGuide is { Kind: CanvasGuideKind.VanishingPoint } placement &&
                placement.Document == document && pendingGuidePosition is { } next)
                context.DrawEllipse(null, GuidePreviewPen, RulerToView(next.X, next.Y), 5, 5);
        }

        RenderPerspectiveBoxGuide(context, document, guides);
        RenderPerspectiveScene(context, document, guides);

        if (!guides.ShowScale || view.Bounds.Width <= ScaleThickness || view.Bounds.Height <= ScaleThickness) return;
        var top = new Rect(ScaleThickness, 0, view.Bounds.Width - ScaleThickness, ScaleThickness);
        var left = new Rect(0, ScaleThickness, ScaleThickness, view.Bounds.Height - ScaleThickness);
        double pixelsPerUnit = guides.Unit switch
        {
            CanvasRulerUnit.Inches => guides.Dpi,
            CanvasRulerUnit.Centimeters => guides.Dpi / 2.54,
            _ => 1,
        };
        RenderCanvasScale(context, top, rect.X, rect.Right, pixelsPerUnit, guides.Unit == CanvasRulerUnit.Pixels, horizontal: true);
        RenderCanvasScale(context, left, rect.Y, rect.Bottom, pixelsPerUnit, guides.Unit == CanvasRulerUnit.Pixels, horizontal: false);
        context.FillRectangle(ScaleBackground, new Rect(0, 0, ScaleThickness, ScaleThickness));
        DrawScaleLabel(context, guides.Unit switch
        {
            CanvasRulerUnit.Inches => "in", CanvasRulerUnit.Centimeters => "cm", _ => "px",
        }, new Point(3, 5));
    }

    private void RenderPlacedGuide(DrawingContext context, CanvasGuide guide, Document document, bool preview)
    {
        var pos = guide.Position;
        if (guide.Kind == CanvasGuideKind.VanishingPoint)
        {
            var from = RulerToView(pos.X, pos.Y);
            var pen = preview ? GuidePreviewPen : PerspectiveGuidePen;
            for (int edge = 0; edge < 3; edge++)
            {
                var x = document.W * (edge / 2f);
                var y = document.H * (edge / 2f);
                context.DrawLine(pen, from, RulerToView(x, 0));
                context.DrawLine(pen, from, RulerToView(x, document.H));
                if (edge == 1)
                {
                    context.DrawLine(pen, from, RulerToView(0, y));
                    context.DrawLine(pen, from, RulerToView(document.W, y));
                }
            }
        }
        else if (guide.Kind == CanvasGuideKind.Horizontal && pos.Y >= 0 && pos.Y < document.H)
            context.DrawLine(preview ? GuidePreviewPen : OrthogonalGuidePen, RulerToView(0, pos.Y), RulerToView(document.W, pos.Y));
        else if (guide.Kind == CanvasGuideKind.Vertical && pos.X >= 0 && pos.X < document.W)
            context.DrawLine(preview ? GuidePreviewPen : OrthogonalGuidePen, RulerToView(pos.X, 0), RulerToView(pos.X, document.H));
    }

    private void RenderCanvasScale(DrawingContext context, Rect strip, double imageStart, double imageEnd,
        double pixelsPerUnit, bool pixels, bool horizontal)
    {
        using var clip = context.PushClip(strip);
        context.FillRectangle(ScaleBackground, strip);

        double screenPerUnit = pixelsPerUnit * view.Zoom;
        if (!double.IsFinite(screenPerUnit) || screenPerUnit <= 0) return;
        double minimumUnits = 48 / screenPerUnit;
        double order = Math.Pow(10, Math.Floor(Math.Log10(minimumUnits)));
        double interval = minimumUnits <= order ? order : minimumUnits <= 2 * order ? 2 * order :
            minimumUnits <= 5 * order ? 5 * order : 10 * order;
        if (pixels) interval = Math.Max(1, interval);
        double majorStep = interval * screenPerUnit;
        int minorCount = pixels && interval < 5 ? (int)interval : 5;
        double minorStep = majorStep / minorCount;
        double firstVisible = Math.Max(imageStart, horizontal ? strip.Left : strip.Top);
        double lastVisible = Math.Min(imageEnd, horizontal ? strip.Right : strip.Bottom);
        int start = Math.Max(0, (int)Math.Ceiling((firstVisible - imageStart) / minorStep));
        int end = (int)Math.Floor((lastVisible - imageStart) / minorStep);
        for (int index = start; index <= end; index++)
        {
            double offset = imageStart + index * minorStep;
            bool major = index % minorCount == 0;
            double from = ScaleThickness - (major ? 8 : 4);
            context.DrawLine(ScaleTicks, horizontal ? new Point(offset, from) : new Point(from, offset),
                horizontal ? new Point(offset, ScaleThickness) : new Point(ScaleThickness, offset));
            if (!major) continue;
            var label = (index * interval / minorCount).ToString("0.#####", CultureInfo.CurrentCulture);
            var location = horizontal ? new Point(offset + 2, 1) : new Point(12, offset + 2);
            if (horizontal)
                DrawScaleLabel(context, label, location);
            else
            {
                // Rotate Y labels so large image coordinates cannot consume the strip width.
                using var rotation = context.PushTransform(Matrix.CreateRotation(Math.PI / 2, location));
                DrawScaleLabel(context, label, new Point(location.X, location.Y));
            }
        }
    }

    private static void DrawScaleLabel(DrawingContext context, string value, Point origin) =>
        context.DrawText(new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default), 9, ScaleForeground), origin);
}
