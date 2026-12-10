// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// An interactive warp draft. The document layer is never touched until Finish;
        /// the preview is composed from a fixed copy of the layer plus the draft knots.
        /// </summary>
        private sealed class WarpDraft
        {
            internal Document Document { get; }
            internal Layer Layer { get; }
            internal WarpCanvasEdit Edit { get; }
            internal IPointer Pointer { get; set; }
            internal PointerUpdateKind ReleaseButton { get; set; }
            internal int Handle { get; set; } = -1;
            internal SD.PointF Last { get; set; }
            internal bool Dragging { get; set; }
            internal WarpPreview Preview { get; set; }

            internal WarpDraft(Document document, Layer layer, WarpCanvasEdit edit)
            {
                Document = document;
                Layer = layer;
                Edit = edit;
            }
        }

        /// <summary>Samples of every layer at the current preview viewport, with the warped
        /// layer standing in as a blank target so the replacement is visible.</summary>
        private sealed class WarpPreview : IDisposable
        {
            internal SD.Rectangle Bounds { get; }
            internal SD.Size Size { get; }
            internal List<Layer> Layers { get; } = new();
            internal int ActiveIndex { get; }

            internal WarpPreview(Document document, Layer target, SD.Rectangle bounds, SD.Size size, bool selectionOnly)
            {
                Bounds = bounds;
                Size = size;
                ActiveIndex = document.Layers.IndexOf(target);
                try
                {
                    foreach (var layer in document.Layers)
                    {
                        var bitmap = layer == target && !selectionOnly
                            ? Px.Make(size.Width, size.Height)
                            : CanvasViewport.Sample(layer.Bmp, bounds, size);
                        Layers.Add(layer.View(bitmap, bounds));
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                foreach (var layer in Layers) layer.Bmp.Dispose();
                Layers.Clear();
            }
        }

        private WarpDraft warpDraft;
        private bool warpInputAttached;
        private EventHandler<PointerPressedEventArgs> warpPressedHandler;
        private EventHandler<PointerEventArgs> warpMovedHandler;
        private EventHandler<PointerReleasedEventArgs> warpReleasedHandler;
        private EventHandler<PointerCaptureLostEventArgs> warpCaptureLostHandler;
        private EventHandler<KeyEventArgs> warpKeyHandler;

        internal bool HasWarp => warpDraft != null;
        internal WarpCanvasEdit WarpEdit => warpDraft?.Edit;

        private async void OnMeshWarp(object sender, RoutedEventArgs e) => await ConfigureMeshWarp();
        private void OnPerspectiveWarp(object sender, RoutedEventArgs e) => StartWarp(true);

        internal void StartWarp(bool perspective, int columns = 3, int rows = 3, bool selectionOnly = false)
        {
            if (doc == null || doc.Active == null || doc.Active.Settings.Adjustment != null) return;
            if (warpDraft != null) FinishWarp();
            // Match BeginCanvasEdit: finish any placement/shape/gradient/selection/text draft first.
            FinishCanvasDraft();
            if (doc == null || doc.Active == null || doc.Active.Settings.Adjustment != null) return;

            if (selectionOnly && (perspective || !doc.HasSel || doc.SelBounds().IsEmpty ||
                doc.Active.Settings.Text != null || doc.Active.Settings.Shape != null ||
                doc.Active.Settings.ComicPanels != null)) return;
            var edit = new WarpCanvasEdit(doc, perspective, columns, rows, selectionOnly);
            var current = new WarpDraft(doc, doc.Active, edit);
            warpDraft = current;
            current.Document.Changed += OnWarpDocumentChanged;

            AttachWarpInput();
            SyncCanvasEditActions();

            view.Focus();
            RefreshWarpPreview();
        }

        internal bool WarpPress(SD.PointF at)
        {
            var current = warpDraft;
            if (current == null) return false;
            if (current.Layer != doc?.Active) { CancelWarp(); return false; }

            float radius = (float)(8 / view.Zoom);
            int hit = current.Edit.Hit(at, radius * 1.5f);
            if (hit < 0 && !current.Edit.Bounds.Contains(at)) return false;

            current.Handle = hit;
            current.Last = at;
            current.Dragging = true;
            return true;
        }

        internal void WarpMove(SD.PointF at)
        {
            var current = warpDraft;
            if (current == null || !current.Dragging) return;
            if (current.Layer != doc?.Active) { CancelWarp(); return; }
            current.Edit.Move(current.Handle, at, new SD.PointF(at.X - current.Last.X, at.Y - current.Last.Y));
            current.Last = at;
            RefreshWarpPreview();
        }

        internal void WarpRelease(SD.PointF at)
        {
            var current = warpDraft;
            if (current == null || !current.Dragging) return;
            if (current.Last != at) WarpMove(at);
            current.Dragging = false;
            view.InvalidateVisual();
        }

        internal bool NudgeWarp(KeyModifiers modifiers, Key key)
        {
            var current = warpDraft;
            if (current == null) return false;
            if (modifiers.HasFlag(KeyModifiers.Alt) || modifiers.HasFlag(KeyModifiers.Shift)) return false;
            SD.PointF direction = key switch
            {
                Key.Left => new SD.PointF(-1, 0),
                Key.Right => new SD.PointF(1, 0),
                Key.Up => new SD.PointF(0, -1),
                Key.Down => new SD.PointF(0, 1),
                _ => SD.PointF.Empty,
            };
            if (direction.IsEmpty) return false;
            float speed = modifiers.HasFlag(KeyModifiers.Control) ? 10 : 1;
            current.Edit.Move(-1, SD.PointF.Empty, new SD.PointF(direction.X * speed, direction.Y * speed));
            RefreshWarpPreview();
            return true;
        }

        internal bool FinishWarp()
        {
            var current = TakeWarp();
            if (current == null) return false;
            try
            {
                if (windowClosed || doc == null || doc != current.Document || doc.Active != current.Layer) return true;
                if (!current.Edit.Modified) return true; // no-op: never touch history
                var oldArtwork = current.Layer.Settings.Artwork;
                var artwork = oldArtwork;
                if (!current.Edit.SelectionOnly && oldArtwork != null)
                {
                    artwork = current.Edit.MapArtworkFrame(oldArtwork);
                    if (current.Edit.IsPerspective && artwork == null)
                    {
                        this.FindControl<TextBlock>("StatusLeft").Text = "Artwork placement needs four distinct, uncrossed corners.";
                        return true;
                    }
                }
                if (current.Edit.SelectionOnly)
                {
                    if (!current.Edit.CommitSelection()) return true;
                }
                else
                {
                    current.Edit.Commit();
                    if (!ReferenceEquals(artwork, oldArtwork))
                        current.Layer.Settings = current.Layer.Settings with { Artwork = artwork };
                }
                current.Document.Commit(current.Edit.Name, pixels: true, selectionOnly: false,
                    preserveLayerAlpha: false, keepText: false);
                view.Refresh();
                UpdateStatus();
                if (oldArtwork != null && artwork == null)
                    this.FindControl<TextBlock>("StatusLeft").Text = "Mesh Warp baked the artwork frame. Mark it again to create a new replaceable frame.";
                return true;
            }
            finally { current.Edit.Dispose(); }
        }

        internal void CancelWarp()
        {
            var current = TakeWarp();
            if (current == null) return;
            current.Edit.Dispose(); // cancel never records history
        }

        private WarpDraft TakeWarp()
        {
            var current = warpDraft;
            if (current == null) return null;
            warpDraft = null;
            current.Document.Changed -= OnWarpDocumentChanged;
            DetachWarpInput();
            if (current.Pointer != null)
            {
                if (current.Pointer.Captured == view) current.Pointer.Capture(null);
                current.Pointer = null;
            }
            current.Preview?.Dispose();
            current.Preview = null;
            current.Dragging = false;
            view?.ClearEditFrame();
            SyncCanvasEditActions();
            return current;
        }

        private void OnWarpDocumentChanged()
        {
            if (warpDraft != null) CancelWarp();
        }

        // ------------------------------------------------------------ composite preview
        private void RefreshWarpPreview()
        {
            var current = warpDraft;
            if (current == null || view == null) return;
            if (current.Document != doc || current.Layer != doc?.Active) { CancelWarp(); return; }
            if (!view.TryEditPreviewViewport(out var bounds, out var size) ||
                size.Width <= 0 || size.Height <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
            {
                view.ClearEditFrame();
                view.InvalidateVisual();
                return;
            }

            if (current.Preview == null || current.Preview.Bounds != bounds || current.Preview.Size != size)
            {
                current.Preview?.Dispose();
                current.Preview = new WarpPreview(current.Document, current.Layer, bounds, size, current.Edit.SelectionOnly);
            }

            var preview = current.Preview;
            if (preview.ActiveIndex < 0) { view.ClearEditFrame(); return; }
            var active = preview.Layers[preview.ActiveIndex];

            using var painted = Px.Clone(active.Bmp);
            var warpedLayer = active.View(painted);
            if (current.Edit.SelectionOnly)
            {
                current.Edit.RenderSelectionInto(painted, bounds);
            }
            else
            {
                float sx = (float)size.Width / bounds.Width;
                float sy = (float)size.Height / bounds.Height;
                using var mapping = new SD2D.Matrix(sx, 0, 0, sy, -bounds.X * sx, -bounds.Y * sy);
                using (var graphics = SD.Graphics.FromImage(painted))
                {
                    graphics.Transform = mapping;
                    current.Edit.Draw(graphics);
                }
                warpedLayer.RasterMask = current.Edit.RenderRasterMask(size.Width, size.Height, mapping);
            }
            preview.Layers[preview.ActiveIndex] = warpedLayer;
            try
            {
                using var frame = Document.Compose(preview.Layers, size.Width, size.Height);
                view.SetEditFrame(frame, bounds);
            }
            finally
            {
                preview.Layers[preview.ActiveIndex] = active;
            }
        }

        // ------------------------------------------------------------ visible guides
        private void DrawWarpGuide(DrawingContext context)
        {
            var current = warpDraft;
            if (current == null || current.Document != doc) return;

            const double unit = 1;
            var outer = new Pen(Brushes.Black, 3 * unit);
            var inner = new Pen(Brushes.White, unit);
            var warp = current.Edit;

            for (int y = 0; y < warp.Rows; y++)
                for (int x = 0; x < warp.Columns; x++)
                {
                    int i = y * warp.Columns + x;
                    if (x + 1 < warp.Columns) Guide(warp.Knots[i], warp.Knots[i + 1]);
                    if (y + 1 < warp.Rows) Guide(warp.Knots[i], warp.Knots[i + warp.Columns]);
                }
            foreach (var knot in warp.Knots) Handle(knot);

            void Guide(SD.PointF a, SD.PointF b)
            {
                var start = ToScreen(a);
                var end = ToScreen(b);
                context.DrawLine(outer, start, end);
                context.DrawLine(inner, start, end);
            }

            void Handle(SD.PointF p)
            {
                var at = ToScreen(p);
                var box = new Rect(at.X - 4 * unit, at.Y - 4 * unit, 8 * unit, 8 * unit);
                context.FillRectangle(Brushes.Black, box);
                context.DrawRectangle(null, inner, box);
            }
        }

        private Point ToScreen(SD.PointF point) =>
            new(view.PanX + point.X * view.Zoom, view.PanY + point.Y * view.Zoom);

        // ------------------------------------------------------------ input wiring
        private void AttachWarpInput()
        {
            if (warpInputAttached || view == null) return;
            warpPressedHandler = OnWarpPointerPressed;
            warpMovedHandler = OnWarpPointerMoved;
            warpReleasedHandler = OnWarpPointerReleased;
            warpCaptureLostHandler = OnWarpCaptureLost;
            warpKeyHandler = OnWarpKeyDown;
            // Tunnel so an active warp is handled before the tool's bubble handlers.
            view.AddHandler(InputElement.PointerPressedEvent, warpPressedHandler, RoutingStrategies.Tunnel);
            view.AddHandler(InputElement.PointerMovedEvent, warpMovedHandler, RoutingStrategies.Tunnel);
            view.AddHandler(InputElement.PointerReleasedEvent, warpReleasedHandler, RoutingStrategies.Tunnel);
            view.AddHandler(InputElement.PointerCaptureLostEvent, warpCaptureLostHandler, RoutingStrategies.Tunnel);
            AddHandler(KeyDownEvent, warpKeyHandler, RoutingStrategies.Tunnel);
            warpInputAttached = true;
        }

        private void DetachWarpInput()
        {
            if (!warpInputAttached || view == null) return;
            view.RemoveHandler(InputElement.PointerPressedEvent, warpPressedHandler);
            view.RemoveHandler(InputElement.PointerMovedEvent, warpMovedHandler);
            view.RemoveHandler(InputElement.PointerReleasedEvent, warpReleasedHandler);
            view.RemoveHandler(InputElement.PointerCaptureLostEvent, warpCaptureLostHandler);
            RemoveHandler(KeyDownEvent, warpKeyHandler);
            warpInputAttached = false;
        }

        private void OnWarpPointerPressed(object sender, PointerPressedEventArgs e)
        {
            var current = warpDraft;
            if (current == null) return;
            if (current.Layer != doc?.Active) { CancelWarp(); return; }
            var properties = e.GetCurrentPoint(view).Properties;
            bool left = properties.IsLeftButtonPressed, right = properties.IsRightButtonPressed;
            if (!left && !right) return;
            // Let the normal pan gestures through untouched.
            if (properties.IsMiddleButtonPressed || spaceDown || tool == PaintTool.Pan) return;

            var at = view.ToImageUnclamped(e.GetPosition(view));
            e.Handled = true;
            if (!WarpPress(at)) return; // An outside click must not paint or commit the warp.

            current.Pointer = e.Pointer;
            current.ReleaseButton = right && !left
                ? PointerUpdateKind.RightButtonReleased
                : PointerUpdateKind.LeftButtonReleased;
            e.Pointer.Capture(view);
            e.Handled = true;
        }

        private void OnWarpPointerMoved(object sender, PointerEventArgs e)
        {
            var current = warpDraft;
            if (current == null) return;
            var point = e.GetPosition(view);
            if (current.Pointer == null || current.Pointer != e.Pointer)
            {
                view.TrackPointer(point, view.ImageRect.Contains(point));
                return;
            }
            var properties = e.GetCurrentPoint(view).Properties;
            bool pressed = current.ReleaseButton == PointerUpdateKind.LeftButtonReleased
                ? properties.IsLeftButtonPressed
                : properties.IsRightButtonPressed;
            if (!pressed) return;
            WarpMove(view.ToImageUnclamped(point));
            view.TrackPointer(point, true);
            e.Handled = true;
        }

        private void OnWarpPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            var current = warpDraft;
            if (current == null || current.Pointer != e.Pointer) return;
            if (e.GetCurrentPoint(view).Properties.PointerUpdateKind != current.ReleaseButton) return;
            WarpRelease(view.ToImageUnclamped(e.GetPosition(view)));
            current.Pointer = null;
            if (e.Pointer.Captured == view) e.Pointer.Capture(null);
            e.Handled = true;
        }

        private void OnWarpCaptureLost(object sender, PointerCaptureLostEventArgs e)
        {
            var current = warpDraft;
            if (current == null || current.Pointer != e.Pointer) return;
            current.Pointer = null;
            current.Dragging = false;
        }

        private void OnWarpKeyDown(object sender, KeyEventArgs e)
        {
            if (warpDraft == null) return;
            if (e.Source is TextBox) return;
            if (e.Key == Key.Enter) { FinishWarp(); e.Handled = true; return; }
            if (e.Key == Key.Escape) { CancelWarp(); e.Handled = true; return; }
            if (NudgeWarp(e.KeyModifiers, e.Key)) e.Handled = true;
        }

    }
}
