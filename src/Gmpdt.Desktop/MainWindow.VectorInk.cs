// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed class VectorInkDraft
        {
            public Document Document;
            public Layer Layer;
            public VectorInkLayerData Original;
            public IPointer Pointer;
            public int Color;
            public float Width;
            public bool Antialias;
            public readonly List<InkNode> Points = new();
        }

        private VectorInkDraft vectorInkDraft;
        private bool InkWidthPicker => this.FindControl<ToggleButton>("VectorInkWidthPicker")?.IsChecked == true;
        private bool EditableInkBrush => this.FindControl<ToggleButton>("VectorInkBrush")?.IsChecked == true;

        private void SyncVectorInkControls()
        {
            bool isInk = doc?.Active.Settings.VectorInk != null;
            var width = this.FindControl<ToggleButton>("VectorInkWidthPicker");
            bool canChangeWidth = isInk && tool == PaintTool.Brush && !EditingLayerMask;
            width.IsVisible = canChangeWidth;
            if (!canChangeWidth && width.IsChecked == true) width.IsChecked = false;
            this.FindControl<ToggleButton>("VectorInkBrush").IsVisible = tool == PaintTool.Brush;
            // A normal eraser on this specific layer trims centerlines. All-layers
            // is intentionally not mixed into this edit.
            this.FindControl<CheckBox>("EraseAllLayers").IsVisible = tool == PaintTool.Eraser && (!isInk || EditingLayerMask);
        }

        private void OnVectorInkWidthPicker(object sender, RoutedEventArgs e)
        {
            UpdateStatus();
            view.Focus();
        }

        private void OnNewVectorInkLayer(object sender, RoutedEventArgs e)
        {
            if (doc == null) return;
            FinishCanvasDraft();
            if (doc == null) return;
            CancelVectorInk();
            AddVectorInkLayer(doc, VectorInkLayerData.Empty);
            doc.Commit("Add Editable Ink Layer", preserveLayerAlpha: false, keepText: true);
            SelectTool((int)PaintTool.Brush);
            view.Refresh();
        }

        private static void AddVectorInkLayer(Document document, VectorInkLayerData model)
        {
            var parent = document.Active.Settings;
            var bitmap = model.Render(document.W, document.H);
            document.Layers.Insert(++document.Cur, new Layer(bitmap, "Editable Ink")
            {
                Settings = new LayerSettings(FolderId: parent.FolderId, FolderName: parent.FolderName)
                {
                    VectorInk = model,
                }
            });
        }

        private string VectorInkStatus()
        {
            if (doc?.Active.Settings.VectorInk == null || EditingLayerMask) return "";
            if (tool == PaintTool.Eraser) return " | Click an ink stroke to erase to intersections";
            if (tool == PaintTool.Brush && InkWidthPicker) return " | Click a stroke to apply the current brush width";
            return tool == PaintTool.Brush ? " | Editable ink layer" : "";
        }

        private bool BeginVectorInk(PointerPressedEventArgs e, SD.PointF position)
        {
            if (PaintingBlockedByOtherGesture() || EditingLayerMask) return false;
            var document = doc;
            var layer = document.Active;
            var model = layer.Settings.VectorInk;
            if (tool != PaintTool.Brush && (tool != PaintTool.Eraser || model == null)) return false;
            if (tool == PaintTool.Brush && model == null && !EditableInkBrush) return false;
            if (vectorInkDraft != null) return true;

            if (document.HasSel || model != null && layer.Settings.AlphaLock)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = document.HasSel ?
                    "Deselect before editing vector ink." : "Turn off Alpha Lock before editing vector ink.";
                return true;
            }
            var point = new InkNode(position.X, position.Y);
            if (tool == PaintTool.Eraser || InkWidthPicker && model != null)
            {
                var hit = model.Hit(point, 3 / view.Zoom);
                if (hit is { } stroke)
                {
                    var newModel = tool == PaintTool.Eraser ?
                        model.EraseToIntersections(stroke.Index, stroke.At) :
                        model.SetWidth(stroke.Index, VectorInkWidth());
                    if (newModel != null)
                        UpdateVectorInk(document, layer, newModel,
                            tool == PaintTool.Eraser ? "Erase Ink to Intersections" : "Change Ink Stroke Width");
                }
                return true;
            }
            if ((model?.Strokes.Length ?? 0) >= VectorInkLayerData.MaxStrokes)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Ink layer is full. Add another editable ink layer.";
                return true;
            }

            vectorInkDraft = new VectorInkDraft
            {
                Document = document, Layer = layer, Original = model, Pointer = e.Pointer,
                Width = VectorInkWidth(),
                Color = SD.Color.FromArgb((int)Math.Round(primary.A * Math.Clamp(opacity, 0, 1)), primary).ToArgb(),
                Antialias = this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true,
            };
            vectorInkDraft.Points.Add(point);
            e.PreventGestureRecognition();
            e.Pointer.Capture(view);
            view.RefreshCursor();
            return true;
        }

        private bool PaintingBlockedByOtherGesture() => painting || selecting || HasCanvasDraft || panning;

        private float VectorInkWidth() => (float)Math.Clamp(brushSize,
            VectorInkStroke.MinimumWidth, VectorInkStroke.MaximumWidth);

        private bool MoveVectorInk(IPointer pointer, Point screen)
        {
            if (vectorInkDraft is not { } draft || draft.Pointer != pointer) return false;
            if (doc != draft.Document || documentActiveChanged())
            {
                CancelVectorInk(pointer);
                return true;
            }

            var position = view.ToImageUnclamped(screen);
            var point = new InkNode(position.X, position.Y);
            var last = draft.Points[^1];
            float dx = point.X - last.X, dy = point.Y - last.Y;
            if (point.IsValid && dx * dx + dy * dy >= .04f)
            {
                if (draft.Points.Count < VectorInkStroke.MaxStrokePoints) draft.Points.Add(point);
                view.RefreshCursor();
            }
            return true;

            bool documentActiveChanged() => doc.Active != draft.Layer || doc.Active.Settings.VectorInk != draft.Original;
        }

        private bool FinishVectorInk(PointerReleasedEventArgs e)
        {
            if (vectorInkDraft is not { } original || original.Pointer != e.Pointer ||
                e.GetCurrentPoint(view).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased) return false;
            MoveVectorInk(e.Pointer, e.GetPosition(view));
            if (vectorInkDraft is not { } draft) return true;
            CancelVectorInk();
            if (draft.Color >>> 24 == 0) return true;
            var model = (draft.Original ?? VectorInkLayerData.Empty).Add(
                new VectorInkStroke(draft.Color, draft.Width, draft.Antialias, draft.Points.ToArray()));
            if (model == null)
            {
                this.FindControl<TextBlock>("StatusLeft").Text = "Ink layer is full. Add another editable ink layer.";
                return true;
            }
            if (draft.Original == null)
            {
                AddVectorInkLayer(draft.Document, model);
                draft.Document.Commit("Draw Editable Ink", preserveLayerAlpha: false, keepText: true);
                view.Refresh();
            }
            else UpdateVectorInk(draft.Document, draft.Layer, model, "Draw Editable Ink");
            return true;
        }

        private void CancelVectorInk(IPointer pointer = null)
        {
            if (vectorInkDraft is not { } draft || pointer != null && pointer != draft.Pointer) return;
            vectorInkDraft = null;
            if (draft.Pointer.Captured == view) draft.Pointer.Capture(null);
            view.RefreshCursor();
        }

        private void UpdateVectorInk(Document document, Layer layer, VectorInkLayerData model, string label)
        {
            var projection = model.Render(document.W, document.H);
            var previous = layer.Bmp;
            layer.Bmp = projection;
            layer.Settings = (layer.Settings with { VectorInk = model }).DropArtwork();
            document.Commit(label, preserveLayerAlpha: false, keepText: true);
            previous.Dispose();
            view.Refresh();
        }

        private void DrawVectorInkPreview(DrawingContext context, Rect image)
        {
            if (vectorInkDraft is not { } draft || draft.Document != doc || draft.Layer != doc.Active) return;
            var color = SD.Color.FromArgb(draft.Color);
            var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
            double width = draft.Width * view.Zoom;
            Point Screen(InkNode value) => new(image.X + value.X * view.Zoom, image.Y + value.Y * view.Zoom);
            using var clip = context.PushClip(image);
            if (draft.Points.Count == 1)
            {
                context.DrawEllipse(brush, null, Screen(draft.Points[0]), width / 2, width / 2);
                return;
            }
            var path = new StreamGeometry();
            using (var geometry = path.Open())
            {
                geometry.BeginFigure(Screen(draft.Points[0]), false);
                for (int i = 1; i < draft.Points.Count; i++) geometry.LineTo(Screen(draft.Points[i]));
                geometry.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), path);
        }
    }
}
