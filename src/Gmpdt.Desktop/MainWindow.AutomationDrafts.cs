// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using SD = System.Drawing;

namespace PaintClone
{
    /// <summary>
    /// Safe local draft-editing subset of the GMPDT MCP command set. These handlers drive the
    /// same PendingPlacement/PendingText/PendingSelectionTransform drafts as the interactive
    /// canvas, so staging, preview, Finish and Cancel are not re-implemented here. Nothing is
    /// written to a document until the matching Finish path runs.
    /// </summary>
    public sealed partial class MainWindow
    {
        internal bool HasAutomationPendingDraft => HasCanvasDraft;
        internal bool HasAutomationTextDraft => HasTextDraft;

        /// <summary>
        /// Routing seam for the root dispatcher. Returns false for commands this slice does not
        /// own so the caller can fall through to the existing switch.
        /// </summary>
        internal bool TryExecuteAutomationDraft(string command, JsonElement args, out object result)
        {
            result = null;
            switch (command)
            {
                case "place_image": result = AutomationPlaceImage(args); return true;
                case "set_placement": result = AutomationSetPlacement(args); return true;
                case "draw_text": result = AutomationDrawText(args); return true;
                case "update_text": result = AutomationUpdateText(args); return true;
                case "finish_edit": result = AutomationFinishEdit(); return true;
                case "cancel_edit": result = AutomationCancelEdit(); return true;
                case "transform_selection": result = AutomationTransformSelection(args); return true;
                default: return false;
            }
        }

        /// <summary>
        /// Pending draft description for get_state/routing parity. Uses the same bounds the
        /// interactive canvas would report and returns null when nothing is staged.
        /// </summary>
        internal object AutomationPendingEditState()
        {
            if (placement is { } currentPlacement)
                return PendingEdit(currentPlacement.Name, currentPlacement.Bounds);
            if (textDraft is { } text)
                return PendingEdit("Text", text.Layout?.Bounds ??
                    new SD.RectangleF(text.Origin, SD.SizeF.Empty));
            if (selectionTransform is { } transform)
                return PendingEdit(transform.Name, transform.Bounds);
            if (shapeDraft is { } shape)
                return PendingEdit(ToolNames[(int)shape.Tool], shape.Bounds);
            if (gradient is { } gradientDraft)
                return PendingEdit("Gradient", SD.RectangleF.FromLTRB(
                    Math.Min(gradientDraft.Start.X, gradientDraft.End.X),
                    Math.Min(gradientDraft.Start.Y, gradientDraft.End.Y),
                    Math.Max(gradientDraft.Start.X, gradientDraft.End.X),
                    Math.Max(gradientDraft.Start.Y, gradientDraft.End.Y)));
            if (HasWarp) return PendingEdit("Warp", SD.RectangleF.Empty);
            return null;
        }

        private static object PendingEdit(string name, SD.RectangleF bounds) => new
        {
            name, x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height,
        };

        // ------------------------------------------------------------------ place_image

        private object AutomationPlaceImage(JsonElement args)
        {
            RequireNoPendingAutomationDraft();
            var document = doc ?? throw new InvalidOperationException("Open or create an image first.");

            string path = LocalPath(args);
            string target = String(args, "target", "new_layer");
            if (target is not ("new_layer" or "active_layer"))
                throw new ArgumentException("Invalid placement target.");
            var location = PositionOf(args);
            bool expand = Boolean(args, "expand", false);
            bool finish = Boolean(args, "finish", false);
            bool newLayer = target == "new_layer";
            string name = Path.GetFileNameWithoutExtension(path);

            SD.Bitmap bitmap;
            if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
            {
                using var layered = Ora.Load(path);
                bitmap = Px.Clone(layered.Composite());
            }
            else
            {
                bitmap = DocumentIo.OpenLocalRaster(path);
            }

            if (bitmap == null)
                throw new InvalidOperationException("The image could not be loaded.");

            // MCP receives an explicit expansion decision and does not open a confirmation dialog.
            StageAutomationPlacement(document, bitmap, name, newLayer, expand, location);

            if (finish) FinishPlacement();
            return new { pending = HasCanvasDraft };
        }

        private void StageAutomationPlacement(Document document, SD.Bitmap bitmap, string name,
            bool newLayer, bool expand, SD.PointF position)
        {
            var current = new PendingPlacement(document, bitmap, name, newLayer, expand, position);
            int sampling = this.FindControl<ComboBox>("PlacementSampling")?.SelectedIndex ?? 0;
            current.Sampling = ImageResampling.At(Math.Clamp(sampling, 0, ImageResampling.Names.Length - 1));
            placement = current;
            try
            {
                SyncCanvasEditActions();
                RefreshPlacementPreview();
            }
            catch
            {
                CancelPlacement();
                throw;
            }
            view.Focus();
        }

        // ------------------------------------------------------------------ set_placement

        private object AutomationSetPlacement(JsonElement args)
        {
            if (placement is null && selectionTransform is null && shapeDraft is null)
                throw new InvalidOperationException("There is no pending rectangular placement.");

