// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

/// <summary>The precision image has transparent pixels and no checkerboard. Never tint underneath it.</summary>
internal sealed class PrecisionCanvasBackdrop(Image image) : Decorator
{
    private IBrush? surround;

    internal void SetSurround(IBrush? brush)
    {
        surround = brush;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (surround == null || image.Source == null ||
            image.TranslatePoint(default, this) is not { } origin) return;
        var bounds = new Rect(Bounds.Size);
        var canvas = bounds.Intersect(new Rect(origin, image.Bounds.Size));
        if (canvas.Width <= 0 || canvas.Height <= 0)
        {
            context.FillRectangle(surround, bounds);
            return;
        }

        Fill(0, 0, bounds.Width, canvas.Top);
        Fill(0, canvas.Bottom, bounds.Width, bounds.Bottom - canvas.Bottom);
        Fill(0, canvas.Top, canvas.Left, canvas.Height);
        Fill(canvas.Right, canvas.Top, bounds.Right - canvas.Right, canvas.Height);

        void Fill(double x, double y, double width, double height)
        {
            if (width > 0 && height > 0) context.FillRectangle(surround, new Rect(x, y, width, height));
        }
    }
}
