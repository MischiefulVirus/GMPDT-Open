// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
            if (localMcpSettingsToggle != null) localMcpSettingsToggle.IsChecked = enabled;
        }

        public object ExecuteAutomation(string command, JsonElement args)
        {
            if (args.ValueKind != JsonValueKind.Object) throw new ArgumentException("Arguments must be an object.");
            if (command == "get_state") return AutomationState();
            if (command == "list_effects") return AutomationEffects(args);
            if (tabDialogOpen) throw new InvalidOperationException("Finish the open close confirmation first.");
            if (ActivePrecisionPane != null && command is not ("new_image" or "open_image" or "select_tab"))
                throw new NotSupportedException("The active document uses 16-bit precision. These automation commands only edit ordinary 8-bit tabs.");
            // Clipboard/paint/structural commands must not modify a stroke's live target
            // buffers or dispose its starting history snapshots between pointer samples.
            if (allLayerErase != null && command is not ("get_preview" or "sample_pixel"))
                FinishStroke();
            if (TryExecuteAutomationLibraries(command, args, out var libraryResult)) return libraryResult;
            if (TryExecuteAutomationWorkflow(command, args, out var workflowResult)) return workflowResult;
            if (TryExecuteAutomationLayerStudio(command, args, out var studioResult)) return studioResult;
            if (HasCanvasDraft && command is not ("get_preview" or "sample_pixel" or "finish_edit" or
                "cancel_edit" or "set_placement" or "update_text" or "close_tab" or "select_tab" or
                "new_image" or "open_image"))
                throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
            if (command == "new_image")
            {
                var created = new Document(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000),
                    !Boolean(args, "transparent", false));
                created.Name = String(args, "name", "Untitled");
                FinishPendingOperation();
                AddDocument(created);
                return new { name = created.Name, width = created.W, height = created.H };
            }
            if (command == "open_image")
            {
                string path = LocalPath(args);
                var opened = DocumentIo.Open(path);
                FinishPendingOperation();
                AddDocument(opened);
                return new { name = opened.Name, width = opened.W, height = opened.H,
                    psdImportNotes = LayeredPsd.GetImportReport(opened)?.Notes.ToArray() };
            }
            if (command is "select_tab" or "close_tab")
            {
                if (documents.Count == 0) throw new InvalidOperationException("There is no ordinary 8-bit image tab.");
                var tab = documents[Integer(args, "index", 0, documents.Count - 1)];
                if (command == "select_tab")
                {
                    if (tab != activeTab) FinishPendingOperation();
                    ActivateDocument(tab);
                }
                else
                {
                    if (tab == activeTab)
                    {
                        EndInteractions();
                        CommitLayerOpacity();
                    }
                    if ((tab.Document.Dirty || (tab == activeTab && HasCanvasDraft)) && !Boolean(args, "discard", false))
                        throw new InvalidOperationException("Save the tab first or pass discard=true.");
                    if (tab == activeTab) CancelCanvasDraft();
                    RemoveDocument(tab);
                }
                return new { ok = true };
            }

            if (doc == null) throw new InvalidOperationException("Open or create an image first.");
            if (command == "get_preview") return AutomationPreview(Integer(args, "maxSize", 32, 1600, 900));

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
                    bool alphaLock = Boolean(args, "alphaLock", layer.Settings.AlphaLock);
                    bool clipped = doc.Cur > 0 && Boolean(args, "clipped", layer.Settings.Clipped);
                    layer.Name = name;
                    layer.Opacity = opacity;
                    layer.Visible = visible;
                    layer.Blend = mode;
                    layer.Settings = layer.Settings with { AlphaLock = alphaLock, Clipped = clipped };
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
            activePrecision = ActivePrecisionPane?.CurrentProject is { } precision
                ? new
                {
                    bitDepth = 16, width = precision.Width, height = precision.Height,
                    layerCount = precision.Count,
                    enabledMaskCount = Enumerable.Range(0, precision.Count).Count(i => precision[i].HasEnabledMask),
                }
                : null,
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
                blend = layer.Blend.ToString(), active = index == doc.Cur,
                alphaLock = layer.Settings.AlphaLock, clipped = layer.Settings.Clipped,
                folder = layer.Settings.FolderName, text = layer.Settings.Text?.Content,
                vector = layer.Settings.Shape != null, adjustment = layer.Settings.Adjustment?.Effect,
                effectStack = layer.Settings.EffectStack,
                layerEffect = layer.Settings.LayerEffect?.Effect
            }).ToArray(),
            history = doc?.Hist.Select(snapshot => snapshot.Name).ToArray(),
            historyIndex = doc?.HI
        };

        private object AutomationEffects(JsonElement args) => Fx.AllEffects
            .Where(effect => effect.Run != null &&
                (!args.TryGetProperty("pluginId", out var pluginId) || effect.PluginPackageId == pluginId.GetString()))
            .Select(effect => new
            {
                id = effect.Key, name = effect.Name, category = effect.Cat, pluginId = effect.PluginPackageId,
                description = effect.Description, kind = effect.PluginKind, supportsLiveLayers = effect.SupportsLiveLayers,
                parameters = effect.Ps.Select(parameter => new
                {
                    name = parameter.Name, min = parameter.Min, max = parameter.Max,
                    defaultValue = EffectParameter(parameter).Def,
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
            float size = Number(args, "size", 0.25f, 500, (float)brushSize);
            int hardness = Integer(args, "hardness", 0, 100, (int)Math.Round(brushHardness));
            int spacing = Integer(args, "spacing", 1, 400, Math.Max(1, brushPreset.DefaultSpacing));
            bool erase = Boolean(args, "erase", false);
            bool antialias = Boolean(args, "antialias", this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true);
            var color = SD.Color.FromArgb(ColorValue(args, "color", primary.ToArgb()));
            var options = new BrushPresetRaster.AutomationOptions(spacing, doc.Mask, erase, doc.Active.Settings.AlphaLock);
            var raster = new BrushPresetRaster(doc.Active.Bmp, doc.W, doc.H,
                erase ? BrushPreset.Builtins[0] : brushPreset, color, secondary, size, hardness, 1, antialias,
                automation: options);
            foreach (var point in points) raster.Add(point);
            raster.Finish();
            if (raster.Modified) doc.Commit("Brush stroke", preserveLayerAlpha: false);
            return new { changed = raster.Modified };
        }

        private object AutomationGradient(JsonElement args)
        {
            GradientRaster.Commit(doc, PositionOf(args.GetProperty("start")), PositionOf(args.GetProperty("end")),
                Integer(args, "mode", 0, 3, GradientModeIndex),
                ColorValue(args, "first", primary.ToArgb()), ColorValue(args, "second", secondary.ToArgb()));
            return new { ok = true };
        }

        private object AutomationApplyEffect(JsonElement args)
        {
            if (doc.Active.Settings.Adjustment != null)
                throw new InvalidOperationException("Select a raster layer.");
            var settings = ReadAutomationEffectSettings(args, requireLive: false);
            var effect = settings.Resolve();
            var result = Fx.RenderEffect(effect, Px.Get(doc.Active.Bmp), doc.W, doc.H, settings.Values, doc.Mask, default)
                ?? throw new InvalidOperationException("The effect did not return any pixels.");
            Px.Set(doc.Active.Bmp, result);
            doc.Commit(effect.Name);
            return new { effect = effect.Name, id = effect.Key };
        }

        private object AutomationSave(JsonElement args)
        {
            string path = LocalPath(args);
            bool overwrite = Boolean(args, "overwrite", false);
            string extension = Path.GetExtension(path).ToLowerInvariant();
            bool layered = DocumentIo.IsLayeredFormat(extension);
            if (!DocumentIo.CanSave(extension))
                throw new ArgumentException("Choose OpenRaster, a layered RGB PSD, or a supported raster export format.");
            if (!overwrite && File.Exists(path))
                throw new IOException("Destination already exists. Use overwrite=true to replace it.");
            if (layered)
            {
                DocumentIo.Save(doc, path);
            }
            else
            {
                using var export = doc.CopyExportComposite();
                DocumentIo.Export(doc, export, path);
            }
            RefreshAutomationUi();
            bool exported = !layered && (doc.Layers.Count > 1 || doc.Active.RasterMask != null);
            if (JpegSourceProtection.Applies(doc)) return new { path, exported, metadataWarning = JpegSourceProtection.CopyWarning };
            return new { path, exported };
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
