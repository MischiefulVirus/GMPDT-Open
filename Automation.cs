using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PaintClone.Mcp;

namespace PaintClone
{
    partial class MainForm
    {
        private ToolStripMenuItem automationToggle;
        private CancellationTokenSource automationStop;

        private void ToggleAutomation(bool enabled)
        {
            automationToggle.Checked = enabled;
            if (!enabled)
            {
                automationStop?.Cancel();
                automationStop?.Dispose();
                automationStop = null;
                return;
            }
            if (automationStop != null) return;
            automationStop = new CancellationTokenSource();
            var token = automationStop.Token;
            _ = Task.Run(() => RunAutomation(token), token);
        }

        private async Task RunAutomation(CancellationToken token)
        {
            string endpoint = "paintclone.editor." + Environment.ProcessId;
            var utf8 = new UTF8Encoding(false);
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(endpoint, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var reader = new StreamReader(pipe, utf8, false, 4096, true);
                    using var writer = new StreamWriter(pipe, utf8, 4096, true) { AutoFlush = true };
                    object result;
                    try
                    {
                        using var readDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                        readDeadline.CancelAfter(TimeSpan.FromSeconds(10));
                        string line = await new BoundedLineReader(reader, 2_000_000).ReadLineAsync(readDeadline.Token).ConfigureAwait(false);
                        if (line == null) continue;
                        using var message = JsonDocument.Parse(line);
                        string name = message.RootElement.GetProperty("name").GetString();
                        var args = message.RootElement.GetProperty("arguments");
                        if (args.ValueKind != JsonValueKind.Object) throw new ArgumentException("Arguments must be an object.");
                        object value = await OnEditorThread(name, args, token).ConfigureAwait(false);
                        result = new { ok = true, value };
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { continue; }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        result = new { ok = false, error = ex.Message };
                    }
                    await writer.WriteLineAsync(JsonSerializer.Serialize(result).AsMemory(), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
                catch (IOException ex)
                {
                    Trace.WriteLine(ex);
                    try { await Task.Delay(100, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
            }
        }

        private Task<object> OnEditorThread(string name, JsonElement args, CancellationToken token)
        {
            var result = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            BeginInvoke((Action)(() =>
            {
                if (token.IsCancellationRequested) { result.TrySetCanceled(token); return; }
                try
                {
                    if (!Enabled || Application.OpenForms.Cast<Form>().Any(form => form != this && form.Modal))
                        throw new InvalidOperationException("Close the editor dialog before sending commands.");
                    result.TrySetResult(ExecuteAutomation(name, args));
                }
                catch (Exception ex) { result.TrySetException(ex); }
            }));
            return result.Task.WaitAsync(token);
        }

        private object ExecuteAutomation(string command, JsonElement args)
        {
            var doc = Doc;
            if (command == "get_state")
                return new
                {
                    activeTool = ActiveTool.Name,
                    pendingEdit = pendingEdit == null ? null : new
                    {
                        name = pendingEdit.Name, x = pendingEdit.Bounds.X, y = pendingEdit.Bounds.Y,
                        width = pendingEdit.Bounds.Width, height = pendingEdit.Bounds.Height
                    },
                    gradientPending = ActiveTool is GradTool { Dragging: true },
                    tabs = tabs.ItemsList.Select((tab, index) => new
                    {
                        index, name = tab.Document.Name, path = tab.Document.FilePath,
                        width = tab.Document.W, height = tab.Document.H, dirty = tab.Document.Dirty,
                        active = tab == tabs.Selected
                    }).ToArray(),
                    layers = doc?.Layers.Select((layer, index) => new
                    {
                        index, name = layer.Name, visible = layer.Visible, opacity = layer.Opacity,
                        blend = layer.Blend.ToString(), active = index == doc.Cur, alphaLock = layer.Settings.AlphaLock,
                        clipped = layer.Settings.Clipped, folder = layer.Settings.FolderName,
                        text = layer.Settings.Text?.Content, vector = layer.Settings.Shape != null,
                        adjustment = layer.Settings.Adjustment?.Effect, layerEffect = layer.Settings.LayerEffect?.Effect
                    }).ToArray(),
                    history = doc?.Hist.Select(snapshot => snapshot.Name).ToArray(), historyIndex = doc?.HI
                };

            if (command == "list_plugins")
                return new
                {
                    apiVersion = PluginHost.ApiVersion, error = PluginHost.CatalogError,
                    plugins = PluginHost.Packages.Select(package => new
                    {
                        id = package.Manifest?.Id, name = package.Manifest?.Name ?? Path.GetFileName(package.Folder),
                        version = package.Manifest?.Version, description = package.Manifest?.Description,
                        enabled = package.Enabled, status = package.Status,
                        renderError = package.RenderError, effects = package.Effects.Select(effect => effect.Key).ToArray()
                    }).ToArray()
                };

            if (command == "list_effects")
                return Fx.AllEffects.Where(effect => effect.Run != null &&
                    (!args.TryGetProperty("pluginId", out var pluginId) || effect.PluginPackageId == pluginId.GetString())).Select(effect => new
                {
                    id = effect.Key, name = effect.Name, category = effect.Cat, pluginId = effect.PluginPackageId,
                    description = effect.Description, kind = effect.PluginKind, supportsLiveLayers = effect.SupportsLiveLayers,
                    parameters = effect.Ps.Select(p => new { name = p.Name, min = p.Min, max = p.Max, defaultValue = EffectParameter(p).Def, kind = p.Color ? "color" : p.Choices != null ? "choice" : p.Int ? "integer" : "number", choices = p.Choices })
                }).ToArray();

            if (command == "new_image")
            {
                FinishPendingOperation();
                var created = new Document(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000),
                    !Boolean(args, "transparent", false));
                created.Name = String(args, "name", "Untitled");
                AddDoc(created);
                return new { name = created.Name };
            }
            if (command == "open_image")
            {
                string path = LocalPath(args);
                var opened = OpenDocument(path);
                FinishPendingOperation();
                AddDoc(opened);
                return new { name = opened.Name };
            }
            if (command is "select_tab" or "close_tab")
            {
                var tab = tabs.ItemsList[Integer(args, "index", 0, tabs.ItemsList.Count - 1)];
                if (command == "select_tab")
                {
                    if (tab != tabs.Selected) FinishPendingOperation();
                    tabs.Select(tab);
                }
                else
                {
                    bool hasPending = pendingEdit?.Document == tab.Document || (tab == tabs.Selected && HasPendingOperation);
                    if ((tab.Document.Dirty || hasPending) && !Boolean(args, "discard", false))
                        throw new InvalidOperationException("Save the tab first or pass discard=true.");
                    if (hasPending) CancelPendingOperation();
                    tabs.Remove(tab);
                    tab.Document.Dispose();
                    RefreshUI();
                }
                return new { ok = true };
            }

            if (TryWorkflowAutomation(command, args, out var workflowResult)) return workflowResult;
            if (TryStudioAutomation(command, args, out var studioResult)) return studioResult;
            if (doc == null) throw new InvalidOperationException("Open or create an image first.");
            if (command is not ("get_preview" or "sample_pixel" or "finish_edit" or "cancel_edit" or "set_placement" or "update_text")
                && HasPendingOperation)
                throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");

            switch (command)
            {
                case "finish_edit": return new { finished = FinishPendingOperation() };
                case "cancel_edit":
                    bool canceled = HasPendingOperation;
                    CancelPendingOperation();
                    return new { canceled };
                case "add_layer":
                    doc.AddLayer(false);
                    doc.Active.Name = String(args, "name", doc.Active.Name);
                    doc.Commit("Add New Layer");
                    return new { index = doc.Cur };
                case "select_layer":
                    doc.Cur = Integer(args, "index", 0, doc.Layers.Count - 1);
                    RefreshUI();
                    return new { index = doc.Cur };
                case "set_layer":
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
                    layer.Settings = layer.Settings with
                    {
                        AlphaLock = Boolean(args, "alphaLock", layer.Settings.AlphaLock),
                        Clipped = doc.Cur > 0 && Boolean(args, "clipped", layer.Settings.Clipped)
                    };
                    doc.Commit("Layer Properties", false);
                    return new { index = doc.Cur };
                case "history":
                    if (String(args, "action") == "undo") doc.Undo();
                    else if (String(args, "action") == "redo") doc.Redo();
                    else throw new ArgumentException("Use undo or redo.");
                    return new { index = doc.HI };
                case "place_image":
                    string path = LocalPath(args);
                    string target = String(args, "target", "new_layer");
                    if (target is not ("new_layer" or "active_layer")) throw new ArgumentException("Invalid placement target.");
                    var location = Position(args);
                    bool expand = Boolean(args, "expand", false);
                    bool finishPlacement = Boolean(args, "finish", false);
                    Bitmap bitmap;
                    if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
                    {
                        using var image = Ora.Load(path);
                        bitmap = Px.Clone(image.Composite());
                    }
                    else bitmap = LoadBitmap(path);
                    PlaceBitmap(bitmap, Path.GetFileNameWithoutExtension(path), target == "new_layer", location, expand);
                    if (finishPlacement) FinishCanvasEdit();
                    return new { pending = HasCanvasEdit };
                case "set_placement":
                    if (pendingEdit == null || pendingEdit is TextCanvasEdit or ShapeCanvasEdit { Line: true })
                        throw new InvalidOperationException("There is no pending rectangular placement.");
                    var placementBounds = ReadBounds(args);
                    if (args.TryGetProperty("resampling", out _))
                    {
                        if (pendingEdit is not ImageCanvasEdit)
                            throw new InvalidOperationException("This placement does not support resampling.");
                        placementSampling.SelectedIndex = ImageResampling.IndexOf(String(args, "resampling", ""));
                    }
                    pendingEdit.Bounds = placementBounds;
                    Canvas.Invalidate();
                    return new { pending = true };
                case "update_text":
                    if (pendingEdit is not TextCanvasEdit textEdit)
                        throw new InvalidOperationException("There is no pending text draft.");
                    string updated = String(args, "text", textEdit.Text);
                    var textPosition = new PointF(Number(args, "x", -20000, 20000, textEdit.Bounds.X),
                        Number(args, "y", -20000, 20000, textEdit.Bounds.Y));
                    textEdit.Bounds.Location = textPosition;
                    draftText.Text = updated;
                    draftText.SelectionStart = updated.Length;
                    UpdateTextDraft();
                    return new { pending = true };
                case "select_rectangle":
                    var selected = Rectangle.Intersect(Rectangle.Ceiling(ReadBounds(args)), new Rectangle(0, 0, doc.W, doc.H));
                    if (selected.IsEmpty) throw new ArgumentException("The rectangle does not intersect the canvas.");
                    byte[] mask = new byte[doc.W * doc.H];
                    for (int y = selected.Top; y < selected.Bottom; y++)
                        Array.Fill(mask, (byte)255, y * doc.W + selected.X, selected.Width);
                    doc.SetSelection(mask, SelMode.Replace);
                    doc.Commit("Rectangle Select", false, selectionOnly: true);
                    return new { ok = true };
                case "clear_selection":
                    if (doc.HasSel)
                    {
                        doc.Mask = null;
                        doc.Commit("Deselect All", false, selectionOnly: true);
                    }
                    return new { ok = true };
                case "transform_selection":
                    if (!doc.HasSel) throw new InvalidOperationException("Create a selection first.");
                    var transformed = ReadBounds(args);
                    string transform = String(args, "mode", "move_pixels");
                    if (transform is not ("move_pixels" or "copy_pixels" or "outline"))
                        throw new ArgumentException("Unknown transformation mode.");
                    bool finishTransform = Boolean(args, "finish", false);
                    BeginCanvasEdit(new SelectionCanvasEdit(this, doc, transform != "outline", transform == "copy_pixels")
                    {
                        Bounds = transformed
                    });
                    if (finishTransform) FinishCanvasEdit();
                    return new { pending = HasCanvasEdit };
                case "resize_canvas":
                    doc.CanvasSize(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000), 0, 0);
                    Canvas.Fit(true);
                    return new { width = doc.W, height = doc.H };
                case "draw_text":
                    var position = Position(args);
                    string text = String(args, "text");
                    float fontSize = Number(args, "size", 1, 500, O.TextFont.SizeInPoints);
                    string font = String(args, "font", O.TextFont.Name);
                    int textColor = ColorValue(args, "color", Primary.ToArgb());
                    bool finishText = Boolean(args, "finish", true);
                    SetTool("Text");
                    SetTextFont(new Font(font, fontSize));
                    Primary = Color.FromArgb(textColor);
                    bool editableText = Boolean(args, "editableLayer", false) || doc.Active.Settings.Adjustment != null;
                    BeginCanvasEdit(new TextCanvasEdit(this, doc, position, false, editableText));
                    draftText.Text = text;
                    draftText.SelectionStart = draftText.TextLength;
                    UpdateTextDraft();
                    if (finishText) FinishCanvasEdit();
                    return new { pending = HasCanvasEdit };
                case "draw_shape":
                    string shape = String(args, "shape");
                    int shapeIndex = Array.FindIndex(ShapeCanvasEdit.Names, item => string.Equals(item, shape, StringComparison.OrdinalIgnoreCase));
                    if (shapeIndex < 0 || shapeIndex == 4) throw new ArgumentException("Use a named geometric shape or line.");
                    var bounds = ReadBounds(args);
                    int first = ColorValue(args, "color", Primary.ToArgb());
                    int second = ColorValue(args, "fillColor", Secondary.ToArgb());
                    float width = Number(args, "strokeWidth", 0.25f, 500, O.Width);
                    int fill = Integer(args, "fill", 0, 2, O.Fill);
                    bool finishShape = Boolean(args, "finish", true);
                    SetTool(ShapeCanvasEdit.Names[shapeIndex]);
                    Primary = Color.FromArgb(first);
                    Secondary = Color.FromArgb(second);
                    widthControl.Value = (decimal)width;
                    shapeFill.SelectedIndex = fill;
                    var edit = new ShapeCanvasEdit(this, doc, ShapeCanvasEdit.Names[shapeIndex], shapeIndex, bounds.Location, false, Boolean(args, "editableLayer", false));
                    edit.SetInitialEnd(new PointF(bounds.Right, bounds.Bottom), false);
                    edit.Initial = false;
                    BeginCanvasEdit(edit);
                    if (finishShape) FinishCanvasEdit();
                    return new { pending = HasCanvasEdit };
                case "paint_stroke":
                    var points = args.GetProperty("points");
                    if (points.ValueKind != JsonValueKind.Array || points.GetArrayLength() is < 1 or > 10000)
                        throw new ArgumentException("Provide between 1 and 10,000 points.");
                    var pathPoints = points.EnumerateArray().Select(Position).ToArray();
                    var brush = new Opts
                    {
                        Width = Number(args, "size", 0.25f, 500, O.Width),
                        Hardness = Integer(args, "hardness", 0, 100, O.Hardness),
                        Spacing = Integer(args, "spacing", 1, 400, O.Spacing),
                        AA = Boolean(args, "antialias", O.AA), BrushPattern = O.BrushPattern,
                        BrushBlend = O.BrushBlend, PixelClipping = O.PixelClipping, Brush = O.Brush
                    };
                    brush.TextFont.Dispose();
                    var stroke = new BrushStroke(doc, brush, Color.FromArgb(ColorValue(args, "color", Primary.ToArgb())),
                        Secondary, Boolean(args, "erase", false), false);
                    foreach (var point in pathPoints) stroke.Add(point);
                    if (stroke.Modified) doc.Commit("Brush stroke", preserveLayerAlpha: false);
                    return new { changed = stroke.Modified };
                case "draw_gradient":
                    GradientRaster.Commit(doc, Position(args.GetProperty("start")), Position(args.GetProperty("end")),
                        Integer(args, "mode", 0, 3, O.Grad), ColorValue(args, "first", Primary.ToArgb()),
                        ColorValue(args, "second", Secondary.ToArgb()));
                    return new { ok = true };
                case "apply_effect":
                    if (doc.Active.Settings.Adjustment != null) throw new InvalidOperationException("Select a raster layer.");
                    var effectSettings = ReadEffectSettings(args);
                    var effect = effectSettings.Resolve();
                    var pixels = Fx.RenderEffect(effect, Px.Get(doc.Active.Bmp), doc.W, doc.H, effectSettings.Values, doc.Mask, default);
                    Px.Set(doc.Active.Bmp, pixels);
                    doc.Commit(effect.Name);
                    return new { effect = effect.Name, id = effect.Key };
                case "sample_pixel":
                    var sample = Boolean(args, "merged", true) ? doc.Composite() : doc.Active.Bmp;
                    Color c = sample.GetPixel(Integer(args, "x", 0, doc.W - 1), Integer(args, "y", 0, doc.H - 1));
                    return new { color = "#" + unchecked((uint)c.ToArgb()).ToString("X8") };
                case "get_preview":
                    using (var bitmapPreview = MakeAutomationPreview(doc, Integer(args, "maxSize", 32, 1600, 900)))
                    using (var bytes = new MemoryStream())
                    {
                        bitmapPreview.Save(bytes, ImageFormat.Png);
                        return new { data = Convert.ToBase64String(bytes.ToArray()), mimeType = "image/png",
                            width = bitmapPreview.Width, height = bitmapPreview.Height };
                    }
                case "save_as":
                    return SaveFromAutomation(doc, LocalPath(args), Boolean(args, "overwrite", false));
                default: throw new ArgumentException("Unknown editor command: " + command);
            }
        }

        private static Bitmap MakeAutomationPreview(Document doc, int max)
        {
            float scale = Math.Min(1, (float)max / Math.Max(doc.W, doc.H));
            var bitmap = Px.Make(Math.Max(1, (int)(doc.W * scale)), Math.Max(1, (int)(doc.H * scale)));
            using var g = Graphics.FromImage(bitmap);
            EditorTheme.DrawThumbnail(g, doc.Composite(), new Rectangle(Point.Empty, bitmap.Size));
            return bitmap;
        }

        private object SaveFromAutomation(Document doc, string path, bool overwrite)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".ora" && !ImageCodecs.CanSave(extension)) throw new ArgumentException("Choose an OpenRaster file or a supported raster export format.");
            if (!overwrite && File.Exists(path)) throw new IOException("Destination already exists. Use overwrite=true to replace it.");
            string temp = Path.Combine(Path.GetDirectoryName(path), $".paintclone-{Guid.NewGuid():N}.tmp");
            try
            {
                if (extension == ".ora") Ora.Save(doc, temp);
                else ImageCodecs.Save(doc.Composite(), temp, extension);
                File.Move(temp, path, overwrite);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }

            bool exported = extension != ".ora" && doc.Layers.Count > 1;
            if (!exported)
            {
                doc.FilePath = path;
                doc.Name = Path.GetFileName(path);
                doc.MarkSaved();
                RefreshUI();
            }
            return new { path, exported };
        }

