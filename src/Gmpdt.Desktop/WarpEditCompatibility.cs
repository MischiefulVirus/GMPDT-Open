// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PaintClone
{
    // Minimal desktop stand-in for the WinForms CanvasEdit base. WarpCanvasEdit only
    // depends on this subset, so the original warp algorithm can run unchanged on the
    // Avalonia port's System.Drawing compatibility surface.
    internal abstract class CanvasEdit : IDisposable
    {
        internal readonly Document Document;
        internal readonly Layer Layer;
        internal readonly string Name;
        internal RectangleF Bounds;
        internal virtual bool Resizable => true;
        internal virtual bool ReplacesLayer => false;
        internal virtual bool HasContent => Bounds.Width > 0 && Bounds.Height > 0;

        protected CanvasEdit(Document document, string name, RectangleF bounds)
        {
            Document = document;
            Layer = document.Active;
            Name = name;
            Bounds = bounds;
        }

        internal abstract void Draw(Graphics g);

        internal virtual void Commit()
        {
            using var g = Graphics.FromImage(Layer.Bmp);
            Draw(g);
        }

        public virtual void Dispose() { }
    }

    // The Skia-backed System.Drawing surface has no CombineMode yet. This mirrors the
    // single overload the original WarpCanvasEdit uses (always an intersect clip).
    public enum CombineMode { Replace, Intersect, Union, Xor, Exclude, Complement }

    internal static class WarpGraphicsCompatibility
    {
        internal static void SetClip(this Graphics graphics, GraphicsPath path, CombineMode mode)
        {
            if (graphics == null || path == null) return;
            // The shim's path clip already intersects with the current clip region.
            graphics.SetClip(path);
        }
    }

}
