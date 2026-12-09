// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing.Imaging;
using Avalonia.Controls;
using Avalonia.Input;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed class RetouchStroke
        {
            internal Document Document;
            internal Layer Layer;
            internal IPointer Pointer;
            internal PointerUpdateKind ReleaseButton;
            internal SD.PointF Last;
            internal int Mode;
            internal bool Changed;
        }

        private RetouchStroke retouchStroke;

        private int RetouchStrengthPercent => this.FindControl<NumericUpDown>("RetouchStrength")?.Value is decimal value
            ? (int)Math.Clamp(value, 0m, 100m) : 60;

        private void BeginRetouch(PointerPressedEventArgs e, SD.PointF at, int mode)
        {
            if (doc == null || retouchStroke != null) return;
            if (doc.Active.Settings.Adjustment != null)
            {
                _ = Dialogs.Info(this, "Adjustment layer",
                    "Choose a raster layer before painting, or edit the adjustment in the Layers menu.");
                return;
            }

            bool right = e.GetCurrentPoint(view).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
            var stroke = new RetouchStroke
            {
                Document = doc,
                Layer = doc.Active,
                Pointer = e.Pointer,
                ReleaseButton = right ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased,
                Last = at,
                Mode = mode,
            };
            retouchStroke = stroke;
            e.Pointer.Capture(view);
            // Blur is also a click operation. Smudge and Liquify depend on displacement.
            if (mode == 1)
            {
                stroke.Changed = RetouchDab(stroke.Document, stroke.Layer, mode, at, at,
                    (float)brushSize, RetouchStrengthPercent);
                if (stroke.Changed) stroke.Document.Touch();
            }
            view.Refresh();
        }

        private bool MoveRetouch(PointerEventArgs e, SD.PointF at)
        {
            var stroke = retouchStroke;
            if (stroke == null || stroke.Pointer != e.Pointer) return false;
            var properties = e.GetCurrentPoint(view).Properties;
            bool down = stroke.ReleaseButton == PointerUpdateKind.RightButtonReleased
                ? properties.IsRightButtonPressed : properties.IsLeftButtonPressed;
            if (down) MoveRetouchStroke(stroke, at);
            return true;
        }

        private bool ReleaseRetouch(PointerReleasedEventArgs e, SD.PointF at)
        {
            var stroke = retouchStroke;
            if (stroke == null || stroke.Pointer != e.Pointer ||
                e.GetCurrentPoint(view).Properties.PointerUpdateKind != stroke.ReleaseButton) return false;
            // WinForms forwards the released button to Move on Up; Avalonia reports
            // it as no longer pressed, so apply the final position explicitly.
            MoveRetouchStroke(stroke, at);
            FinishRetouch();
            return true;
        }

        private void MoveRetouchStroke(RetouchStroke stroke, SD.PointF at)
        {
            if (doc != stroke.Document || doc.Active != stroke.Layer || at == stroke.Last) return;
            float dx = at.X - stroke.Last.X, dy = at.Y - stroke.Last.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            float width = (float)brushSize;
            int strength = RetouchStrengthPercent;
            int count = Math.Clamp((int)Math.Ceiling(distance / Math.Max(2, width / 8)), 1, 65);
            var previous = stroke.Last;
            for (int i = 1; i <= count; i++)
            {
                var point = new SD.PointF(stroke.Last.X + dx * i / count, stroke.Last.Y + dy * i / count);
                stroke.Changed |= RetouchDab(stroke.Document, stroke.Layer, stroke.Mode, previous, point, width, strength);
                previous = point;
            }
            stroke.Last = at;
            if (stroke.Changed) stroke.Document.Touch();
            view.Refresh();
        }

        private void FinishRetouch()
        {
            var stroke = retouchStroke;
            if (stroke == null) return;
            retouchStroke = null; // Commit and capture release may re-enter UI callbacks.
            if (stroke.Changed && doc == stroke.Document && doc.Active == stroke.Layer)
            {
                string name = stroke.Mode == 0 ? "Smudge Brush" : stroke.Mode == 1 ? "Blur Brush" : "Liquify Push";
                doc.Commit(name, preserveLayerAlpha: false);
            }
            if (stroke.Pointer.Captured == view) stroke.Pointer.Capture(null);
        }

        // Same bounded scratch region, sampling, and ARGB math as WinForms RetouchTool.Dab.
        internal static unsafe bool RetouchDab(Document document, Layer layer, int mode,
            SD.PointF start, SD.PointF center, float width, int strengthPercent)
        {
            float radius = Math.Clamp(width * .5f, 1, 180);
            float dx = center.X - start.X, dy = center.Y - start.Y, strength = strengthPercent / 100f;
            int halo = Math.Max(2, (int)Math.Ceiling(mode == 1 ? radius / 3 : Math.Max(Math.Abs(dx), Math.Abs(dy)) * 2));
            int w = document.W, h = document.H;
            int l = Math.Max(0, (int)Math.Floor(center.X - radius - halo));
            int t = Math.Max(0, (int)Math.Floor(center.Y - radius - halo));
            int r = Math.Min(w, (int)Math.Ceiling(center.X + radius + halo));
            int b = Math.Min(h, (int)Math.Ceiling(center.Y + radius + halo));
            if (l >= r || t >= b || strength == 0) return false;
            int regionWidth = r - l;
            var copy = new int[regionWidth * (b - t)];
            bool changed = false;
            var data = layer.Bmp.LockBits(SD.Rectangle.FromLTRB(l, t, r, b), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = t; y < b; y++)
                    new ReadOnlySpan<int>((void*)(data.Scan0 + (y - t) * data.Stride), regionWidth)
                        .CopyTo(copy.AsSpan((y - t) * regionWidth));
                for (int y = Math.Max(t, (int)Math.Floor(center.Y - radius)); y < b && y < center.Y + radius; y++)
                    for (int x = Math.Max(l, (int)Math.Floor(center.X - radius)); x < r && x < center.X + radius; x++)
                    {
                        float px = x + .5f - center.X, py = y + .5f - center.Y;
                        float falloff = 1 - (px * px + py * py) / (radius * radius);
                        if (falloff <= 0) continue;
                        int mask = document.Mask == null ? 255 : document.Mask[y * w + x];
                        if (mask == 0) continue;
                        int before = At(x, y);
                        int target;
                        if (mode == 1)
                        {
                            int ar = 0, rr = 0, gg = 0, bb = 0;
                            int step = Math.Max(1, (int)(radius / 5));
                            for (int yy = -step; yy <= step; yy += step)
                                for (int xx = -step; xx <= step; xx += step)
                                {
                                    int c = At(x + xx, y + yy);
                                    int alpha = c >>> 24;
                                    ar += alpha;
                                    rr += ((c >> 16) & 255) * alpha;
                                    gg += ((c >> 8) & 255) * alpha;
                                    bb += (c & 255) * alpha;
                                }
                            target = ar == 0 ? 0 : ((ar / 9) << 24) | ((rr / ar) << 16) | ((gg / ar) << 8) | (bb / ar);
                        }
                        else
                        {
                            float shift = mode == 2 ? strength * falloff * 1.7f : 1;
                            float tx = x - dx * shift, ty = y - dy * shift;
                            int ix = (int)MathF.Floor(tx), iy = (int)MathF.Floor(ty);
                            int wx = (int)((tx - ix) * 255), wy = (int)((ty - iy) * 255);
                            target = Px.Lerp(Px.Lerp(At(ix, iy), At(ix + 1, iy), wx),
                                Px.Lerp(At(ix, iy + 1), At(ix + 1, iy + 1), wx), wy);
                        }
                        int result = Px.Lerp(before, target, mode == 2 ? mask : (int)(mask * falloff * strength));
                        if (layer.Settings.AlphaLock) result = Px.WithOriginalAlpha(before, result);
                        if (result == before) continue;
                        ((int*)(data.Scan0 + (y - t) * data.Stride))[x - l] = result;
                        changed = true;
                    }
            }
            finally { layer.Bmp.UnlockBits(data); }
            return changed;

            int At(int x, int y) => copy[(Math.Clamp(y, t, b - 1) - t) * regionWidth + Math.Clamp(x, l, r - 1) - l];
        }
    }
}
