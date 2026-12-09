// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PaintClone;

internal readonly record struct PatternPreviewLayout(Rect Area, double TileWidth, double TileHeight, int Count, bool HalfDrop)
{
    internal static PatternPreviewLayout Fit(Size available, int imageWidth, int imageHeight,
        int count, bool halfDrop, double scaleFactor)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || count < 2 ||
            available.Width < count || available.Height < count)
            return default;
        var scale = Math.Min(available.Width / (count * (double)imageWidth),
            available.Height / (count * (double)imageHeight));
        // Snap neighboring tile edges to the same raster pixel at fractional
        // app scale. An even output tile height also snaps the half-drop.
        double tileWidth = Math.Max(1, Math.Floor(imageWidth * scale * scaleFactor + 1e-7)) / scaleFactor;
        double pixelHeight = Math.Floor(imageHeight * scale * scaleFactor + 1e-7);
        if (pixelHeight >= 2) pixelHeight -= pixelHeight % 2;
        double tileHeight = Math.Max(1, pixelHeight) / scaleFactor;
        double width = count * tileWidth, height = count * tileHeight;
        double x = Math.Floor((available.Width - width) * scaleFactor / 2) / scaleFactor;
        double y = Math.Floor((available.Height - height) * scaleFactor / 2) / scaleFactor;
        return new(new Rect(x, y, width, height), tileWidth, tileHeight, count, halfDrop);
    }

    internal IEnumerable<Rect> Tiles()
    {
        for (int column = 0; column < Count; column++)
        {
            double offset = RepeatPatternGeometry.ColumnOffset(column, HalfDrop);
            double x = Area.X + column * TileWidth;
            // Odd columns start one half-visible tile above the crop so that
            // both top and bottom remain filled after the vertical offset.
            for (int row = offset > 0 ? -1 : 0; row < Count; row++)
                yield return new Rect(x, Area.Y + (row + offset) * TileHeight, TileWidth, TileHeight);
        }
    }
}

internal sealed class PatternPreviewViewport : Control
{
    private static readonly IBrush Surround = new SolidColorBrush(Color.Parse("#24262A"));
    private static readonly IBrush Checker = MakeChecker();
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.FromArgb(180, 95, 224, 250)), 1);
    private Bitmap image;
    private int imageWidth, imageHeight;
    private int count = 3;
    private bool halfDrop, guides;

    internal PatternPreviewViewport()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    internal Bitmap Preview => image;

    internal void SetImage(Bitmap bitmap, int width, int height)
    {
        (image, imageWidth, imageHeight) = (bitmap, width, height);
        InvalidateVisual();
    }

    internal void SetPattern(int tiles, bool stagger, bool boundaries)
    {
        (count, halfDrop, guides) = (tiles, stagger, boundaries);
        InvalidateVisual();
    }

    internal PatternPreviewLayout Layout() => PatternPreviewLayout.Fit(Bounds.Size, imageWidth, imageHeight,
        count, halfDrop, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Surround, new Rect(Bounds.Size));
        if (image == null) return;
        var layout = Layout();
        if (layout.Count == 0) return;
        using var crop = context.PushClip(layout.Area);
        context.FillRectangle(Checker, layout.Area);
        foreach (var tile in layout.Tiles())
            context.DrawImage(image, tile);
        if (guides)
            foreach (var tile in layout.Tiles())
                context.DrawRectangle(null, Edge, tile);
    }

    private static DrawingBrush MakeChecker()
    {
        var group = new DrawingGroup();
        var dark = new SolidColorBrush(Color.Parse("#4D5056"));
        var light = new SolidColorBrush(Color.Parse("#64676E"));
        group.Children.Add(new GeometryDrawing { Brush = dark, Geometry = new RectangleGeometry(new Rect(0, 0, 16, 16)) });
        group.Children.Add(new GeometryDrawing { Brush = light, Geometry = new RectangleGeometry(new Rect(0, 0, 8, 8)) });
        group.Children.Add(new GeometryDrawing { Brush = light, Geometry = new RectangleGeometry(new Rect(8, 8, 8, 8)) });
        return new DrawingBrush
        {
            Drawing = group,
            TileMode = TileMode.Tile,
            DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute),
        };
    }
}
