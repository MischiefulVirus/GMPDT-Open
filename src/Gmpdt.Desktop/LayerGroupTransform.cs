// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using SD = System.Drawing;

namespace PaintClone;

internal enum LayerGroupAction
{
    Move, AlignLeft, AlignCenter, AlignRight, AlignTop, AlignMiddle, AlignBottom,
    FlipHorizontal, FlipVertical, RotateClockwise, RotateCounterclockwise
}

/// <summary>
/// Integer transforms of layer content (not the document dimensions or the pixel selection).
/// All replacements are staged before any layer's pixels are changed.
/// </summary>
internal static class LayerGroupTransform
{
    private const long MaxTransactionPixels = 24L * 1024 * 1024;

    private readonly record struct Entry(Layer Layer, SD.Rectangle Bounds, int[] Pixels);
    private readonly record struct Prepared(Layer Layer, SD.Bitmap Bitmap, byte[] Mask, LayerSettings Settings);
    private readonly record struct PixelMap(int XX, int XY, int YX, int YY, int DX, int DY)
    {
        internal static PixelMap Offset(int dx, int dy) => new(1, 0, 0, 1, dx, dy);
        internal bool Translation => XX == 1 && XY == 0 && YX == 0 && YY == 1;
        internal SD.Point Forward(int x, int y) => new(XX * x + XY * y + DX, YX * x + YY * y + DY);
        internal SD.Point Backward(int x, int y)
        {
            x -= DX; y -= DY;
            // Orthogonal matrices have transpose as inverse.
            return new(XX * x + YX * y, XY * x + YY * y);
        }

        internal SD.Rectangle MapBounds(SD.Rectangle bounds)
        {
            if (bounds.IsEmpty) return SD.Rectangle.Empty;
            var a = Forward(bounds.Left, bounds.Top);
            var b = Forward(bounds.Right - 1, bounds.Bottom - 1);
            return SD.Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);
        }
    }

    internal static bool Apply(Document document, IReadOnlyList<Layer> layers, LayerGroupAction action,
        string historyLabel, int x = 0, int y = 0, bool toCanvas = false)
    {
        if (layers == null || layers.Count < 2 || layers.Distinct().Count() != layers.Count ||
            layers.Any(layer => !document.Layers.Contains(layer)))
            throw new InvalidOperationException("Select at least two layers in the current document.");
        if (layers.Any(layer => layer.Settings.Adjustment != null))
            throw new InvalidOperationException("Adjustment layers cannot be transformed. Deselect them before continuing.");
        if ((long)document.W * document.H * layers.Count > MaxTransactionPixels)
            throw new InvalidOperationException("This operation is too large. Select fewer layers or use a smaller canvas.");

        bool alignment = action is >= LayerGroupAction.AlignLeft and <= LayerGroupAction.AlignBottom;
        bool orientation = action is >= LayerGroupAction.FlipHorizontal and <= LayerGroupAction.RotateCounterclockwise;
        if (layers.Any(layer => layer.Settings.ComicPanels != null))
            throw new InvalidOperationException("Edit the comic panel geometry separately, or rasterize that layer before transforming it as a group.");
        if (orientation && layers.Any(layer => layer.Settings.Text != null || layer.Settings.Shape != null || layer.Settings.VectorInk != null))
            throw new InvalidOperationException("Rasterize editable text, shapes, or ink before flipping or rotating them as a group.");
        if (action == LayerGroupAction.Move && x == 0 && y == 0) return false;
        var canvas = new SD.Rectangle(0, 0, document.W, document.H);
        if (Math.Abs((long)x) > document.W || Math.Abs((long)y) > document.H)
            throw new InvalidOperationException("Enter an offset within the canvas dimensions.");

        var entries = new List<Entry>(layers.Count);
        SD.Rectangle combined = SD.Rectangle.Empty;
        foreach (var layer in layers)
        {
            if (layer.Bmp.Width != canvas.Width || layer.Bmp.Height != canvas.Height ||
                layer.RasterMask != null && layer.RasterMask.Length != checked(canvas.Width * canvas.Height))
                throw new InvalidOperationException("One of the layers has invalid bounds or a malformed mask.");
            var pixels = Px.Get(layer.Bmp);
            // Use raw paint rather than the currently masked/composited view. Otherwise
            // moving a layer could quietly crop concealed pixels it still owns.
            var bounds = FindBounds(pixels, canvas.Width, canvas.Height);
            if (!bounds.IsEmpty) combined = combined.IsEmpty ? bounds : SD.Rectangle.Union(combined, bounds);
            entries.Add(new Entry(layer, bounds, pixels));
        }
        if (combined.IsEmpty && action != LayerGroupAction.Move) return false;

        var plans = new List<(Entry Entry, PixelMap Map)>(entries.Count);
        foreach (var entry in entries)
        {
            // Empty layers have no alignment edge. During a shared transform their
            // masks still follow the same group geometry as all other layers.
            if (alignment && entry.Bounds.IsEmpty) continue;
            var map = alignment ? Alignment(entry.Bounds, toCanvas ? canvas : combined, action) :
                action == LayerGroupAction.Move ? PixelMap.Offset(x, y) : Orientation(combined, action);
            if (map.Translation && map.DX == 0 && map.DY == 0) continue;
            if (!entry.Bounds.IsEmpty && !canvas.Contains(map.MapBounds(entry.Bounds)))
                throw new InvalidOperationException("That transform would cut off layer pixels at the canvas edge. Resize the canvas or choose a smaller move.");
            plans.Add((entry, map));
        }
        if (plans.Count == 0) return false;

        var prepared = new List<Prepared>(plans.Count);
        try
        {
            foreach (var (entry, map) in plans)
            {
                var layer = entry.Layer;
                var settings = map.Translation ? TranslateSettings(layer.Settings, map.DX, map.DY) : layer.Settings;
                if (settings.HasArtworkFrame)
                    settings = settings.MapArtwork((x, y) => (
                        map.XX * (x - .5) + map.XY * (y - .5) + map.DX + .5,
                        map.YX * (x - .5) + map.YY * (y - .5) + map.DY + .5));
                var outputPixels = new int[entry.Pixels.Length];
                var sourceMask = layer.RasterMask;
                var outputMask = sourceMask == null ? null : new byte[sourceMask.Length];
                int width = canvas.Width, height = canvas.Height;
                for (int py = 0, i = 0; py < height; py++)
                    for (int px = 0; px < width; px++, i++)
                    {
                        var source = map.Backward(px, py);
                        bool inside = (uint)source.X < (uint)width && (uint)source.Y < (uint)height;
                        if (inside)
                        {
                            int si = source.Y * width + source.X;
                            outputPixels[i] = entry.Pixels[si];
                            if (outputMask != null) outputMask[i] = sourceMask[si];
                        }
                        else if (outputMask != null) outputMask[i] = 255;
                    }

                var bitmap = settings.VectorInk?.Render(width, height) ?? Px.Make(width, height);
                prepared.Add(new Prepared(layer, bitmap, outputMask, settings));
                if (settings.VectorInk == null) Px.Set(bitmap, outputPixels);
            }
        }
        catch
        {
            foreach (var entry in prepared) entry.Bitmap.Dispose();
            throw;
        }

        foreach (var entry in prepared)
        {
            entry.Layer.Bmp.Dispose();
            entry.Layer.Bmp = entry.Bitmap;
            entry.Layer.RasterMask = entry.Mask;
            entry.Layer.Settings = entry.Settings;
            entry.Layer.Dirty = true;
        }
        document.Commit(historyLabel, pixels: false, keepText: true);
        return true;
    }

    internal static SD.Rectangle FindBounds(int[] pixels, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i++)
                if ((pixels[i] >>> 24) != 0)
                {
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    top = Math.Min(top, y); bottom = y;
                }
        return right < 0 ? SD.Rectangle.Empty : SD.Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    private static PixelMap Alignment(SD.Rectangle bounds, SD.Rectangle anchor, LayerGroupAction action) => action switch
    {
        LayerGroupAction.AlignLeft => PixelMap.Offset(anchor.Left - bounds.Left, 0),
        LayerGroupAction.AlignCenter => PixelMap.Offset(anchor.Left + (anchor.Width - bounds.Width) / 2 - bounds.Left, 0),
        LayerGroupAction.AlignRight => PixelMap.Offset(anchor.Right - bounds.Right, 0),
        LayerGroupAction.AlignTop => PixelMap.Offset(0, anchor.Top - bounds.Top),
        LayerGroupAction.AlignMiddle => PixelMap.Offset(0, anchor.Top + (anchor.Height - bounds.Height) / 2 - bounds.Top),
        LayerGroupAction.AlignBottom => PixelMap.Offset(0, anchor.Bottom - bounds.Bottom),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private static PixelMap Orientation(SD.Rectangle bounds, LayerGroupAction action)
    {
        // Center in the group's box, rounding half-pixel placement toward the left/top.
        int left = (int)Math.Floor(bounds.Left + (bounds.Width - bounds.Height) / 2d);
        int top = (int)Math.Floor(bounds.Top + (bounds.Height - bounds.Width) / 2d);
        return action switch
        {
            LayerGroupAction.FlipHorizontal => new PixelMap(-1, 0, 0, 1, bounds.Left + bounds.Right - 1, 0),
            LayerGroupAction.FlipVertical => new PixelMap(1, 0, 0, -1, 0, bounds.Top + bounds.Bottom - 1),
            LayerGroupAction.RotateClockwise => new PixelMap(0, -1, 1, 0, left + bounds.Bottom - 1, top - bounds.Left),
            LayerGroupAction.RotateCounterclockwise => new PixelMap(0, 1, -1, 0, left - bounds.Top, top + bounds.Right - 1),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    private static LayerSettings TranslateSettings(LayerSettings settings, int dx, int dy)
    {
        if (settings.Text is { } text)
            settings = settings with { Text = text with { X = text.X + dx, Y = text.Y + dy } };
        if (settings.VectorInk is { } ink)
            settings = settings with { VectorInk = ink.Offset(dx, dy) ??
                throw new InvalidOperationException("The editable ink offset is out of range.") };
        if (settings.Shape is not { } shape) return settings;
        var geometry = (float[])shape.Geometry?.Clone();
        if (geometry != null)
            for (int i = 0; i + 1 < geometry.Length; i += 2)
            {
                if (i == 10) continue; // source bounds size, not a point
                geometry[i] += dx; geometry[i + 1] += dy;
            }
        return settings with { Shape = shape with { X = shape.X + dx, Y = shape.Y + dy, Geometry = geometry } };
    }
}
