// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Gmpdt.UiTests")]

namespace PaintClone
{
    /// <summary>
    /// Independent, UI-free adapters for the selection gestures implemented by the
    /// WinForms <c>SelTool</c> (lasso) and <c>Wand</c> tools in App.cs.
    /// These helpers only build masks; they never change <see cref="Document.Mask"/>
    /// or push selection history.
    /// </summary>
    internal static class SelectionGestures
    {
        /// <summary>
        /// Mirrors <c>SelTool.Path()</c>/<c>SelTool.Up()</c> for the lasso tool:
        /// fewer than three points produce no path and therefore no selection.
        /// The path is filled with antialiasing disabled, exactly like lasso in App.cs.
        /// </summary>
        /// <returns>
        /// A coverage mask, or <c>null</c> when the gesture is empty/degenerate.
        /// A <c>null</c> result corresponds to the WinForms tool's deselect branch.
        /// </returns>
        internal static byte[] CreateLassoMask(Document doc, IReadOnlyList<PointF> points)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            using var path = new GraphicsPath();
            if (points != null && points.Count > 2)
                path.AddPolygon(points.ToArray());

            if (path.PointCount == 0) return null;
            return doc.MaskFromPath(path, aa: false);
        }

        /// <summary>
        /// Mirrors <c>Wand.Down()</c> in App.cs: sample the active layer or the
        /// composite image, then flood from the given pixel using the exact same
        /// tolerance and contiguity semantics as <see cref="Px.Flood"/>.
        /// </summary>
        internal static byte[] CreateWandMask(Document doc, Point point, int tolerance, bool contiguous, bool sampleAllLayers)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            var pixels = Px.Get(sampleAllLayers ? doc.Composite() : doc.Active.Bmp);
            return Px.Flood(pixels, doc.W, doc.H, point.X, point.Y, tolerance, contiguous);
        }
    }
}
