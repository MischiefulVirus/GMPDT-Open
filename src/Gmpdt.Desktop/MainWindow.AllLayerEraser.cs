// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Drawing.Imaging;
using Avalonia.Controls;
using Avalonia.Input;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private AllLayerEraseStroke allLayerErase;
    private IPointer allLayerErasePointer;

    private bool ThroughLayerErasing => this.FindControl<CheckBox>("EraseAllLayers")?.IsChecked == true;

    private sealed class AllLayerEraseStroke
    {
        private sealed class Target(Layer layer)
        {
            internal readonly Layer Layer = layer;
            // Normal history already owns the frozen bitmap. Compact ink history
            // instead owns packed coverage, so keep any temporary projection private.
            internal readonly bool OwnsOriginal = layer.Ink != null;
            internal readonly SD.Bitmap Original = layer.Ink == null ? layer.Freeze() : Px.Clone(layer.Bmp);
            internal bool Changed;
        }

        private const int TileSize = 64;
        private readonly Target[] targets;
        private readonly bool antialias;
        private readonly float radius;
        private readonly byte[] selection;
        private readonly Dictionary<long, byte[]> coverage = new();

        internal AllLayerEraseStroke(Document document, float radius, bool antialias)
        {
            Document = document;
            this.radius = radius;
            this.antialias = antialias;
            selection = document.Mask;
            targets = document.Layers.Where(layer => layer.Visible && !layer.Settings.AlphaLock && !layer.HasClippedCoverage &&
                    layer.Settings.Adjustment == null && layer.Settings.Text == null && layer.Settings.Shape == null &&
                    layer.Settings.ComicPanels == null && layer.Settings.VectorInk == null)
                .Select(layer => new Target(layer)).ToArray();
        }

        internal Document Document { get; }

        internal unsafe void Dab(SD.PointF at)
        {
            if (targets.Length == 0) return;
            int width = Document.W, height = Document.H;
            float reach = radius + (antialias ? .5f : 0);
            int x0 = Math.Clamp((int)MathF.Floor(at.X - reach), 0, width);
            int x1 = Math.Clamp((int)MathF.Ceiling(at.X + reach), 0, width);
            int y0 = Math.Clamp((int)MathF.Floor(at.Y - reach), 0, height);
            int y1 = Math.Clamp((int)MathF.Ceiling(at.Y + reach), 0, height);
            if (x1 <= x0 || y1 <= y0) return;

            var area = SD.Rectangle.FromLTRB(x0, y0, x1, y1);
            int count = area.Width * area.Height;
            byte[] additions = ArrayPool<byte>.Shared.Rent(count);
            try
            {
                Array.Clear(additions, 0, count);
                bool any = false;
                float reachSquared = reach * reach;
                for (int y = y0; y < y1; y++)
                {
                    float dy = y + .5f - at.Y;
                    int row = (y - y0) * area.Width;
                    for (int x = x0; x < x1; x++)
                    {
                        float dx = x + .5f - at.X, distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared >= reachSquared) continue;
                        int selected = selection?[y * width + x] ?? 255;
                        if (selected == 0) continue;
                        int amount = antialias ? (int)MathF.Round(selected * Math.Clamp(reach - MathF.Sqrt(distanceSquared), 0, 1)) : selected;
                        if (amount == 0) continue;
                        long tileKey = ((long)(y / TileSize) << 32) | (uint)(x / TileSize);
                        if (!coverage.TryGetValue(tileKey, out var tile))
                            coverage[tileKey] = tile = new byte[TileSize * TileSize];
                        int tilePixel = (y % TileSize) * TileSize + x % TileSize;
                        if (amount <= tile[tilePixel]) continue;
                        // Use maximum brush coverage against the start of the stroke.
                        // Repeated overlapping dabs never compound a feathered selection.
                        additions[row + x - x0] = tile[tilePixel] = (byte)amount;
                        any = true;
                    }
                }
                if (!any) return;

                bool changed = false;
                foreach (Target target in targets)
                {
                    var bitmap = target.Layer.Bmp;
                    var original = target.Original.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        var edited = bitmap.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                        try
                        {
                            for (int y = 0; y < area.Height; y++)
                            {
                                var source = (int*)((byte*)original.Scan0 + (long)y * original.Stride);
                                var result = (int*)((byte*)edited.Scan0 + (long)y * edited.Stride);
                                int row = y * area.Width;
                                for (int x = 0; x < area.Width; x++)
                                {
                                    int amount = additions[row + x];
                                    if (amount == 0) continue;
                                    int start = source[x];
                                    int alpha = ((start >>> 24) * (255 - amount) + 127) / 255;
                                    int pixel = alpha == 0 ? 0 : (start & 0xffffff) | alpha << 24;
                                    // RGB under a fully transparent source pixel is not visible.
                                    if (result[x] == pixel || ((result[x] >>> 24) == 0 && alpha == 0)) continue;
                                    result[x] = pixel;
                                    changed = target.Changed = true;
                                }
                            }
                        }
                        finally { bitmap.UnlockBits(edited); }
                    }
                    finally { target.Original.UnlockBits(original); }
                }
                if (changed) Document.InvalidateComposite(area);
            }
            finally { ArrayPool<byte>.Shared.Return(additions); }
        }

        internal void Finish()
        {
            bool changed = false;
            foreach (Target target in targets)
            {
                if (target.OwnsOriginal) target.Original.Dispose();
                if (!target.Changed) continue;
                target.Layer.Dirty = true;
                changed = true;
            }
            if (changed) Document.Commit("Erase Across Layers", pixels: false);
        }
    }
}
