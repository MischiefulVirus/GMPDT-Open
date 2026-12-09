// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed class PendingGradient(Document document, SD.PointF start, bool reverse)
        {
            public Document Document { get; } = document;
            public Layer Layer { get; } = document.Active;
            public SD.PointF Start { get; set; } = start;
            public SD.PointF End { get; set; } = start;
            public bool Reverse { get; } = reverse;
            public bool MoveStart { get; set; }
            public SD.PointF GrabOffset { get; set; }
            public IPointer Pointer { get; set; }
            public PointerUpdateKind ReleaseButton { get; set; }
            public GradientPreview Preview { get; set; }
        }

        private PendingGradient gradient;
        private int GradientModeIndex => this.FindControl<ComboBox>("GradientMode").SelectedIndex;

        private void BeginGradient(PointerPressedEventArgs e, SD.PointF at, bool rightButton)
        {
            if (gradient?.Pointer != null) return;
            if (gradient != null)
            {
                float radius = (float)(9 / view.Zoom);
                bool nearStart = NearGradientHandle(gradient.Start, at, radius);
                bool nearEnd = NearGradientHandle(gradient.End, at, radius);
                if (nearStart || nearEnd)
                {
                    gradient.MoveStart = nearStart && !nearEnd;
                    var handle = gradient.MoveStart ? gradient.Start : gradient.End;
                    gradient.GrabOffset = new SD.PointF(handle.X - at.X, handle.Y - at.Y);
                }
                else FinishGradient();
            }

            gradient ??= new PendingGradient(doc, at, rightButton);
            gradient.Pointer = e.Pointer;
            gradient.ReleaseButton = rightButton ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased;
            e.Pointer.Capture(view);
            view.SetGradientGuide(gradient.Start, gradient.End);
            SyncCanvasEditActions();
        }

        private static bool NearGradientHandle(SD.PointF handle, SD.PointF point, float radius) =>
            Math.Abs(handle.X - point.X) <= radius && Math.Abs(handle.Y - point.Y) <= radius;

        private void MoveGradient(Point point, KeyModifiers modifiers)
        {
            var at = view.ToImageUnclamped(point);
            var end = new SD.PointF(at.X + gradient.GrabOffset.X, at.Y + gradient.GrabOffset.Y);
            if (modifiers.HasFlag(KeyModifiers.Shift))
            {
                var anchor = gradient.MoveStart ? gradient.End : gradient.Start;
                double dx = end.X - anchor.X, dy = end.Y - anchor.Y;
                double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                double length = Math.Sqrt(dx * dx + dy * dy);
                end = new SD.PointF(anchor.X + (float)(Math.Cos(angle) * length), anchor.Y + (float)(Math.Sin(angle) * length));
            }

            if (end == (gradient.MoveStart ? gradient.Start : gradient.End)) return;
            if (gradient.MoveStart) gradient.Start = end;
            else gradient.End = end;
            RefreshGradientPreview();
        }

        private void RefreshGradientPreview()
        {
            var current = gradient;
            if (current == null) return;
            view.SetGradientGuide(current.Start, current.End);
            if (!current.Layer.Visible || current.Layer.Opacity <= 0) return;

            if (current.Preview == null)
            {
                if (!view.TryEditPreviewViewport(out var bounds, out var size)) return;
                current.Preview = new GradientPreview(doc, bounds, size);
            }

            var (first, second) = GradientColors(current);
            using var frame = current.Preview.Render(current.Start, current.End, GradientModeIndex, first, second);
            view.SetEditFrame(frame, current.Preview.Bounds);
        }

        private (int First, int Second) GradientColors(PendingGradient current) => current.Reverse
            ? (secondary.ToArgb(), primary.ToArgb()) : (primary.ToArgb(), secondary.ToArgb());

        private void SyncCanvasEditActions()
        {
            this.FindControl<Button>("FinishEditAction").IsEnabled = HasCanvasDraft;
            this.FindControl<Button>("CancelEditAction").IsEnabled = HasCanvasDraft;
            var actions = this.FindControl<StackPanel>("CanvasEditActions");
            if (actions != null)
                actions.IsVisible = placement != null || selectionTransform != null ||
                    tool == PaintTool.Gradient || IsShapeTool || IsMoveTool || tool == PaintTool.Text || HasTextDraft || HasWarp;
            var sampling = this.FindControl<ComboBox>("PlacementSampling");
            if (sampling != null) sampling.IsVisible = placement != null;
            var selectionSampling = this.FindControl<ComboBox>("SelectionTransformSampler");
            if (selectionSampling != null)
                selectionSampling.IsVisible = placement == null && (selectionTransform?.Pixels == true ||
                    tool == PaintTool.MoveSelectedPixels);
        }

        private void FinishGradient()
        {
            var current = gradient;
            if (current == null) return;
            var (first, second) = GradientColors(current);
            CancelGradient();
            if (doc == current.Document && doc.Active == current.Layer)
                GradientRaster.Commit(doc, current.Start, current.End, GradientModeIndex, first, second);
        }

        private void CancelGradient()
        {
            var current = gradient;
            if (current == null) return;
            gradient = null;
            current.Preview?.Dispose();
            view.ClearEditFrame();
            SyncCanvasEditActions();
            if (current.Pointer?.Captured == view) current.Pointer.Capture(null);
        }

        private void OnGradientModeChanged(object sender, SelectionChangedEventArgs e) => RefreshGradientPreview();

        private void OnFinishEdit(object sender, RoutedEventArgs e)
        {
            FinishCanvasDraft();
            view.Focus();
        }

        private void OnCancelEdit(object sender, RoutedEventArgs e)
        {
            CancelCanvasDraft();
            view.Focus();
        }
    }
}
