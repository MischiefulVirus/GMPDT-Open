// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private const string GradientMode = "Gradient";
    private IPointer? gradientPointer;
    private Point gradientStart, gradientEnd;
    private HighDepthPng.GradientStop gradientFirst, gradientLast;
    private GradientGuide? gradientGuide;
    private Control? gradientControls;
    private TextBox? gradientFirstColor, gradientLastColor;
    private NumericUpDown? gradientFirstAlpha, gradientLastAlpha;
    private bool GradientModeActive => Equals(mode.SelectedItem, GradientMode);
    private bool HasGradientGesture => gradientPointer != null;

    private Control CreateGradientControls()
    {
        gradientFirstColor = StopColor("16-bit gradient start color", "1234ABCD6789");
        gradientLastColor = StopColor("16-bit gradient end color", "DCBA56987654");
        gradientFirstAlpha = Number("16-bit gradient start alpha", 0, 65535, 65535, 1, "0");
        gradientLastAlpha = Number("16-bit gradient end alpha", 0, 65535, 65535, 1, "0");
        var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, IsVisible = false };
        row.Children.Add(Labeled("Start RGB", gradientFirstColor));
        row.Children.Add(Labeled("Alpha", gradientFirstAlpha));
        row.Children.Add(Labeled("End RGB", gradientLastColor));
        row.Children.Add(Labeled("Alpha", gradientLastAlpha));
        ToolTip.SetTip(row, "Drag to place both stops. Enter four hex digits per RGB channel; the alpha range is 0–65535.");
        KeyDown += (_, e) =>
        {
            if (HasGradientGesture && e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            {
                CancelPrecisionGradientGesture();
                e.Handled = true;
            }
        };
        return gradientControls = row;

        static TextBox StopColor(string name, string value)
        {
            var box = new TextBox { Text = value, Width = 127, MaxLength = 13 };
            AutomationProperties.SetName(box, name);
            return box;
        }
    }

    private bool TryBeginPrecisionGradient(PointerPressedEventArgs e, HighDepthPng image)
    {
        if (!GradientModeActive || EditingMask) return false;
        e.Handled = true;
        if (IsBusy || project?[activeLayer].Visible != true ||
            preview.Bounds.Width <= 0 || preview.Bounds.Height <= 0) return true;
        if (!TryReadColor(gradientFirstColor?.Text, out var first) || !TryReadColor(gradientLastColor?.Text, out var last))
        {
            status.Text = "Enter two 12-digit RGB colors (four hex digits per channel).";
            return true;
        }
        gradientFirst = new(first.R, first.G, first.B, (ushort)(gradientFirstAlpha?.Value ?? 65535));
        gradientLast = new(last.R, last.G, last.B, (ushort)(gradientLastAlpha?.Value ?? 65535));
        gradientStart = gradientEnd = PrecisionSelectionPoint(e, image);
        gradientPointer = e.Pointer;
        Focus();
        e.PreventGestureRecognition();
        e.Pointer.Capture(preview);
        gradientGuide?.Set(gradientStart, gradientEnd, image.Width, image.Height);
        SetBusy(busy);
        return true;
    }

    private bool TryMovePrecisionGradient(PointerEventArgs e)
    {
        if (!ReferenceEquals(gradientPointer, e.Pointer) || Png is not { } image) return false;
        gradientEnd = PrecisionSelectionPoint(e, image);
        gradientGuide?.Set(gradientStart, gradientEnd, image.Width, image.Height);
        e.Handled = true;
        return true;
    }

    private async Task<bool> TryFinishPrecisionGradientAsync(PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(gradientPointer, e.Pointer) ||
            e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) return false;
        e.Handled = true;
        if (Png is { } image) gradientEnd = PrecisionSelectionPoint(e, image);
        var start = gradientStart;
        var end = gradientEnd;
        var first = gradientFirst;
        var last = gradientLast;
        var selection = activeSelection;
        bool linear = project?.LinearLight == true;
        CancelPrecisionGradientGesture();
        await Edit(image => image.WithLinearGradient(first, last, start.X, start.Y, end.X, end.Y, selection, linear),
            "Applied a 16-bit gradient.", supportsSelection: true);
        return true;
    }

    private void OnGradientCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(gradientPointer, e.Pointer)) CancelPrecisionGradientGesture(release: false);
    }

    private void CancelPrecisionGradientGesture(bool release = true)
    {
        if (gradientPointer is not { } pointer) return;
        gradientPointer = null;
        gradientGuide?.Set(null, default, 0, 0);
        if (release && pointer.Captured == preview) pointer.Capture(null);
        if (!closed) SetBusy(busy);
    }

    private sealed class GradientGuide : Control
    {
        private Point? start;
        private Point end;
        private int width, height;
        internal void Set(Point? a, Point b, int w, int h)
        {
            start = a; end = b; width = w; height = h;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (start is not { } a || width <= 0 || height <= 0) return;
            Point Scale(Point p) => new(p.X * Bounds.Width / width, p.Y * Bounds.Height / height);
            context.DrawLine(new Pen(Brushes.Black, 3), Scale(a), Scale(end));
            context.DrawLine(new Pen(Brushes.White, 1), Scale(a), Scale(end));
            context.DrawEllipse(Brushes.White, null, Scale(a), 3, 3);
            context.DrawEllipse(Brushes.CadetBlue, new Pen(Brushes.White, 1), Scale(end), 4, 4);
        }
    }
}
