// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed class CloneStampStroke : IDisposable
        {
            internal readonly Document Document;
            internal readonly Layer Layer;
            internal readonly SD.Bitmap Snapshot;
            internal readonly int[] Original;
            internal readonly SampledHealStroke Healing;
            internal readonly SD.PointF Offset;
            internal SD.PointF Last;

            internal CloneStampStroke(Document document, SD.PointF source, SD.PointF destination, bool heal)
            {
                Document = document;
                Layer = document.Active;
                if (heal) Healing = new SampledHealStroke(Layer.Bmp, document.Mask);
                else
                {
                    Snapshot = Px.Clone(Layer.Bmp);
                    Original = document.HasSel ? Px.Get(Snapshot) : null;
                }
                Offset = new SD.PointF(source.X - destination.X, source.Y - destination.Y);
                Last = destination;
            }

            public void Dispose() => Snapshot?.Dispose();
        }

        private CloneStampStroke cloneStampStroke;
        internal SD.PointF? CloneStampSource { get; private set; }
        private bool CloneStampActive => cloneStampStroke != null;

        private void BeginCloneStamp(SD.PointF at, bool control)
        {
            if (doc == null || cloneStampStroke != null ||
                at.X < 0 || at.Y < 0 || at.X >= doc.W || at.Y >= doc.H) return;
            if (doc.Active.Settings.Adjustment != null)
            {
                _ = Dialogs.Info(this, "Adjustment layer",
                    "Choose a raster layer before painting, or edit the adjustment in the Layers menu.");
                return;
            }
            if (control)
            {
                CloneStampSource = at;
                view.RefreshCursor();
                return;
            }
            if (CloneStampSource is not { } source) return;

            bool heal = this.FindControl<CheckBox>("CloneStampHeal")?.IsChecked == true;
            cloneStampStroke = new CloneStampStroke(doc, source, at, heal);
            MoveCloneStamp(at);
        }

        private void MoveCloneStamp(SD.PointF at)
        {
            if (cloneStampStroke is not { } stroke || doc != stroke.Document || doc.Active != stroke.Layer)
                return;

            var last = stroke.Last;
            float width = (float)brushSize;
            if (stroke.Healing != null)
            {
                bool wrote = stroke.Healing.Draw(stroke.Offset, last, at, width);
                stroke.Last = at;
                if (wrote) { doc.Touch(); view.Refresh(); }
                return;
            }
            bool antialias = this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true;
            DrawCloneStampSegment(stroke.Layer.Bmp, stroke.Snapshot, stroke.Offset, last, at, width, antialias);
            stroke.Last = at;

            if (stroke.Original != null)
            {
                float padding = width + 4f;
                doc.ClipRestore(stroke.Original, SD.Rectangle.FromLTRB(
                    (int)(Math.Min(last.X, at.X) - padding),
                    (int)(Math.Min(last.Y, at.Y) - padding),
                    (int)(Math.Max(last.X, at.X) + padding) + 1,
                    (int)(Math.Max(last.Y, at.Y) + padding) + 1));
            }
            doc.Touch();
            view.Refresh();
        }

        private void FinishCloneStamp()
        {
            if (cloneStampStroke is not { } stroke) return;
            cloneStampStroke = null;
            using (stroke)
            {
                if (doc == stroke.Document && doc.Active == stroke.Layer && stroke.Healing?.Changed != false)
                    doc.Commit(stroke.Healing == null ? "Clone Stamp" : "Sampled Healing");
            }
        }

        // Equivalent to the reference Stroke's circle-clipped rectangular copies. The
        // source is immutable for the entire drag, even when it overlaps the target.
        internal static void DrawCloneStampSegment(SD.Bitmap target, SD.Bitmap snapshot,
            SD.PointF offset, SD.PointF from, SD.PointF to, float width, bool antialias)
        {
            using var graphics = SD.Graphics.FromImage(target);
            graphics.SmoothingMode = antialias ? SD2D.SmoothingMode.AntiAlias : SD2D.SmoothingMode.None;
            graphics.PixelOffsetMode = SD2D.PixelOffsetMode.Half;
            float radius = Math.Max(.5f, width / 2f);
            float dx = to.X - from.X, dy = to.Y - from.Y;
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            int steps = Math.Max(1, (int)(dist / Math.Max(1f, radius / 2f)));
            int size = (int)(2 * radius) + 1;
            var sourceBounds = new SD.Rectangle(0, 0, snapshot.Width, snapshot.Height);
            var targetBounds = new SD.Rectangle(0, 0, target.Width, target.Height);
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                float x = from.X + dx * t, y = from.Y + dy * t;
                var dest = new SD.Rectangle((int)(x - radius), (int)(y - radius), size, size);
                if (!targetBounds.IntersectsWith(dest)) continue;

                var source = new SD.Rectangle((int)(x - radius + offset.X), (int)(y - radius + offset.Y), size, size);
                var clippedSource = SD.Rectangle.Intersect(source, sourceBounds);
                if (clippedSource.IsEmpty) continue;
                var clippedDest = new SD.Rectangle(
                    dest.X + clippedSource.X - source.X, dest.Y + clippedSource.Y - source.Y,
                    clippedSource.Width, clippedSource.Height);

                using var circle = new SD2D.GraphicsPath();
                circle.AddEllipse(x - radius, y - radius, 2 * radius, 2 * radius);
                var state = graphics.Save();
                graphics.SetClip(circle);
                graphics.DrawImage(snapshot, clippedDest, clippedSource, SD.GraphicsUnit.Pixel);
                // The Skia shim's ResetClip cannot undo a clip; restoring this saved
                // state keeps later dabs independent rather than intersecting them.
                graphics.Restore(state);
            }
        }
    }
}
