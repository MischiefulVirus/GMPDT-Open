// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone
{
    /// <summary>
    /// Avalonia automation for the studio layer commands ported from the WinForms
    /// <c>StudioAutomation.TryStudioAutomation</c> block: editable adjustment and layer effects,
    /// reopening text/vector metadata, mesh/perspective warp, active-layer PNG and CMYK export,
    /// and QR placement. Every path reuses the real editor actions and never shows a dialog.
    /// </summary>
    public sealed partial class MainWindow
    {
        internal bool TryExecuteAutomationLayerStudio(string command, JsonElement args, out object result)
        {
            result = null;
            if (command is not ("set_adjustment" or "set_layer_effect" or "edit_text_layer" or "edit_vector_layer" or
                "warp_layer" or "export_layer_png" or "export_cmyk" or "place_qr")) return false;
            if (args.ValueKind != JsonValueKind.Object) throw new ArgumentException("Arguments must be an object.");

            var document = doc ?? throw new InvalidOperationException("Open or create an image first.");
            if (HasCanvasDraft) throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");

            switch (command)
            {
                case "set_adjustment":
                {
                    bool create = Boolean(args, "create", true);
                    if (!create && document.Active.Settings.Adjustment == null)
                        throw new InvalidOperationException("Select an existing adjustment layer first.");
                    PutAdjustment(document, ReadAutomationEffectSettings(args, requireLive: true), create);
                    RefreshAutomationUi();
                    result = new { index = document.Cur, name = document.Active.Name };
                    break;
                }
                case "set_layer_effect":
                {
                    if (document.Active.Settings.Adjustment != null)
                        throw new InvalidOperationException("Choose a raster, text, or vector layer.");
                    var settings = Boolean(args, "remove", false)
                        ? null
                        : ReadAutomationEffectSettings(args, requireLive: true);
                    document.Active.Settings = document.Active.Settings with { LayerEffect = settings, EffectStack = null };
                    document.Commit("Editable Layer Effect", false);
                    RefreshAutomationUi();
                    result = new { effect = settings?.Effect };
                    break;
                }
                case "edit_text_layer":
                {
                    if (document.Active.Settings.Text == null)
                        throw new InvalidOperationException("No editable text on the active layer.");
                    OnEditTextLayer(null, null);
                    result = new { pending = HasTextDraft };
                    break;
                }
                case "edit_vector_layer":
                {
                    if (document.Active.Settings.Shape == null)
                        throw new InvalidOperationException("No editable shape on the active layer.");
                    OpenVectorLayer();
                    result = new { pending = HasVectorDraft };
                    break;
                }
                case "warp_layer":
                {
                    if (document.Active.Settings.Adjustment != null)
                        throw new InvalidOperationException("Choose a raster layer first.");
                    bool perspective = Boolean(args, "perspective", false);
                    bool finish = Boolean(args, "finish", false);
                    if (!args.TryGetProperty("points", out var knots) || knots.ValueKind != JsonValueKind.Array ||
                        knots.GetArrayLength() != (perspective ? 4 : 9))
                        throw new ArgumentException("Provide 4 perspective points or 9 mesh points in row-major order.");
                    var points = knots.EnumerateArray().Select(PositionOf).ToArray();
                    StartWarp(perspective);
                    if (warpDraft?.Edit is not { } draft)
                        throw new InvalidOperationException("Could not start the warp.");
                    for (int index = 0; index < points.Length; index++)
                        draft.Move(index, points[index], SD.PointF.Empty);
                    if (finish) FinishWarp();
                    else RefreshWarpPreview();
                    result = new { pending = HasWarp };
                    break;
                }
                case "place_qr":
                {
                    string text = String(args, "text");
                    if (text.Length == 0 || text.Length > QrMaximumTextLength)
                        throw new ArgumentException("Provide 1 to 1000 characters.");
                    int scale = Integer(args, "scale", QrMinimumModuleSize, QrMaximumModuleSize, QrDefaultModuleSize);
                    var image = CreateQrBitmap(text, scale);
                    if (!StageQrPlacement(image, "QR Code", true, PositionOf(args), Boolean(args, "expand", false)))
                        throw new InvalidOperationException("Could not stage the QR code placement.");
                    if (Boolean(args, "finish", false)) FinishPlacement();
                    result = new { pending = HasPlacement };
                    break;
                }
                case "export_layer_png":
                case "export_cmyk":
                {
                    string path = LocalPath(args);
                    if (command == "export_layer_png" && document.Active.Settings.Adjustment != null)
                        throw new InvalidOperationException(
                            "Adjustment layers contain effects. Export the composite to include them.");
                    string extension = Path.GetExtension(path).ToLowerInvariant();
                    if (command == "export_cmyk" ? extension is not (".tif" or ".tiff") : extension != ".png")
                        throw new ArgumentException("Choose the expected export extension.");
                    bool overwrite = Boolean(args, "overwrite", false);
                    string directory = Path.GetDirectoryName(path);
                    if (string.IsNullOrEmpty(directory)) directory = ".";
                    string staging = Path.Combine(directory, ".gmpdt-" + Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        if (command == "export_cmyk")
                        {
                            using var flat = document.CopyExportComposite();
                            CmykTiffWriter.Save(staging, flat);
                        }
                        else
                        {
                            if (document.Active.Settings.Draft)
                                throw new InvalidOperationException("Draft layers are not exported. Remove the draft flag first.");
                            document.Active.Bmp.Save(staging, SDI.ImageFormat.Png);
                        }
                        File.Move(staging, path, overwrite);
                    }
                    finally
                    {
                        if (File.Exists(staging)) File.Delete(staging);
                    }
                    result = new { path };
                    break;
                }
            }
            return true;
        }

        /// <summary>
        /// Stages the generated QR raster as a floating "QR Code" placement on a new layer without
        /// the oversized-image prompt: the <paramref name="expand"/> argument decides the canvas
        /// policy exactly like the WinForms <c>PlaceBitmap</c> call. Ownership of
        /// <paramref name="bitmap"/> transfers here.
        /// </summary>
        private bool StageQrPlacement(SD.Bitmap bitmap, string name, bool newLayer, SD.PointF position, bool expand)
        {
            if (bitmap == null) return false;
            if (windowClosed)
            {
                bitmap.Dispose();
                return false;
            }
            var document = doc;
            if (document == null)
            {
                bitmap.Dispose();
                return false;
            }

            var current = new PendingPlacement(document, bitmap, name, newLayer, expand, position);
            int sampling = this.FindControl<ComboBox>("PlacementSampling")?.SelectedIndex ?? 0;
            current.Sampling = ImageResampling.At(Math.Clamp(sampling, 0, ImageResampling.Names.Length - 1));
            placement = current;
            SyncCanvasEditActions();
            RefreshPlacementPreview();
            view.Focus();
            return true;
        }

        /// <summary>
        /// Faithful port of the WinForms <c>ReadEffectSettings</c>: resolve the live-capable effect,
        /// start from palette-resolved defaults, then accept either a complete ordered values array
        /// or named parameter overrides, validated through the shared effect metadata.
        /// </summary>
        private LiveAdjustment ReadAutomationEffectSettings(JsonElement args, bool requireLive)
        {
            var effect = Fx.FindEffect(String(args, "effect"));
            if (effect == null) throw new ArgumentException("Unknown effect ID or built-in name. Use list_effects.");
            if (requireLive && !effect.SupportsLiveLayers)
                throw new ArgumentException("This effect does not support editable layer effects or adjustment layers.");
            var values = effect.Ps.Select(parameter => EffectParameter(parameter).Def).ToArray();
            bool positional = args.TryGetProperty("values", out var input);
            bool named = args.TryGetProperty("parameters", out var parameters);
            if (positional && named) throw new ArgumentException("Use either values or parameters.");
            if (positional)
            {
                if (input.ValueKind != JsonValueKind.Array || input.GetArrayLength() != values.Length)
                    throw new ArgumentException("Supply one value for each effect parameter.");
                int index = 0;
                foreach (var item in input.EnumerateArray())
                    values[index] = ReadAutomationEffectValue(effect.Ps[index++], item);
            }
            if (named)
            {
                if (parameters.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Parameters must be an object keyed by parameter name.");
                var seen = new HashSet<int>();
                foreach (var item in parameters.EnumerateObject())
                {
                    int index = Array.FindIndex(effect.Ps,
                        parameter => string.Equals(parameter.Name, item.Name, StringComparison.OrdinalIgnoreCase));
                    if (index < 0 || !seen.Add(index))
                        throw new ArgumentException("Unknown or duplicate parameter: " + item.Name);
                    values[index] = ReadAutomationEffectValue(effect.Ps[index], item.Value);
                }
            }
            return new LiveAdjustment(effect.Key, values);
        }

        private static double ReadAutomationEffectValue(Param parameter, JsonElement item)
        {
            double value;
            if (item.ValueKind == JsonValueKind.String && parameter.Color)
                value = ColorValue(JsonSerializer.SerializeToElement(new { color = item.GetString() }), "color", 0);
            else if (item.ValueKind == JsonValueKind.String && parameter.Choices != null)
                value = Array.FindIndex(parameter.Choices,
                    choice => string.Equals(choice, item.GetString(), StringComparison.OrdinalIgnoreCase));
            else if (item.ValueKind != JsonValueKind.Number || !item.TryGetDouble(out value))
                throw new ArgumentException("Invalid value for " + parameter.Name + ".");
            if (!Fx.IsValidParameter(parameter, value))
                throw new ArgumentException("Invalid value for " + parameter.Name + ".");
            return value;
        }
    }
}
