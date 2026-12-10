// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia.Controls;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Use the editor's own command artwork, not a platform-specific symbol font.
    // Unknown commands and status messages intentionally have no fallback glyph.
    private static readonly Dictionary<string, string> CommandMenuGlyphs = new(StringComparer.Ordinal)
    {
            ["New"] = "New",
            ["Open"] = "Open",
            ["Import From File"] = "Open",
            ["Save"] = "Save",
            ["Save Layout"] = "Save",
            ["Save As"] = "Save As",
            ["Export"] = "Export",
            ["Batch Export and Cover Variants"] = "Export",
            ["Export Active Layer as PNG"] = "Export",
            ["Close"] = "Close",
            ["Exit"] = "Close",
            ["Undo"] = "Undo",
            ["Redo"] = "Redo",
            ["Cut"] = "Cut",
            ["Divide Comic Panel"] = "Cut",
            ["Copy"] = "Copy",
            ["Paste"] = "Paste",
            ["Copy Merged"] = "Copy Merged",
            ["Paste Into New Layer"] = "Paste Into New Layer",
            ["Paste As New Image"] = "Paste Into New Image",
            ["Erase Selection"] = "Lasso Eraser",
            ["Erase Enclosed Areas"] = "Lasso Eraser",
            ["Fill Selection (Backspace)"] = "Lasso Fill",
            ["Fill Enclosed Areas"] = "Lasso Fill",
            ["Select All"] = "Select All",
            ["Deselect All"] = "Deselect",
            ["Invert Selection"] = "Invert Selection",
            ["Illustration selection"] = "Rectangle Select",
            ["Color Range"] = "Color Range",
            ["Expand Selection"] = "Expand Selection",
            ["Contract Selection"] = "Contract Selection",
            ["Selection Brush"] = "Selection Brush",
            ["Zoom In"] = "Zoom In",
            ["Zoom Out"] = "Zoom Out",
            ["Best Fit"] = "Best Fit",
            ["Actual Size"] = "Actual Size",
            ["Open Reference Image"] = "Photo Reference",
            ["Theme"] = "Theme",
            ["Drawing ruler"] = "Drawing ruler",
            ["Configure Ruler"] = "Drawing ruler",
            ["Set Ruler Anchor on Canvas"] = "Ruler Anchor",
            ["Place Vanishing Point"] = "Ruler Anchor",
            ["Clear Ruler"] = "Clear Ruler",
            ["Clear Guides"] = "Clear Ruler",
            ["Drawing Guides"] = "Manuscript Guides",
            ["Toggle Manuscript Guides"] = "Manuscript Guides",
            ["Place Horizontal Guide"] = "Line",
            ["Resize"] = "Resize",
            ["Canvas Size"] = "Canvas Size",
            ["Crop to Selection"] = "Crop to Selection",
            ["Flip Horizontal"] = "Flip Horizontal",
            ["Flip Layer Horizontal"] = "Flip Horizontal",
            ["Flip Vertical"] = "Flip Vertical",
            ["Flip Layer Vertical"] = "Flip Vertical",
            ["Rotate 90° Left"] = "Rotate Left",
            ["Rotate 90° Right"] = "Rotate Right",
            ["Rotate 180°"] = "Rotate Half",
            ["Flatten"] = "Layer Stack",
            ["Illustration layers"] = "Layer Stack",
            ["Layers"] = "Layer Stack",
            ["Add New Layer"] = "Add New Layer",
            ["Delete Layer"] = "Delete Layer",
            ["Remove Mask"] = "Delete Layer",
            ["Remove Last Guide"] = "Delete Layer",
            ["Duplicate Layer"] = "Duplicate Layer",
            ["Merge Layer Down"] = "Merge Layer Down",
            ["Move Layer Up"] = "Move Layer Up",
            ["Move Up"] = "Move Layer Up",
            ["Move Layer Down"] = "Move Layer Down",
            ["Move Down"] = "Move Layer Down",
            ["Layer Properties"] = "Layer Properties",
            ["Add Adjustment Layer"] = "Add Adjustment Layer",
            ["Edit Adjustment Layer"] = "Adjust",
            ["Edit Text Layer"] = "Edit Text Layer",
            ["Edit Vector Layer"] = "Edit Vector Layer",
            ["Effect Stack"] = "Layer Effect",
            ["Set Editable Effect on Layer"] = "Layer Effect",
            ["Remove Editable Layer Effect"] = "Remove Layer Effect",
            ["Toggle Clip to Layer Below"] = "Toggle Clip to Layer Below",
            ["Layer Mask"] = "Apply Mask",
            ["Add Mask from Selection or White"] = "Apply Mask",
            ["Toggle Alpha Lock"] = "Toggle Alpha Lock",
            ["Folder from Layer and Layer Below"] = "Folder",
            ["Offset Folder"] = "Offset Folder",
            ["Ungroup Folder"] = "Ungroup Folder",
            ["Move Folder Up"] = "Move Folder Up",
            ["Move Folder Down"] = "Move Folder Down",
            ["Toggle Folder Visibility"] = "Visible",
            ["Rasterize Active Layer"] = "Rasterize",
            ["Export All Layers as PNG"] = "Export Layers",
            ["Add Screentone Layer"] = "Screentone",
            ["Pick Layer from Canvas"] = "Pick Layer",
            ["Mesh Warp"] = "Mesh Warp",
            ["Perspective Warp"] = "Perspective Warp",
            ["Find Effects"] = "Zoom",
            ["Repeat Last Effect"] = "Repeat Last Effect",
            ["About GMPDT"] = "Info",
            ["Settings"] = "Adjust",
            ["Illustration Workspace"] = "Studio",
            ["Timelapse"] = "Timelapse",
            ["Export Timelapse"] = "Export Timelapse",
            ["Animation Timeline"] = "Animation Timeline",
            ["Local Artwork Gallery"] = "Local Artwork Gallery",
            ["Create Comic Page"] = "Create Comic Page",
            ["Export Open Tabs as Comic Pages"] = "Export Open Tabs as Comic Pages",
            ["Toggle Paper Preview"] = "Paper Preview",
            ["Place QR Code"] = "Place QR Code",
            ["Export CMYK TIFF"] = "Export CMYK TIFF",
            ["Swap Tools and Inspector"] = "Swap",
            ["Arrange Panels"] = "Workspace Panels",
            ["Show All Inspector Panels"] = "Visible",
            ["Wide Canvas"] = "Wide Canvas",
            ["Workspace Layouts"] = "Restore Default Layout",
            ["Start from Preset"] = "Workspace Panels",
            ["FireAlpaca-inspired drawing"] = "Paintbrush",
            ["Photoshop-inspired editing"] = "Layer Properties",
            ["Restore Defaults"] = "Restore Defaults",
            ["Reset Panel Positions"] = "Reset Panel Positions",
            ["Create Cover Spread"] = "Create Cover Spread",
            ["Export Comic Print PNG"] = "Export Comic Print PNG",
            ["Edit Comic Panel Borders"] = "Edit Comic Panel Borders",
            ["Open Comic Project"] = "Open Comic Project",
            ["Save Comic Project"] = "Save Comic Project",
            ["Export Comic Project Pages"] = "Export Comic Project Pages",
            ["CMYK Soft Proof"] = "CMYK Soft Proof",
            ["Document Print Profile"] = "Document Print Profile",
            ["Export CMYK PSD"] = "Export CMYK PSD",
            ["Graphics Diagnostics"] = "Graphics Diagnostics",
            ["Check for Updates"] = "Check for Updates",
            ["Place Vertical Guide"] = "Place Vertical Guide",
    };

    private void InitializeCommandMenuIcons()
    {
        foreach (var entry in this.FindControl<Menu>("EditorMenu")!.Items)
            if (entry is MenuItem menu)
                AddCommandMenuIcons(menu);
    }

    private static void AddCommandMenuIcons(MenuItem menu)
    {
        foreach (var entry in menu.Items)
        {
            if (entry is not MenuItem item) continue;
            // Avalonia uses the leading gutter for both icons and toggle marks.
            // Keep checkbox/radio state unmistakable and preserve existing effect art.
            if (item.ToggleType == MenuItemToggleType.None && item.Icon is null)
            {
                var command = item.Name switch
                {
                    "RepeatEffectMenu" => "Repeat Last Effect",
                    "FindEffectsMenu" => "Find Effects",
                    _ => (item.Header as string)?.Replace("_", string.Empty).TrimEnd('…', '.'),
                };
                if (command is not null && CommandMenuGlyphs.TryGetValue(command, out var glyph))
                    item.Icon = OriginalMenuIcon(EditorIcons.Get(glyph));
            }
            AddCommandMenuIcons(item);
        }
    }
}