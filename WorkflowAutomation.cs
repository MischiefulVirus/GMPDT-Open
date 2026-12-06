using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PaintClone
{
    partial class MainForm
    {
        bool TryWorkflowAutomation(string command, JsonElement args, out object result)
        {
            result = null;
            switch (command)
            {
                case "get_editor":
                    result = EditorOptions();
                    return true;
                case "set_editor":
                    string tool = String(args, "tool", ActiveTool.Name);
                    var selected = tools.FirstOrDefault(item => item.Name.Equals(tool, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException("Unknown tool. Use get_editor.");
                    float size = Number(args, "brushSize", .25f, 500, O.Width);
                    int hardness = Integer(args, "hardness", 0, 100, O.Hardness);
                    var primary = Color.FromArgb(ColorValue(args, "primary", Primary.ToArgb()));
                    var secondary = Color.FromArgb(ColorValue(args, "secondary", Secondary.ToArgb()));
                    SetTool(selected.Name);
                    widthControl.Value = (decimal)size;
                    hardnessControl.Value = hardness;
                    Primary = primary;
                    Secondary = secondary;
                    result = EditorOptions();
                    return true;
                case "list_brushes":
                    result = BrushPreset.Builtins.Concat(customBrushes).Select(brush => new
                    {
                        brush.Name, brush.DefaultSize, brush.DefaultHardness, brush.Taper, brush.Stabilization,
                        brush.Grain, brush.Scatter, custom = customBrushes.Contains(brush)
                    }).ToArray();
                    return true;
                case "detect_plugins":
                    RefreshPlugins();
                    result = new { count = PluginHost.Packages.Count };
                    return true;
            }

            if (command is not ("edit_selection" or "edit_image" or "edit_layers" or "timelapse")) return false;
            var doc = Doc ?? throw new InvalidOperationException("Open or create an image first.");
            if (HasPendingOperation) throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
            string action = String(args, "action");
            switch (command)
            {
                case "edit_selection":
                    switch (action)
                    {
                        case "all": doc.SelectAll(); break;
                        case "invert": doc.InvertSelection(); break;
                        case "fill":
                            int fill = ColorValue(args, "color", Primary.ToArgb());
                            PixelOp("Fill Selection", _ => fill);
                            result = new { changed = true };
                            return true;
                        case "erase": PixelOp("Erase Selection", _ => 0); result = EditorOptions(); return true;
                        default: throw new ArgumentException("Unknown selection action.");
                    }
                    doc.Commit(action == "all" ? "Select All" : "Invert Selection", false, selectionOnly: true);
                    break;
                case "edit_image":
                    switch (action)
                    {
                        case "resize": doc.Resize(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000),
                            ImageResampling.At(ImageResampling.IndexOf(String(args, "resampling", "Bicubic")))); break;
                        case "crop_selection": if (!doc.CropToSelection()) throw new InvalidOperationException("Create a selection first."); break;
                        case "flip_horizontal": doc.FlipImage(true); break;
                        case "flip_vertical": doc.FlipImage(false); break;
                        case "rotate":
                            int degrees = Integer(args, "degrees", 90, 270);
                            if (degrees % 90 != 0) throw new ArgumentException("Use 90, 180, or 270.");
                            doc.Rotate(degrees);
                            break;
                        case "flatten": doc.Flatten(); break;
                        default: throw new ArgumentException("Unknown image action.");
                    }
                    break;
                case "edit_layers":
                    switch (action)
                    {
                        case "duplicate": doc.DuplicateLayer(); break;
                        case "delete": doc.DeleteLayer(); break;
                        case "merge_down": doc.MergeDown(); break;
                        case "move_up": doc.MoveLayer(1); break;
                        case "move_down": doc.MoveLayer(-1); break;
                        case "flip_horizontal": doc.FlipLayer(true); break;
                        case "flip_vertical": doc.FlipLayer(false); break;
                        default: throw new ArgumentException("Unknown layer action.");
                    }
                    break;
                case "timelapse":
                    if (action == "record" && !doc.Timelapse.Recording) ToggleTimelapse();
                    else if (action == "pause" && doc.Timelapse.Recording) ToggleTimelapse();
                    else if (action == "export")
                    {
                        if (doc.Timelapse.Count < 2) throw new InvalidOperationException("At least two recorded frames are required.");
                        string path = LocalPath(args);
                        if (!Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("Choose a .gif path.");
                        int fps = Integer(args, "fps", 1, 30, 12);
                        bool overwrite = Boolean(args, "overwrite", false);
                        if (File.Exists(path) && !overwrite) throw new IOException("File already exists.");
                        string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
                        try
                        {
                            var card = Boolean(args, "includeSummary", true) ? EditTimelapse.ProjectCard.From(doc) : null;
                            EditTimelapse.SaveGif(temp, doc.Timelapse.Snapshot(), EditTimelapse.FrameSize(doc.W, doc.H), fps, card);
                            File.Move(temp, path, overwrite);
                        }
                        finally { if (File.Exists(temp)) File.Delete(temp); }
                        result = new { path, frames = doc.Timelapse.Count };
                        return true;
                    }
                    else if (action is not ("record" or "pause" or "status")) throw new ArgumentException("Unknown timelapse action.");
                    result = new { recording = doc.Timelapse.Recording, frames = doc.Timelapse.Count,
                        activeEditingSeconds = doc.Timelapse.ActiveEditing.TotalSeconds, captureFailed = doc.Timelapse.CaptureFailed };
                    return true;
            }
            result = new { width = doc.W, height = doc.H, layers = doc.Layers.Count, activeLayer = doc.Cur, hasSelection = doc.HasSel, dirty = doc.Dirty };
            return true;
        }

        object EditorOptions() => new
        {
            tool = ActiveTool.Name, tools = tools.Select(tool => tool.Name).ToArray(),
            brush = O.Brush.Name, brushSize = O.Width, hardness = O.Hardness, spacing = O.Spacing,
            brushBrowserOpen = brushBrowser?.Visible == true,
            primary = $"#{(uint)Primary.ToArgb():X8}", secondary = $"#{(uint)Secondary.ToArgb():X8}"
        };
    }
}
