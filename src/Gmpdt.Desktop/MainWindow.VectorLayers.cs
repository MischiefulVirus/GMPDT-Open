// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private bool VectorLayersEnabled => this.FindControl<ToggleButton>("VectorLayerToggle")?.IsChecked == true;

        internal bool HasVectorDraft => shapeDraft?.Vector == true;

        // Layered after "Edit Text Layer…" in the Illustration layers menu.
        private void OnEditVectorLayer(object sender, RoutedEventArgs e) => OpenVectorLayer();

        internal bool OpenVectorLayer()
        {
            var document = doc;
            if (document?.Active.Settings.Shape is not { } initial || !TryValidateShape(initial)) return false;
            FinishCanvasDraft();
            // The active document or layer may have changed while finishing a pending draft.
            if (doc != document || doc.Active.Settings.Shape is not { } data) return false;
            if (!TryValidateShape(data)) return false;

            int kind = data.Kind;
            SelectTool((int)ShapeTools[kind]);

            primary = SD.Color.FromArgb(data.First);
            secondary = SD.Color.FromArgb(data.Second);
            UpdateSwatches();

            var width = this.FindControl<NumericUpDown>("BrushSize");
            if (width != null)
            {
                width.Value = Math.Clamp((decimal)Math.Max(0.25, (double)data.Width), width.Minimum, width.Maximum);
                brushSize = (double)(width.Value ?? width.Minimum);
            }
            else brushSize = Math.Max(0.25, (double)data.Width);

            var fill = this.FindControl<ComboBox>("ShapeFill");
            if (fill != null) fill.SelectedIndex = Math.Clamp(data.Fill, 0, 2);
            var style = this.FindControl<ComboBox>("LineStyle");
            if (style != null) style.SelectedIndex = Math.Clamp(data.Dash, 0, 4);
            var mode = this.FindControl<ComboBox>("LineMode");
            if (mode != null) mode.SelectedIndex = data.Curve ? 1 : 0;
            var aa = this.FindControl<ToggleButton>("BrushAntialias");
            if (aa != null) aa.IsChecked = data.Antialias;

            shapeDraft = RestoreShape(document, ShapeTools[kind], data);
            SyncCanvasEditActions();
            RefreshShapePreview();
            view.Focus();
            return true;
        }

        private void CommitVectorShape(PendingShape current)
        {
            var bitmap = Px.Make(doc.W, doc.H);
            try
            {
                using var graphics = SD.Graphics.FromImage(bitmap);
                DrawShape(graphics, current);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }

            var model = BuildVectorModel(current);
            string name = OriginalShapeGeometry.Names[model.Kind];
            if (current.Existing)
            {
                var previous = current.Layer.Bmp;
                current.Layer.Bmp = bitmap;
                previous.Dispose();
            }
            else
            {
                var folder = current.Layer.Settings;
                doc.Layers.Insert(++doc.Cur, new Layer(bitmap, name)
                {
                    Settings = new LayerSettings(FolderId: folder.FolderId, FolderName: folder.FolderName),
                });
            }

            doc.Active.Settings = doc.Active.Settings with { Shape = model };
            // One history entry, matching ShapeCanvasEdit { Editable: true } in WinForms:
            // keep the model instead of rasterizing it and do not gate the redraw on alpha lock.
            doc.Commit(name, preserveLayerAlpha: false, keepText: true);
            view.Refresh();
        }

        private ShapeLayerData BuildVectorModel(PendingShape current)
        {
            int kind = ShapeKind(current.Tool);
            var first = current.Reverse ? secondary : primary;
            var second = current.Reverse ? primary : secondary;
            var geometry = new List<float>(16);

            void Add(SD.PointF point)
            {
                geometry.Add(point.X);
                geometry.Add(point.Y);
            }

            // Freeform keeps its raw gesture points as the source; Start/End there are the first
            // and last raw points (WinForms ShapeCanvasEdit layout), not the moved target corners.
            bool freeform = current.IsFreeform && current.FreeformPoints is { Count: > 0 };
            SD.PointF start = freeform ? current.FreeformPoints[0] : current.Points[0];
            SD.PointF end = freeform ? current.FreeformPoints[^1] : current.Points[1];
            Add(start);
            Add(end);
            Add(current.Points[2]);
            Add(current.Points[3]);

            var freehand = current.OriginalFreeformBounds;
            Add(new SD.PointF(freehand.X, freehand.Y));
            Add(new SD.PointF(freehand.Width, freehand.Height));

            if (freeform)
            {
                foreach (var point in current.FreeformPoints) Add(point);
            }
            else Add(start);
            // Keep the legacy 14-float preset model unless its tail was actually moved.
            // Store an absolute point here so layer transforms translate it with the bounds.
            if (current.CustomTail is { } tip) Add(tip);

            var bounds = current.Bounds;
            var fill = this.FindControl<ComboBox>("ShapeFill")?.SelectedIndex ?? 0;
            var dash = this.FindControl<ComboBox>("LineStyle")?.SelectedIndex ?? 0;
            bool aa = this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true;
            return new ShapeLayerData(kind, first.ToArgb(), second.ToArgb(), (float)brushSize,
                Math.Clamp(fill, 0, 2), Math.Clamp(dash, 0, 4), aa, !current.QuickShape && IsCurve,
                bounds.X, bounds.Y, bounds.Width, bounds.Height, geometry.ToArray());
        }

        private static bool TryValidateShape(ShapeLayerData data)
        {
            if (data == null) return false;
            if (data.Kind < 0 || data.Kind >= OriginalShapeGeometry.Names.Count) return false;
            if (data.Geometry is not { Length: >= 12 } || data.Geometry.Length % 2 != 0) return false;
            if (data.Geometry.Any(value => !float.IsFinite(value))) return false;
            return float.IsFinite(data.X) && float.IsFinite(data.Y) &&
                float.IsFinite(data.W) && float.IsFinite(data.H) && float.IsFinite(data.Width);
        }

        private static PendingShape RestoreShape(Document document, PaintTool tool, ShapeLayerData data)
        {
            SD.PointF Read(int index) => new(data.Geometry[index], data.Geometry[index + 1]);
            var shape = new PendingShape(document, tool, Read(0), reverse: false, vector: true, existing: true)
            {
                Initial = false,
            };

            if (data.Kind == 4)
            {
                // Bounds are derived from Points[0..1] in the Avalonia draft, so seed the target
                // rectangle while the raw gesture stays in FreeformPoints/OriginalFreeformBounds.
                shape.Points[0] = new SD.PointF(data.X, data.Y);
                shape.Points[1] = new SD.PointF(data.X + data.W, data.Y + data.H);
                shape.Points[2] = Read(4);
                shape.Points[3] = Read(6);
                shape.FreeformPoints.Clear();
                for (int index = 12; index + 1 < data.Geometry.Length; index += 2)
                    shape.FreeformPoints.Add(Read(index));
            }
            else
            {
                shape.Points[0] = Read(0);
                shape.Points[1] = Read(2);
                shape.Points[2] = Read(4);
                shape.Points[3] = Read(6);
            }

            if (shape.HasTailHandle && data.Geometry.Length == 16) shape.SetTail(Read(14));
            shape.OriginalFreeformBounds = new SD.RectangleF(Read(8),
                new SD.SizeF(data.Geometry[10], data.Geometry[11]));
            return shape;
        }
    }
}
