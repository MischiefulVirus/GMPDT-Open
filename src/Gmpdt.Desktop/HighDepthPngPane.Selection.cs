// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private const string RectangleSelectionMode = "Select rectangle";
    private PrecisionSelection? activeSelection;
    private (int Width, int Height) selectionCanvas;
    private IPointer? selectionPointer;
    private Point selectionAnchor;
    private Rect? selectionDraft;
    private SelMode selectionOperation;
    private PrecisionSelectionOverlay? selectionOverlay;
    private StackPanel? selectionTools;
    private NumericUpDown? selectionFeather;
    private Button? clearPrecisionSelection, invertPrecisionSelection;
    private TextBlock? selectionLabel;

    private bool IsPrecisionSelectionMode => Equals(mode.SelectedItem, RectangleSelectionMode);
    private bool HasPrecisionSelectionGesture => selectionPointer != null;

    private Control CreatePrecisionSelectionControls()
    {
        selectionFeather = Number("Precision selection feather", 0, 64, 0, .25m, "0.##");
        selectionFeather.MinWidth = 61;
        ToolTip.SetTip(selectionFeather, "Soften the selection boundary by this many image pixels (0 for a hard edge).");
        clearPrecisionSelection = new Button { Content = "Clear Selection" };
        invertPrecisionSelection = new Button { Content = "Invert" };
        AutomationProperties.SetName(clearPrecisionSelection, "Precision clear selection");
        AutomationProperties.SetName(invertPrecisionSelection, "Precision invert selection");
        selectionLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(selectionLabel, "Precision selection status");
        selectionTools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                Labeled("Feather", selectionFeather), clearPrecisionSelection,
                invertPrecisionSelection, selectionLabel,
            },
        };
        ToolTip.SetTip(selectionTools, "Drag a rectangle; Shift adds, Alt subtracts, and Shift+Alt keeps only the overlap.");
        clearPrecisionSelection.Click += (_, _) => ResetPrecisionSelection();
        invertPrecisionSelection.Click += (_, _) =>
        {
            if (!busy && !HasActiveStroke && !HasPrecisionSelectionGesture && activeSelection is { } selection)
                SetPrecisionSelection(selection.Invert(), selectionCanvas.Width, selectionCanvas.Height);
        };
        KeyDown += OnPrecisionSelectionKeyDown;
        RefreshPrecisionSelectionTools();
        return selectionTools;
    }

    private Control CreatePrecisionSelectionSurface()
    {
        selectionOverlay = new PrecisionSelectionOverlay { IsHitTestVisible = false };
        gradientGuide = new GradientGuide { IsHitTestVisible = false };
        return new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { preview, selectionOverlay, gradientGuide, CreatePrecisionPolygonGuide() },
        };
    }

    private void OnPrecisionSelectionKeyDown(object? sender, KeyEventArgs e)
    {
        // The polygon tunnel handler cancels a draft without clearing the last
        // committed selection. This handler only owns the ordinary clear gesture.
        if (e.Handled || HasPrecisionPolygonDraft || e.Source is TextBox || busy || HasActiveStroke) return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && HasPrecisionSelectionGesture)
        {
            CancelPrecisionSelectionGesture();
            e.Handled = true;
        }
        else if (activeSelection != null &&
            ((e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) ||
             (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Control)))
        {
            ResetPrecisionSelection();
            e.Handled = true;
        }
    }

    private bool TryBeginPrecisionSelection(PointerPressedEventArgs e, HighDepthPng image)
    {
        if (!IsPrecisionSelectionMode) return false;
        e.Handled = true;
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture ||
            e.GetCurrentPoint(preview).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            preview.Bounds.Width <= 0 || preview.Bounds.Height <= 0) return true;

        selectionAnchor = PrecisionSelectionPoint(e, image);
        bool add = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        bool subtract = (e.KeyModifiers & KeyModifiers.Alt) != 0;
        selectionOperation = (add, subtract) switch
        {
            (true, true) => SelMode.Intersect,
            (true, false) => SelMode.Add,
            (false, true) => SelMode.Subtract,
            _ => SelMode.Replace,
        };
        Focus();
        selectionPointer = e.Pointer;
        e.PreventGestureRecognition();
        e.Pointer.Capture(preview);
        UpdatePrecisionSelectionDraft(e, image);
        RefreshPrecisionSelectionTools();
        return true;
    }

    private bool TryMovePrecisionSelection(PointerEventArgs e)
    {
        if (!ReferenceEquals(selectionPointer, e.Pointer) || Png is not { } image ||
            !e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) return false;
        UpdatePrecisionSelectionDraft(e, image);
        e.Handled = true;
        return true;
    }

    private bool TryEndPrecisionSelection(PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(selectionPointer, e.Pointer) ||
            e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) return false;
        e.Handled = true;
        if (Png is { } image)
        {
            UpdatePrecisionSelectionDraft(e, image);
            if (selectionDraft is { Width: > 0, Height: > 0 } bounds)
            {
                var rectangle = PrecisionSelection.Rectangle(image.Width, image.Height,
                    bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, (double)(selectionFeather?.Value ?? 0));
                var next = selectionOperation == SelMode.Replace ? rectangle
                    : PrecisionSelection.Combine(activeSelection, rectangle, selectionOperation);
                SetPrecisionSelection(next, image.Width, image.Height);
            }
        }
        CancelPrecisionSelectionGesture();
        return true;
    }

    private void OnPrecisionSelectionCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(selectionPointer, e.Pointer)) CancelPrecisionSelectionGesture(releasePointer: false);
    }

    private void CancelPrecisionSelectionGesture(bool releasePointer = true)
    {
        if (selectionPointer == null && selectionDraft == null) return;
        var pointer = selectionPointer;
        selectionPointer = null;
        selectionDraft = null;
        selectionOverlay?.SetDraft(null, 0, 0);
        if (releasePointer && pointer?.Captured == preview) pointer.Capture(null);
        if (!closed) SetBusy(busy);
        else RefreshPrecisionSelectionTools();
    }

    private void ResetPrecisionSelection()
    {
        CancelPrecisionPolygonDraft();
        CancelPrecisionSelectionGesture();
        SetPrecisionSelection(null, 0, 0);
    }

    private void SetPrecisionSelection(PrecisionSelection? selection, int width, int height)
    {
        activeSelection = selection;
        selectionCanvas = (width, height);
        selectionOverlay?.SetSelection(selection, width, height);
        RefreshPrecisionSelectionTools();
    }

    private void RefreshPrecisionSelectionTools()
    {
        if (activeSelection != null &&
            (Png is not { } image || selectionCanvas != (image.Width, image.Height)))
        {
            activeSelection = null;
            selectionCanvas = default;
            selectionOverlay?.SetSelection(null, 0, 0);
        }
        if (selectionTools == null) return;
        bool ready = !closed && !busy && !HasActiveStroke && !HasPrecisionSelectionGesture && Png != null;
        selectionTools.IsVisible = Png != null && (IsPrecisionSelectionMode || PrecisionWandModeActive || activeSelection != null);
        selectionFeather!.IsEnabled = ready && IsPrecisionSelectionMode;
        clearPrecisionSelection!.IsEnabled = invertPrecisionSelection!.IsEnabled = ready && activeSelection != null;
        selectionLabel!.Text = HasPrecisionSelectionGesture ? "Selecting…"
            : activeSelection is { IsEmpty: true } ? "Empty selection"
            : activeSelection != null ? "Selection active"
            : PrecisionWandModeActive ? "Click a sample color"
            : "Drag a rectangle";
    }

    private Point PrecisionSelectionPoint(PointerEventArgs e, HighDepthPng image)
    {
        var local = e.GetPosition(preview);
        return new Point(Math.Clamp(local.X * image.Width / preview.Bounds.Width, 0, image.Width),
            Math.Clamp(local.Y * image.Height / preview.Bounds.Height, 0, image.Height));
    }

    private void UpdatePrecisionSelectionDraft(PointerEventArgs e, HighDepthPng image)
    {
        var point = PrecisionSelectionPoint(e, image);
        // Marquee edges snap outwards to image pixels; feathering is optional
        // and remains 16-bit. A simple click does not replace the current selection.
        if (point.X == selectionAnchor.X || point.Y == selectionAnchor.Y)
            selectionDraft = null;
        else
        {
            double left = Math.Floor(Math.Min(point.X, selectionAnchor.X));
            double top = Math.Floor(Math.Min(point.Y, selectionAnchor.Y));
            double right = Math.Ceiling(Math.Max(point.X, selectionAnchor.X));
            double bottom = Math.Ceiling(Math.Max(point.Y, selectionAnchor.Y));
            selectionDraft = new Rect(left, top, right - left, bottom - top);
        }
        selectionOverlay?.SetDraft(selectionDraft, image.Width, image.Height);
    }

    /// <summary>View-only coverage outline, never written back into precision pixels.</summary>
    private sealed class PrecisionSelectionOverlay : Control
    {
        private static readonly IPen OutlineBase = new Pen(Brushes.Black, 2);
        private static readonly IPen OutlineDash = new Pen(Brushes.White, 1, DashStyle.Dash);
        private static readonly IBrush DraftFill = new SolidColorBrush(Color.FromArgb(45, 80, 185, 255));
        private static readonly IPen DraftBorder = new Pen(new SolidColorBrush(Color.FromRgb(141, 217, 255)), 1);
        private StreamGeometry? outline;
        private int outlineWidth, outlineHeight, draftWidth, draftHeight;
        private Rect? draft;

        internal void SetDraft(Rect? value, int width, int height)
        {
            draft = value;
            (draftWidth, draftHeight) = (width, height);
            InvalidateVisual();
        }

        internal void SetSelection(PrecisionSelection? selection, int width, int height)
        {
            outline = null;
            if (selection is { IsEmpty: false } && width > 0 && height > 0)
            {
                // Cache a small screen-space boundary once for each changed
                // selection. Stroke preview refreshes do not scan the canvas.
                double scale = Math.Min(1, 512d / Math.Max(width, height));
                outlineWidth = Math.Max(1, (int)Math.Round(width * scale));
                outlineHeight = Math.Max(1, (int)Math.Round(height * scale));
                outline = BuildOutline(selection, width, height, outlineWidth, outlineHeight);
            }
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            if (outline != null && Bounds.Width > 0 && Bounds.Height > 0)
            {
                using var scale = context.PushTransform(Matrix.CreateScale(Bounds.Width / outlineWidth, Bounds.Height / outlineHeight));
                context.DrawGeometry(null, OutlineBase, outline);
                context.DrawGeometry(null, OutlineDash, outline);
            }
            if (draft is { } bounds && draftWidth > 0 && draftHeight > 0)
            {
                double x = Bounds.Width / draftWidth, y = Bounds.Height / draftHeight;
                context.DrawRectangle(DraftFill, DraftBorder,
                    new Rect(bounds.X * x, bounds.Y * y, bounds.Width * x, bounds.Height * y));
            }
        }

        private static StreamGeometry BuildOutline(PrecisionSelection selection, int imageWidth, int imageHeight, int w, int h)
        {
            var covered = new bool[w * h];
            for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i++)
                covered[i] = selection.GetCoverage((int)((x + .5) * imageWidth / w),
                    (int)((y + .5) * imageHeight / h)) > 0;
            bool At(int x, int y) => (uint)x < (uint)w && (uint)y < (uint)h && covered[y * w + x];

            var path = new StreamGeometry();
            using var context = path.Open();
            void Run(int count, Func<int, bool> hasEdge, Func<int, Point> point)
            {
                int start = -1;
                for (int i = 0; i <= count; i++)
                {
                    if (i < count && hasEdge(i)) { if (start < 0) start = i; }
                    else if (start >= 0)
                    {
                        context.BeginFigure(point(start), isFilled: false);
                        context.LineTo(point(i));
                        context.EndFigure(isClosed: false);
                        start = -1;
                    }
                }
            }
            for (int y = 0; y <= h; y++)
                Run(w, x => At(x, y - 1) != At(x, y), x => new Point(x, y));
            for (int x = 0; x <= w; x++)
                Run(h, y => At(x - 1, y) != At(x, y), y => new Point(x, y));
            return path;
        }
    }
}
