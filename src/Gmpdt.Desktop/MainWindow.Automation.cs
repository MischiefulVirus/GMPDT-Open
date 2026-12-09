// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone
{
    /// <summary>Subset of the MCP automation command set that maps onto the Avalonia editor.</summary>
    public sealed partial class MainWindow
    {
        internal void SetLocalMcpEnabled(bool enabled)
        {
            if (enabled)
                automation ??= new AutomationServer(this);
            else
            {
                automation?.Dispose();
                automation = null;
            }
            this.FindControl<MenuItem>("EnableLocalMcp").IsChecked = enabled;
        }

        private void OnEnableLocalMcp(object sender, RoutedEventArgs e) =>
            SetLocalMcpEnabled(((MenuItem)sender).IsChecked);

        public object ExecuteAutomation(string command, JsonElement args)
        {
            if (args.ValueKind != JsonValueKind.Object) throw new ArgumentException("Arguments must be an object.");
            if (command == "get_state") return AutomationState();
            if (command == "list_effects") return AutomationEffects();
            if (tabDialogOpen) throw new InvalidOperationException("Finish the open close confirmation first.");
            if (HasCanvasDraft && command is not ("get_preview" or "sample_pixel" or "finish_edit" or
                "cancel_edit" or "set_placement" or "update_text" or "close_tab"))
                throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
            if (command == "new_image")
            {
                var created = new Document(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000),
                    !Boolean(args, "transparent", false));
                created.Name = String(args, "name", "Untitled");
                AddDocument(created);
                return new { name = created.Name, width = created.W, height = created.H };
            }
            if (command == "open_image")
            {
                string path = LocalPath(args);
                var opened = DocumentIo.Open(path);
                AddDocument(opened);
                return new { name = opened.Name, width = opened.W, height = opened.H };
            }
            if (doc == null) throw new InvalidOperationException("Open or create an image first.");
            if (command == "get_preview") return AutomationPreview(Integer(args, "maxSize", 32, 1600, 900));
            if (command is "select_tab" or "close_tab")
            {
                var tab = documents[Integer(args, "index", 0, documents.Count - 1)];
                if (command == "select_tab") ActivateDocument(tab);
                else
                {
                    if (tab == activeTab)
                    {
                        EndInteractions();
                        CommitLayerOpacity();
                    }
                    if ((tab.Document.Dirty || (tab == activeTab && HasCanvasDraft)) && !Boolean(args, "discard", false))
                        throw new InvalidOperationException("Save the tab first or pass discard=true.");
                    RemoveDocument(tab);
                }
                return new { ok = true };
            }

            if (TryExecuteAutomationDraft(command, args, out var draftResult)) return draftResult;

            switch (command)
            {
                case "sample_pixel":
                {
                    var sample = Boolean(args, "merged", true) ? doc.Composite() : doc.Active.Bmp;
                    var color = sample.GetPixel(Integer(args, "x", 0, doc.W - 1), Integer(args, "y", 0, doc.H - 1));
                    return new { color = "#" + unchecked((uint)color.ToArgb()).ToString("X8") };
                }
                case "add_layer":
                    doc.AddLayer(false);
                    doc.Active.Name = String(args, "name", doc.Active.Name);
                    doc.Commit("Add New Layer");
                    return new { index = doc.Cur };
                case "select_layer":
                    doc.Cur = Integer(args, "index", 0, doc.Layers.Count - 1);
                    RefreshAutomationUi();
                    return new { index = doc.Cur };
                case "set_layer":
                {
                    var layer = doc.Active;
                    string name = String(args, "name", layer.Name);
                    float opacity = Number(args, "opacity", 0, 1, layer.Opacity);
                    bool visible = Boolean(args, "visible", layer.Visible);
                    string blend = String(args, "blend", layer.Blend.ToString());
                    if (!Enum.TryParse<BlendMode>(blend, true, out var mode) || !Enum.IsDefined(mode))
                        throw new ArgumentException("Unknown layer blend mode.");
                    layer.Name = name;
                    layer.Opacity = opacity;
                    layer.Visible = visible;
                    layer.Blend = mode;
                    doc.Commit("Layer Properties", false);
                    RefreshAutomationUi();
                    return new { index = doc.Cur };
                }
                case "history":
                {
                    string action = String(args, "action");
                    if (action == "undo") doc.Undo();
                    else if (action == "redo") doc.Redo();
                    else throw new ArgumentException("Use undo or redo.");
                    return new { index = doc.HI };
                }
                case "select_rectangle":
                {
                    var selected = SD.Rectangle.Intersect(SD.Rectangle.Ceiling(ReadBounds(args)), new SD.Rectangle(0, 0, doc.W, doc.H));
                    if (selected.IsEmpty) throw new ArgumentException("The rectangle does not intersect the canvas.");
                    byte[] mask = new byte[doc.W * doc.H];
                    for (int y = selected.Top; y < selected.Bottom; y++)
                        Array.Fill(mask, (byte)255, y * doc.W + selected.X, selected.Width);
                    doc.SetSelection(mask, SelMode.Replace);
                    doc.Commit("Rectangle Select", false, selectionOnly: true);
                    return new { ok = true };
                }
                case "clear_selection":
                    if (doc.HasSel)
                    {
                        doc.Mask = null;
                        doc.Commit("Deselect All", false, selectionOnly: true);
                    }
                    return new { ok = true };
                case "resize_canvas":
                    doc.CanvasSize(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000), 0, 0);
                    view.Fit();
                    UpdateStatus();
                    return new { width = doc.W, height = doc.H };
                case "paint_stroke":
                    return AutomationStroke(args);
                case "draw_gradient":
                    return AutomationGradient(args);
                case "apply_effect":
                    return AutomationApplyEffect(args);
                case "save_as":
                    return AutomationSave(args);
                default:
                    throw new ArgumentException("Unknown editor command: " + command);
            }
        }

        private object AutomationState() => new
        {
            activeTool = ToolValues[(int)tool].ToString(),
            pendingEdit = AutomationPendingEditState(),
            gradientPending = gradient != null,
            tabs = documents.Select((tab, index) => new
            {
                index, name = tab.Document.Name, path = tab.Document.FilePath, width = tab.Document.W, height = tab.Document.H,
                dirty = tab.Document.Dirty, active = tab == activeTab,
            }).ToArray(),
            layers = doc?.Layers.Select((layer, index) => new
            {
                index, name = layer.Name, visible = layer.Visible, opacity = layer.Opacity,
                blend = layer.Blend.ToString(), active = index == doc.Cur
            }).ToArray(),
            history = doc?.Hist.Select(snapshot => snapshot.Name).ToArray(),
            historyIndex = doc?.HI
        };

        private object AutomationEffects() => Fx.Adjust.Concat(Fx.Effects)
            .Where(effect => effect.Run != null)
            .Select(effect => new
            {
                id = effect.Name, name = effect.Name, category = effect.Cat,
                parameters = effect.Ps.Select(parameter => new
                {
                    name = parameter.Name, min = parameter.Min, max = parameter.Max,
                    defaultValue = parameter.Def,
                    kind = parameter.Color ? "color" : parameter.Choices != null ? "choice" : parameter.Int ? "integer" : "number",
                    choices = parameter.Choices
                }).ToArray()
            }).ToArray();

        private object AutomationPreview(int maxSize)
        {
            var composite = doc.Composite();
            float scale = Math.Min(1f, (float)maxSize / Math.Max(doc.W, doc.H));
            int width = Math.Max(1, (int)(doc.W * scale));
            int height = Math.Max(1, (int)(doc.H * scale));
            using var preview = Px.Make(width, height);
            using (var g = SD.Graphics.FromImage(preview))
            {
                g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(composite, new SD.Rectangle(0, 0, width, height));
            }
            using var bytes = new MemoryStream();
            preview.Save(bytes, SDI.ImageFormat.Png);
            return new
            {
                data = Convert.ToBase64String(bytes.ToArray()), mimeType = "image/png",
                width, height
            };
        }

        private object AutomationStroke(JsonElement args)
        {
            var pointsElement = args.GetProperty("points");
            if (pointsElement.ValueKind != JsonValueKind.Array ||
                pointsElement.GetArrayLength() is < 1 or > 10000)
                throw new ArgumentException("Provide between 1 and 10,000 points.");
            var points = pointsElement.EnumerateArray().Select(PositionOf).ToArray();
            float size = Number(args, "size", 0.25f, 500, 12);
            bool erase = Boolean(args, "erase", false);
            bool antialias = Boolean(args, "antialias", true);
            var color = SD.Color.FromArgb(ColorValue(args, "color", erase ? 0 : unchecked((int)0xFF000000)));
            int[] original = doc.Mask != null ? Px.Get(doc.Active.Bmp) : null;

            using (var g = SD.Graphics.FromImage(doc.Active.Bmp))
            {
                g.SmoothingMode = antialias ? SD.Drawing2D.SmoothingMode.AntiAlias : SD.Drawing2D.SmoothingMode.None;
                if (erase) g.CompositingMode = SD.Drawing2D.CompositingMode.SourceCopy;
                using var brush = new SD.SolidBrush(erase ? SD.Color.Transparent : color);
                float radius = Math.Max(0.5f, size / 2);
                SD.PointF previous = points[0];
                Dab(g, brush, previous, radius);
                float step = Math.Max(0.5f, size * 0.25f);
                foreach (var point in points.Skip(1))
                {
                    float dx = point.X - previous.X, dy = point.Y - previous.Y;
                    float distance = MathF.Sqrt(dx * dx + dy * dy);
                    int count = Math.Max(1, (int)(distance / step));
                    for (int i = 1; i <= count; i++)
                    {
                        var at = new SD.PointF(previous.X + dx * i / count, previous.Y + dy * i / count);
                        Dab(g, brush, at, radius);
                    }
                    previous = point;
                }
            }

            if (original != null)
                Px.Set(doc.Active.Bmp, doc.ApplyMask(original, Px.Get(doc.Active.Bmp)));
            doc.Commit(erase ? "Erase stroke" : "Brush stroke", preserveLayerAlpha: false);
            return new { changed = true };
        }

        private static void Dab(SD.Graphics g, SD.Brush brush, SD.PointF center, float radius)
        {
            g.FillEllipse(brush, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        }

        private object AutomationGradient(JsonElement args)
        {
            var start = PositionOf(args.GetProperty("start"));
            var end = PositionOf(args.GetProperty("end"));
            var first = SD.Color.FromArgb(ColorValue(args, "first", unchecked((int)0xFF000000)));
            var second = SD.Color.FromArgb(ColorValue(args, "second", unchecked((int)0xFFFFFFFF)));
            if (start.X == end.X && start.Y == end.Y) throw new ArgumentException("Start and end must differ.");
            int[] original = doc.Mask != null ? Px.Get(doc.Active.Bmp) : null;
            using (var g = SD.Graphics.FromImage(doc.Active.Bmp))
            {
                Gmpdt.Drawing.GradientPainter.Fill(g, new SD.Rectangle(0, 0, doc.W, doc.H), first, second,
                    (float)(Math.Atan2(end.Y - start.Y, end.X - start.X) * 180 / Math.PI));
            }
            if (original != null)
                Px.Set(doc.Active.Bmp, doc.ApplyMask(original, Px.Get(doc.Active.Bmp)));
            doc.Commit("Gradient");
            return new { ok = true };
        }

        private object AutomationApplyEffect(JsonElement args)
        {
            string requested = String(args, "effect");
            var effect = Fx.Adjust.Concat(Fx.Effects).FirstOrDefault(candidate =>
                candidate.Run != null &&
                (string.Equals(candidate.Name, requested, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(candidate.Cat + ": " + candidate.Name, requested, StringComparison.OrdinalIgnoreCase)));
            if (effect == null) throw new ArgumentException("Unknown effect: " + requested);

            var values = effect.Ps.Select(parameter => parameter.Def).ToArray();
            if (args.TryGetProperty("values", out var valuesElement) && valuesElement.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (var item in valuesElement.EnumerateArray())
                {
                    if (index >= values.Length) break;
                    values[index] = ParameterValue(effect.Ps[index], item);
                    index++;
                }
            }
            if (args.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in parameters.EnumerateObject())
                {
                    int index = Array.FindIndex(effect.Ps, parameter =>
                        string.Equals(parameter.Name, property.Name, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) throw new ArgumentException("Unknown parameter: " + property.Name);
                    values[index] = ParameterValue(effect.Ps[index], property.Value);
                }
            }

            int[] source = Px.Get(doc.Active.Bmp);
            int[] result = effect.Run(source, doc.W, doc.H, values)
                ?? throw new InvalidOperationException("The effect did not return any pixels.");
            if (doc.Mask != null) result = doc.ApplyMask(source, result);
            Px.Set(doc.Active.Bmp, result);
            doc.Commit(effect.Name);
            return new { effect = effect.Name, id = effect.Name };
        }

        private static double ParameterValue(Param parameter, JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Number) return value.GetDouble();
            if (value.ValueKind != JsonValueKind.String) throw new ArgumentException("Parameter values must be numbers or strings.");
            string text = value.GetString();
            if (parameter.Color)
            {
                string hex = text.TrimStart('#');
                if (!uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint argb))
                    throw new ArgumentException("Colors must be #RRGGBB or #AARRGGBB.");
                if (hex.Length == 6) argb |= 0xFF000000;
                return unchecked((int)argb);
            }
            if (parameter.Choices != null)
            {
                int index = Array.FindIndex(parameter.Choices, choice =>
                    string.Equals(choice, text, StringComparison.OrdinalIgnoreCase));
                if (index < 0) throw new ArgumentException($"{parameter.Name} must be one of: {string.Join(", ", parameter.Choices)}");
                return index;
            }
            if (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double parsed))
                throw new ArgumentException(parameter.Name + " must be a number.");
            return parsed;
        }

        private object AutomationSave(JsonElement args)
        {
            string path = LocalPath(args);
            bool overwrite = Boolean(args, "overwrite", false);
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".ora" && !DocumentIo.CanSave(extension))
                throw new ArgumentException("Choose an OpenRaster file or a supported raster export format.");
            if (!overwrite && File.Exists(path))
                throw new IOException("Destination already exists. Use overwrite=true to replace it.");
            if (extension == ".ora")
            {
                DocumentIo.Save(doc, path);
            }
            else
            {
                DocumentIo.Export(doc.Composite(), path);
            }
            RefreshAutomationUi();
            return new { path, exported = extension != ".ora" && doc.Layers.Count > 1 };
        }

        private void RefreshAutomationUi()
        {
            if ((gradient != null && gradient.Layer != doc?.Active) || (shapeDraft != null && shapeDraft.Layer != doc?.Active))
                CancelCanvasDraft();
            view.Refresh();
            RebuildLayerList();
            SyncLayerControls();
            UpdateTitle();
            UpdateStatus();
        }

        private static string LocalPath(JsonElement args)
        {
            string path = String(args, "path");
            if (!Path.IsPathFullyQualified(path))
                throw new ArgumentException("Use an absolute local path.");
            return Path.GetFullPath(path);
        }

        private static SD.PointF PositionOf(JsonElement args) => new(
            Number(args, "x", -20000, 20000, 0), Number(args, "y", -20000, 20000, 0));

        private static SD.RectangleF ReadBounds(JsonElement args) => new(PositionOf(args),
            new SD.SizeF(Number(args, "width", 1, 20000), Number(args, "height", 1, 20000)));

        private static string String(JsonElement args, string name, string fallback = null) =>
            args.TryGetProperty(name, out var value)
                ? value.GetString() ?? throw new ArgumentException(name + " must be text.")
                : fallback ?? throw new ArgumentException("Missing " + name + ".");

        private static bool Boolean(JsonElement args, string name, bool fallback) =>
            args.TryGetProperty(name, out var value) ? value.GetBoolean() : fallback;

        private static int Integer(JsonElement args, string name, int min, int max, int? fallback = null)
        {
            int result = args.TryGetProperty(name, out var value)
                ? value.GetInt32()
                : fallback ?? throw new ArgumentException("Missing " + name + ".");
            if (result < min || result > max) throw new ArgumentOutOfRangeException(name, result, $"Use {min} to {max}.");
            return result;
        }

        private static float Number(JsonElement args, string name, float min, float max, float? fallback = null)
        {
            float result = args.TryGetProperty(name, out var value)
                ? value.GetSingle()
                : fallback ?? throw new ArgumentException("Missing " + name + ".");
            if (!float.IsFinite(result) || result < min || result > max)
                throw new ArgumentOutOfRangeException(name, result, $"Use {min} to {max}.");
            return result;
        }

        private static int ColorValue(JsonElement args, string name, int fallback)
        {
            if (!args.TryGetProperty(name, out _)) return fallback;
            string hex = String(args, name).TrimStart('#');
            if (hex.Length is not (6 or 8) ||
                !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint value))
                throw new ArgumentException(name + " must be #RRGGBB or #AARRGGBB.");
            if (hex.Length == 6) value |= 0xFF000000;
            return unchecked((int)value);
        }
    }
}
