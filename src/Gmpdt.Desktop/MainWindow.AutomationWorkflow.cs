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
    /// Workflow automation commands ported from WinForms WorkflowAutomation.cs
    /// (get_editor, set_editor, edit_selection, edit_image, edit_layers, timelapse),
    /// StudioAutomation.cs (resize_selection) and Automation.cs (draw_shape).
    /// The integration dispatcher owns document guards and forwarding.
    /// </summary>
    public sealed partial class MainWindow
    {
        internal bool TryExecuteAutomationWorkflow(string command, JsonElement args, out object result)
        {
            result = null;
            switch (command)
            {
                case "get_editor":
                    result = EditorOptions();
                    return true;
                case "set_editor":
                {
                    string requested = String(args, "tool", ToolNames[(int)tool]);
                    int index = Array.FindIndex(ToolNames, name =>
                        name.Equals(requested, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) throw new ArgumentException("Unknown tool. Use get_editor.");
                    float size = Number(args, "brushSize", 0.25f, 500, (float)brushSize);
                    int hardness = Integer(args, "hardness", 0, 100, (int)Math.Round(brushHardness));
                    var wantedPrimary = SD.Color.FromArgb(ColorValue(args, "primary", primary.ToArgb()));
                    var wantedSecondary = SD.Color.FromArgb(ColorValue(args, "secondary", secondary.ToArgb()));
                    SelectTool(index);
                    var width = this.FindControl<NumericUpDown>("BrushSize");
                    if (width != null)
                        width.Value = Math.Clamp((decimal)size, width.Minimum, width.Maximum);
                    brushSize = size;
                    brushHardness = hardness;
                    primary = wantedPrimary;
                    secondary = wantedSecondary;
                    UpdateSwatches();
                    result = EditorOptions();
                    return true;
                }
            }

            if (command is not ("edit_selection" or "edit_image" or "edit_layers" or "timelapse"
                or "resize_selection" or "draw_shape")) return false;
            var document = doc ?? throw new InvalidOperationException("Open or create an image first.");
            if (HasCanvasDraft) throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");

            switch (command)
            {
                case "edit_selection":
                    return EditSelectionCommand(document, args, out result);
                case "edit_image":
                {
                    string action = String(args, "action");
                    switch (action)
                    {
                        case "resize":
                            document.Resize(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000),
                                ImageResampling.At(ImageResampling.IndexOf(String(args, "resampling", "Bicubic"))));
                            break;
                        case "crop_selection":
                            if (!document.CropToSelection()) throw new InvalidOperationException("Create a selection first.");
                            break;
                        case "flip_horizontal": document.FlipImage(true); break;
                        case "flip_vertical": document.FlipImage(false); break;
                        case "rotate":
                            int degrees = Integer(args, "degrees", 90, 270);
                            if (degrees % 90 != 0) throw new ArgumentException("Use 90, 180, or 270.");
                            document.Rotate(degrees);
                            break;
                        case "flatten": document.Flatten(); break;
                        default: throw new ArgumentException("Unknown image action.");
                    }
                    break;
                }
                case "edit_layers":
                {
                    string action = String(args, "action");
                    switch (action)
                    {
                        case "duplicate": document.DuplicateLayer(); break;
                        case "delete": document.DeleteLayer(); break;
                        case "merge_down": document.MergeDown(); break;
                        case "move_up": document.MoveLayer(1); break;
                        case "move_down": document.MoveLayer(-1); break;
                        case "flip_horizontal": document.FlipLayer(true); break;
                        case "flip_vertical": document.FlipLayer(false); break;
                        default: throw new ArgumentException("Unknown layer action.");
                    }
                    break;
                }
                case "timelapse":
                    return TimelapseCommand(document, args, out result);
                case "resize_selection":
                {
                    if (document.Mask == null) throw new InvalidOperationException("Create a selection first.");
                    bool expand = Boolean(args, "expand", true);
                    var resized = SelectionMask.Morph(document.Mask, document.W, document.H,
                        Integer(args, "radius", 1, 400), expand);
                    document.Mask = resized.Any(mask => mask != 0) ? resized : null;
                    document.Commit(expand ? "Expand Selection" : "Contract Selection", false, selectionOnly: true);
                    RefreshAutomationUi();
                    result = new { selected = document.HasSel };
                    return true;
                }
                case "draw_shape":
                    return DrawShapeCommand(document, args, out result);
            }

            result = new
            {
                width = document.W, height = document.H, layers = document.Layers.Count,
                activeLayer = document.Cur, hasSelection = document.HasSel, dirty = document.Dirty,
            };
            RefreshAutomationUi();
            return true;
        }

        private bool EditSelectionCommand(Document document, JsonElement args, out object result)
        {
            result = null;
            string action = String(args, "action");
            switch (action)
            {
                case "all": document.SelectAll(); break;
                case "invert": document.InvertSelection(); break;
                case "fill":
                    int fill = ColorValue(args, "color", primary.ToArgb());
                    EditSelectionPixels("Fill Selection", fill);
                    result = new { changed = true };
                    return true;
                case "erase":
                    EditSelectionPixels("Erase Selection", 0);
                    result = EditorOptions();
                    return true;
                default: throw new ArgumentException("Unknown selection action.");
            }
            document.Commit(action == "all" ? "Select All" : "Invert Selection", false, selectionOnly: true);
            RefreshAutomationUi();
            result = new
            {
                width = document.W, height = document.H, layers = document.Layers.Count,
                activeLayer = document.Cur, hasSelection = document.HasSel, dirty = document.Dirty,
            };
            return true;
        }

        private bool TimelapseCommand(Document document, JsonElement args, out object result)
        {
            result = null;
            string action = String(args, "action");
            if (action == "record")
            {
                if (!document.Timelapse.Recording) ToggleTimelapseRecording();
            }
            else if (action == "pause")
            {
                if (document.Timelapse.Recording) ToggleTimelapseRecording();
            }
            else if (action == "export")
            {
                if (document.Timelapse.Count < 2)
                    throw new InvalidOperationException("At least two recorded frames are required.");
                string path = LocalPath(args);
                if (!Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Choose a .gif path.");
                int fps = Integer(args, "fps", 1, 30, 12);
                bool overwrite = Boolean(args, "overwrite", false);
                if (File.Exists(path) && !overwrite) throw new IOException("File already exists.");
                string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    var card = Boolean(args, "includeSummary", true) ? EditTimelapse.ProjectCard.From(document) : null;
                    EditTimelapse.SaveGif(temp, document.Timelapse.Snapshot(),
                        EditTimelapse.FrameSize(document.W, document.H), fps, card);
                    File.Move(temp, path, overwrite);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
                result = new { path, frames = document.Timelapse.Count };
                return true;
            }
            else if (action is not ("record" or "pause" or "status"))
                throw new ArgumentException("Unknown timelapse action.");

            result = new
            {
                recording = document.Timelapse.Recording, frames = document.Timelapse.Count,
                activeEditingSeconds = document.Timelapse.ActiveEditing.TotalSeconds,
                captureFailed = document.Timelapse.CaptureFailed,
            };
            return true;
        }

        private bool DrawShapeCommand(Document document, JsonElement args, out object result)
        {
            result = null;
            string shape = String(args, "shape");
            int shapeIndex = Array.FindIndex(OriginalShapeGeometry.Names.ToArray(), item =>
                string.Equals(item, shape, StringComparison.OrdinalIgnoreCase));
            if (shapeIndex < 0 || shapeIndex == 4)
                throw new ArgumentException("Use a named geometric shape or line.");
            var bounds = ReadBounds(args);
            int first = ColorValue(args, "color", primary.ToArgb());
            int second = ColorValue(args, "fillColor", secondary.ToArgb());
            float width = Number(args, "strokeWidth", 0.25f, 500, (float)brushSize);
            int fill = Integer(args, "fill", 0, 2,
                this.FindControl<ComboBox>("ShapeFill")?.SelectedIndex ?? 0);
            bool finish = Boolean(args, "finish", true);

            var shapeTool = ShapeTools[shapeIndex];
            SelectTool((int)shapeTool);
            primary = SD.Color.FromArgb(first);
            secondary = SD.Color.FromArgb(second);
            UpdateSwatches();
            var widthControl = this.FindControl<NumericUpDown>("BrushSize");
            if (widthControl != null)
                widthControl.Value = Math.Clamp((decimal)width, widthControl.Minimum, widthControl.Maximum);
            brushSize = width;
            var shapeFill = this.FindControl<ComboBox>("ShapeFill");
            if (shapeFill != null) shapeFill.SelectedIndex = fill;

            var edit = new PendingShape(document, shapeTool, bounds.Location, false,
                Boolean(args, "editableLayer", false), existing: false);
            var points = edit.Points;
            float dx = bounds.Width, dy = bounds.Height;
            points[1] = new SD.PointF(bounds.Location.X + dx, bounds.Location.Y + dy);
            points[2] = new SD.PointF(bounds.Location.X + dx / 3, bounds.Location.Y + dy / 3);
            points[3] = new SD.PointF(bounds.Right - dx / 3, bounds.Bottom - dy / 3);
            edit.Initial = false;
            shapeDraft = edit;
            SyncCanvasEditActions();
            RefreshShapePreview();
            if (finish) FinishShape();
            result = new { pending = HasCanvasDraft };
            return true;
        }

        private object EditorOptions() => new
        {
            tool = ToolNames[(int)tool], tools = ToolNames,
            brush = brushPreset.Name, brushSize, hardness = (int)Math.Round(brushHardness),
            spacing = brushPreset.DefaultSpacing,
            brushBrowserOpen = this.FindControl<Control>("BrushPane")?.IsVisible == true,
            primary = $"#{(uint)primary.ToArgb():X8}", secondary = $"#{(uint)secondary.ToArgb():X8}",
        };
    }
}