            var bounds = ReadBounds(args);
            bool hasResampling = args.TryGetProperty("resampling", out _);

            if (placement is { } currentPlacement)
            {
                if (hasResampling)
                    currentPlacement.Sampling = ImageResampling.At(
                        ImageResampling.IndexOf(String(args, "resampling", "")));
                currentPlacement.Bounds = bounds;
                RefreshPlacementPreview();
                return new { pending = true };
            }

            if (selectionTransform is { } transform)
            {
                if (hasResampling)
                    throw new InvalidOperationException("This placement does not support resampling.");
                transform.Bounds = bounds;
                RefreshSelectionTransformPreview();
                return new { pending = true };
            }

            var shape = shapeDraft;
            if (shape.IsLine)
                throw new InvalidOperationException("There is no pending rectangular placement.");
            if (hasResampling)
                throw new InvalidOperationException("This placement does not support resampling.");
            shape.Points[0] = bounds.Location;
            shape.Points[1] = new SD.PointF(bounds.Right, bounds.Bottom);
            shape.Last = bounds.Location;
            RefreshShapePreview();
            return new { pending = true };
        }

        // ------------------------------------------------------------------ draw_text / update_text

        private object AutomationDrawText(JsonElement args)
        {
            RequireNoPendingAutomationDraft();
            var document = doc ?? throw new InvalidOperationException("Open or create an image first.");
            if (canvasTextInput == null)
                throw new InvalidOperationException("The text tool is not available.");

            var position = PositionOf(args);
            string text = String(args, "text");
            float size = Number(args, "size", 1, 500,
                (float)(textFontSize?.Value ?? 24));
            string font = String(args, "font", (textFamily?.SelectedItem as string) ?? "Arial");
            int color = ColorValue(args, "color", primary.ToArgb());
            bool finish = Boolean(args, "finish", true);
            bool editable = Boolean(args, "editableLayer", false) ||
                document.Active.Settings.Adjustment != null;

            SelectTool((int)PaintTool.Text);

            var fonts = (textFamily?.ItemsSource?.Cast<string>() ?? Enumerable.Empty<string>()).ToArray();
            string resolved = fonts.FirstOrDefault(item =>
                string.Equals(item, font, StringComparison.OrdinalIgnoreCase)) ?? font;
            if (!fonts.Contains(resolved, StringComparer.Ordinal))
                textFamily.ItemsSource = fonts.Append(resolved)
                    .OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
            textFamily.SelectedItem = resolved;
            textFontSize.Value = (decimal)Math.Clamp(size, 1, 500);
            primary = SD.Color.FromArgb(color);
            UpdateSwatches();
            editableText.IsChecked = editable;

            StartTextEditor(new PendingText(document, position, reverse: false,
                editable: editable, existing: false), text);
            if (finish) FinishTextDraft();
            return new { pending = HasCanvasDraft };
        }

        private object AutomationUpdateText(JsonElement args)
        {
            if (textDraft is not { } current)
                throw new InvalidOperationException("There is no pending text draft.");

            string updated = String(args, "text", canvasTextInput.Text ?? "");
            var position = new SD.PointF(
                Number(args, "x", -20000, 20000, current.Origin.X),
                Number(args, "y", -20000, 20000, current.Origin.Y));

            current.Origin = position;
            canvasTextInput.Text = updated;
            canvasTextInput.CaretIndex = updated.Length;
            RefreshTextDraft();
            return new { pending = true };
        }

        // ------------------------------------------------------------------ finish / cancel

        private object AutomationFinishEdit()
        {
            bool finished = HasCanvasDraft;
            FinishCanvasDraft();
            return new { finished };
        }

        private object AutomationCancelEdit()
        {
            bool canceled = HasCanvasDraft;
            CancelCanvasDraft();
            return new { canceled };
        }

        // ------------------------------------------------------------------ transform_selection

        private object AutomationTransformSelection(JsonElement args)
        {
            RequireNoPendingAutomationDraft();
            var document = doc ?? throw new InvalidOperationException("Open or create an image first.");
            if (!document.HasSel)
                throw new InvalidOperationException("Create a selection first.");

            var bounds = ReadBounds(args);
            string mode = String(args, "mode", "move_pixels");
            if (mode is not ("move_pixels" or "copy_pixels" or "outline"))
                throw new ArgumentException("Unknown transformation mode.");
            bool finish = Boolean(args, "finish", false);

            var current = new PendingSelectionTransform(document,
                pixels: mode != "outline", copy: mode == "copy_pixels") { Bounds = bounds };
            selectionTransform = current;
            try
            {
                SyncCanvasEditActions();
                RefreshSelectionTransformPreview();
            }
            catch
            {
                CancelSelectionTransform();
                throw;
            }

            if (finish) FinishSelectionTransform();
            return new { pending = HasCanvasDraft };
        }

        private void RequireNoPendingAutomationDraft()
        {
            if (HasCanvasDraft)
                throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
        }
    }
}
