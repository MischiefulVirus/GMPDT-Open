// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// Avalonia parity for the palette and brush automation in the WinForms
        /// <c>StudioAutomation.cs</c> / <c>WorkflowAutomation.cs</c>. Every case reuses the live
        /// editor actions (the active <see cref="PaletteStore"/>, <see cref="CustomBrushLibrary"/>,
        /// shared palette encoders and brush loader) so the result shapes match the reference.
        ///
        /// <c>list_plugins</c> reports the loaded catalog; <c>detect_plugins</c> uses the same
        /// explicit trusted refresh as the plugin manager. It never installs or authorizes packages.
        /// </summary>
        internal bool TryExecuteAutomationLibraries(string command, JsonElement args, out object result)
        {
            result = null;
            switch (command)
            {
                case "get_palette":
                    result = new
                    {
                        name = PaletteName,
                        colors = PaletteSwatches.Select((swatch, index) => new
                        {
                            index,
                            name = swatch.Name,
                            hex = swatch.Hex,
                            argb = "#" + swatch.Argb.ToString("X8", CultureInfo.InvariantCulture),
                        }).ToArray(),
                    };
                    return true;
                case "list_palettes":
                    result = new
                    {
                        activeId = PaletteId,
                        activeName = PaletteName,
                        defaultPalette = PaletteInfo(PaletteLibrary.DefaultPalette),
                        professional = PaletteLibrary.BuiltIns.Select(PaletteInfo).ToArray(),
                        fullSize = PaletteLibrary.FullSize.Select(PaletteInfo).ToArray(),
                        imported = EnsurePaletteStore().LoadImported().Select(PaletteInfo).ToArray(),
                    };
                    return true;
                case "select_palette":
                {
                    string requested = String(args, "id");
                    var selected = PaletteLibrary.DefaultPalette.Id.Equals(requested, StringComparison.OrdinalIgnoreCase)
                        ? PaletteLibrary.DefaultPalette
                        : PaletteLibrary.BuiltIns.Concat(PaletteLibrary.FullSize).Concat(EnsurePaletteStore().LoadImported())
                            .FirstOrDefault(preset => preset.Id.Equals(requested, StringComparison.OrdinalIgnoreCase));
                    if (selected == null) throw new ArgumentException("Unknown palette id. Use list_palettes.");
                    SetPalette(selected.Name, selected.Colors, append: false, selected.Id);
                    result = new { id = selected.Id, name = selected.Name, count = selected.Colors.Length };
                    return true;
                }
                case "load_palette":
                {
                    string path = LocalPath(args);
                    bool append = Boolean(args, "append", false);
                    if (!TryImportPaletteFile(path, append, out string error))
                        throw new ArgumentException(error);
                    result = new { name = PaletteName, count = paletteColors.Count };
                    return true;
                }
                case "save_palette":
                {
                    string path = LocalPath(args);
                    PaletteFiles.Save(path, paletteName, paletteColors, Boolean(args, "overwrite", false));
                    result = new { path };
                    return true;
                }
                case "use_swatch":
                {
                    int index = Integer(args, "index", 0, paletteColors.Count - 1);
                    UsePaletteSwatch(index, Boolean(args, "secondary", false));
                    result = new { ok = true };
                    return true;
                }
                case "load_brush":
                {
                    string path = LocalPath(args);
                    if (!TryImportBrushFile(path, out string error))
                        throw new ArgumentException(error);
                    result = new { name = brushPreset.Name, hasTip = brushPreset.Tip != null };
                    return true;
                }
                case "list_brushes":
                {
                    var custom = CustomBrushPresets;
                    result = BrushPreset.Builtins.Concat(AnimeBrushPresets.All).Concat(custom).Select(brush => new
                    {
                        brush.Name, brush.DefaultSize, brush.DefaultHardness, brush.Taper, brush.Stabilization,
                        brush.Grain, brush.Scatter, custom = custom.Contains(brush),
                        collection = AnimeBrushPresets.CollectionFor(brush), useCase = AnimeBrushPresets.UseCaseFor(brush),
                    }).ToArray();
                    return true;
                }
                case "select_brush":
                {
                    string name = String(args, "name");
                    var selected = BrushPreset.Builtins.Concat(AnimeBrushPresets.All).Concat(CustomBrushPresets)
                        .FirstOrDefault(brush => brush.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (selected == null) throw new ArgumentException("Unknown brush preset. Use list_brushes.");
                    SelectCustomBrushPreset(selected);
                    if (tool != PaintTool.Recolor) RevealSelectedBrush(selected);
                    else if (AnimeBrushPresets.CollectionFor(selected) is { } collection &&
                        brushCollectionBox != null)
                        brushCollectionBox.SelectedItem = AnimeBrushPresets.Collections.Single(item => item.Name == collection);
                    result = new { name = selected.Name };
                    return true;
                }
                case "detect_plugins":
                    RefreshPlugins();
                    result = new { count = PluginHost.Packages.Count };
                    return true;
                case "list_plugins":
                    result = new
                    {
                        apiVersion = PluginHost.ApiVersion,
                        error = PluginHost.CatalogError,
                        plugins = PluginHost.Packages.Select(package => new
                        {
                            id = package.Manifest?.Id,
                            name = package.Manifest?.Name ?? Path.GetFileName(package.Folder),
                            version = package.Manifest?.Version,
                            description = package.Manifest?.Description,
                            enabled = package.Enabled,
                            status = package.Status,
                            renderError = package.RenderError,
                            effects = package.Effects.Select(effect => effect.Key).ToArray(),
                        }).ToArray(),
                    };
                    return true;
            }
            return false;
        }

        private static object PaletteInfo(PalettePreset preset) => new
        {
            id = preset.Id,
            name = preset.Name,
            count = preset.Colors.Length,
            credit = preset.Credit,
            source = preset.Source,
            description = preset.Description,
        };
    }
}
