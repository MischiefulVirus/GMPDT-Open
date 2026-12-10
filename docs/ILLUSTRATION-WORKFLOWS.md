# Illustration workflows

These features are in the unified Avalonia editor. The normal workspace still starts
with its original arrangement. Choose **Studio → Illustration Workspace** for a
wider tool rail and inspector and a strip of shortcuts. **Studio → Restore Default
Layout → Restore Defaults** returns to the normal arrangement. See [Brush Lab and studio tools](BRUSH-LAB.md) for advanced brush editing and optional panels.

## Inking and flat colors

- **Settings → Pen & Tablet** sets pressure-to-size, pressure-to-opacity, and the response
  curve for Paintbrush. The default is size only. The curve is linear at 1, softer
  below 1, and firmer above 1. Mouse and touch stay at full pressure. A tablet works
  only if the desktop input backend supplies pen events and pressure. Native Wayland
  pen pressure is not guaranteed; compare the regular Linux launcher if necessary.
- **View → Drawing Guides** places horizontal and vertical guides or one to three
  vanishing points. You can turn on snap for brush and eraser, and display a ruler in
  pixels, centimetres, or inches with the ruler units setting. The guides themselves
  are scoped to the open tab and are not baked into exports. Save a setup from **Drawing
  Guides → Guide Presets** to reuse it later. Presets keep guide positions relative
  to canvas width and height and apply only to the current tab. For curved inking, open **Bézier
  Snap Guide**, place four points, and start the brush close to the path. You can
  edit its handles afterward. Curves are session-only and are not saved in guide presets.
- With **Paint Bucket**, **Eraser Bucket**, or **Magic Wand**, choose **Use Active as
  Reference** while on the ink layer. Change sampling to **Reference layer**, switch
  to the color layer, and fill there. Increase **Close gaps (px)** just enough to bridge
  small breaks. Zero preserves standard contiguous fill behavior. For linework
  split across several layers, choose **Use Active Folder**. It samples the folder's
  visible composite, including masks and opacity. Color Picker can sample the
  same reference. Only the active paint layer receives the fill.
- **Liquify Push** now shows a mode control: Push, Expand, Contract, and either
  rotation direction. Push is still the default. The new radial modes can dab on a
  click or follow a drag. Selection and alpha lock still apply.

## Layer masks and exchange

**Layers → Color Labels** marks one layer or all current members of its folder.
Labels show on layer thumbnails, are undoable, and persist in ORA without changing
the artwork. PSD exchange does not preserve the labels.

Choose **Layers → Illustration layers → Layer Mask → Add Mask from Selection or
White**. While **Edit Mask with Brush** is on, paint black to conceal, white to reveal,
and gray for partial coverage. Disable or remove the mask without erasing the layer.
Use **OpenRaster (.ora)** to keep the mask editable. Other OpenRaster editors that
ignore GMPDT's extension can still display the masked layer; they do not have access
to the original editable mask.

Layered PSD import and export are for interchange, not a replacement for the native
working file. The supported subset is bounded 8-bit RGB raster layers, common blend
modes, opacity, names, visibility, simple raster masks, and flat pass-through groups.
Unsupported constructs are rejected rather than silently flattened. In particular,
keep your original PSB, CMYK or 16-bit PSD, smart objects, live text, effects, and
nested groups in their source file. In GMPDT, save an ORA copy before rasterizing
anything for PSD exchange. See the [PSD interchange guide](LAYERED-PSD.md) for exact supported options.

## Animation and comics

- **Studio → Animation Timeline**: capture the layered canvas or add a blank frame,
  select a frame, and choose **Edit selected frame** to open its layers for editing.
  Onion skin lets you see neighboring frames while editing. Use the timeline's project
  save/open controls for an editable `.gmpanim` project. Import from or export to GIF or APNG;
  those are rendered output, not layered project backups.
- **Studio → Divide Comic Panel**: split the selected area or page into a configurable
  set of panels and commit the panel borders on their own layer.
- **Studio → Save Comic Project**: choose and order the open pages instead of relying
  on tab order. Save `.gmpcomic` to preserve editable pages and reopen the project
  later. **Export Comic Project Pages** renders the chosen order to numbered PNGs.
  See the [comic workflow](COMIC-WORKFLOW.md) for the organizer and panel controls.

For cover spreads, bleed/trim output, CMYK PSD, layer group operations, and the
16-bit PNG inspector, see [Advanced illustration studio](STUDIO-ADVANCED.md).

## Print preview

**Studio → CMYK Soft Proof** compares an sRGB snapshot with a proof using a CMYK
printer ICC/ICM profile you select. **Simulate paper white** previews the profile's
paper tone. This is a display-only comparison on white, not a monitor-calibrated proof
or a change to the separate CMYK TIFF export. It needs Little CMS 2, loaded only when
requested: the system `liblcms2.so.2` on Linux (often packaged as `lcms2` or
`liblcms2-2`), or trusted `lcms2.dll` available to the app on Windows. GMPDT does not
bundle printer profiles or the optional native library.