        private static string LocalPath(JsonElement args)
        {
            string path = String(args, "path");
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
                || path.Length < 3 || path[1] != ':' || path.AsSpan(2).IndexOf(':') >= 0)
                throw new ArgumentException("Use an absolute path on a local Windows drive.");
            string full = Path.GetFullPath(path);
            if (new DriveInfo(Path.GetPathRoot(full)).DriveType == DriveType.Network)
                throw new ArgumentException("Network drives are unsupported.");
            return full;
        }

        private static string String(JsonElement args, string name, string fallback = null) =>
            args.TryGetProperty(name, out var value) ? value.GetString() ?? throw new ArgumentException(name + " must be text.")
                : fallback ?? throw new ArgumentException("Missing " + name + ".");

        private static bool Boolean(JsonElement args, string name, bool fallback) =>
            args.TryGetProperty(name, out var value) ? value.GetBoolean() : fallback;

        private static int Integer(JsonElement args, string name, int min, int max, int? fallback = null)
        {
            int result = args.TryGetProperty(name, out var val) ? val.GetInt32()
                : fallback ?? throw new ArgumentException("Missing " + name + ".");
            if (result < min || result > max) throw new ArgumentOutOfRangeException(name, result, $"Use {min} to {max}.");
            return result;
        }

        private static float Number(JsonElement args, string name, float min, float max, float? fallback = null)
        {
            float result = args.TryGetProperty(name, out var val) ? val.GetSingle()
                : fallback ?? throw new ArgumentException("Missing " + name + ".");
            if (!float.IsFinite(result) || result < min || result > max)
                throw new ArgumentOutOfRangeException(name, result, $"Use {min} to {max}.");
            return result;
        }

        private static PointF Position(JsonElement args) => new PointF(
            Number(args, "x", -20000, 20000, 0), Number(args, "y", -20000, 20000, 0));

        private static RectangleF ReadBounds(JsonElement args) => new RectangleF(Position(args),
            new SizeF(Number(args, "width", 1, 20000), Number(args, "height", 1, 20000)));

        private static int ColorValue(JsonElement args, string prop, int fallback)
        {
            if (!args.TryGetProperty(prop, out _)) return fallback;
            string hex = String(args, prop).TrimStart('#');
            if (hex.Length is not (6 or 8) ||
                !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint value))
                throw new ArgumentException(prop + " must be #RRGGBB or #AARRGGBB.");
            if (hex.Length == 6) value |= 0xFF000000;
            return unchecked((int)value);
        }
    }
}

