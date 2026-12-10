# 16-bit PNG tool

In the unified Windows/Linux editor, **File → Open** sends still 16-bit PNGs
and .gmp16 projects to native precision tabs rather than converting them
to 8-bit layers. Startup arguments and local drag-and-drop use the same
lossless route. Dropping one of these files does not flatten it into an 8-bit
document; ordinary files still offer the usual drop destinations. The raster
document API, including the existing MCP `open_image` command, refuses an
implicit precision conversion. Use **File → New 16-bit Document** to create an empty precision canvas in a
tab, or **File → 16-bit PNG Tool** if you prefer a separate window. Click or scrub the preview to inspect the exact RGBA
sample values (0–65,535). Grayscale is shown as the same value in R, G, and B.
The inspector shows full opacity for images without alpha, except pixels
matching a PNG transparency key.

Use **Mirror Horizontally**, **Mirror Vertically**, or **Rotate 90° Clockwise**
to move samples without resampling. **Save PNG Copy** writes a fresh file. A single visible, unmasked layer at full
opacity keeps its channel layout; other projects export the composite with alpha. It never replaces the source or another file.
Standard grayscale, RGB, grayscale-alpha, and RGBA inputs are supported,
including Adam7 interlacing; output is noninterlaced. The tool retains PNG color,
transparency, and physical-resolution metadata, swapping the resolution axes
after a 90-degree rotation. It does not copy unrelated metadata (for example,
text or EXIF), and it does not handle APNG. The upper bounds are 96 MiB encoded,
8,388,608 pixels, and 32,768 pixels per side.

**Gaussian Blur** filters the selected layer at 16-bit precision and respects alpha and the Linear sRGB option.

**Levels** maps black, white, and midtone gamma directly at 16 bits, in the
PNG's stored sample space. It doesn't adjust alpha. PNGs with a transparent
color key become explicit-alpha PNGs so a color adjustment can't create a
new transparent pixel that coincidentally matches the original key.

To paint, change **Inspect** to **Paint** and set **RGB hex**, **Width**, and
**Opacity %**. Enter four hex digits per channel (for example
`1234ABCD6789`). Use equal channel values on grayscale PNGs. **Erase** edits
the full 16-bit alpha channel; it adds a channel if one is absent. **Undo**
and **Redo** keep up to 32 edits, trimming older history when the retained
pixel buffer budget is reached. A local stroke only copies tiles that it
changes. **Save PNG Copy** never overwrites the original.

Use **New Layer** to make a transparent layer, or **Add PNG Layer** to import
a same-size PNG with matching color metadata. Layers have independent
visibility, opacity, stacking order, and six blend modes. **Save Layered Project** stores the
full original-depth layers separately in a `.gmp16` archive; you can reopen and
edit them. The layer limit is 12 and their total storage is bounded at about
16.8 million layer and mask pixels combined. Levels edits the selected layer; the inspector reports
its raw samples, while the preview shows the visible stack. Blending defaults to stored sample space. Enable **Linear sRGB** to blend
in linear light for sRGB-tagged or untagged artwork. Files with their own ICC
profile, or with gamma/chromaticities but no sRGB tag, keep stored-space blending;
GMPDT does not convert those encodings in this workspace. Mirror and rotation transform the entire canvas, keeping all layers and
masks aligned.

### Paint a nondestructive 16-bit mask

Select a precision layer, click **Add Mask**, and turn on **Edit Mask**.
Enter **0** to hide, **65,535** to reveal, or a value in between for partial
coverage. The mask brush uses the current width and opacity. Undo treats a
stroke as one edit. The inspector reports exact underlying RGBA and mask
values separately, and the preview and PNG export apply the mask to the layer's
alpha. Turning off **Enable Mask** bypasses it without deleting its samples.
**Remove Mask** removes it and is undoable. Painting the mask never rewrites the
layer's color or alpha pixels.

Save an editable mask in a .gmp16 project. Current GMPDT still reads
old projects; masked and linear-light projects use a newer format that older
builds do not open. Leave **Edit Mask** before mirroring or rotating. The operation
transforms every layer and mask together and can be undone in one step.

### Bring in PSD samples or convert an embedded profile

**File → Open** can also read a local, flattened **16-bit RGB PSD** with
three channels and either raw (uncompressed) or PackBits/RLE composite
data. It opens as one opaque precision layer. Save a new **.gmp16** project
or export a **16-bit PNG**; the source PSD is never overwritten. Layered,
ZIP-compressed, profile-tagged, and non-RGB PSDs are outside this import
path. Web drag-and-drop does not
place a 16-bit PSD as an ordinary bitmap: download it and use File → Open.

On a precision document made from PNGs with a supported embedded RGB ICC
profile, **Convert ICC to sRGB…** explicitly converts stored 16-bit RGB
values across the project, including hidden layers. Alpha and layer masks
stay unchanged. Blends can look different after conversion. Cancel leaves
the document untouched; a successful conversion can be undone. This uses
Little CMS, not a rename of the color tag. It does not color-manage the
display, convert HDR, or support CMYK and arbitrary LUT profiles. Native
availability must be verified on the platform you use.

### Make a selection and adjust exact samples

Choose **Select rectangle**, drag on the preview, and optionally set a
**Feather** radius first. Shift adds, Alt subtracts, and Shift+Alt intersects.
Use **Invert** or **Clear Selection** to change the active area. Paint,
erase, and mask strokes honor the boundary and any partial coverage. The
selection is a temporary editing aid rather than part of the saved project.
For angled or irregular edges, choose **Select polygon**, click at least three
corners, and press Enter or **Finish Polygon**. Hold the same modifiers on
the first point to combine shapes. Esc cancels the unfinished shape without
clearing an existing selection. Polygon edges use partial pixel coverage;
the adjustable Feather control is for rectangles. **Magic wand** samples the
active layer's stored RGBA, not the displayed blend. Pick **Contiguous** or
**All matching** and set a tolerance from 0 to 65,535 before clicking a pixel.
Shift, Alt, and Shift+Alt combine with the existing selection.

**Adjust 16-bit…** offers Invert, Saturation, and Exposure. These work at
16-bit depth and honor an active selection. They leave alpha unchanged.
The live adjustment preview shows the active layer before masks and layer
blending. It samples the original 16-bit data for the screen; **Apply** uses
every selected source pixel, while **Cancel** leaves the layer and Undo
history unchanged.
Levels and Gaussian Blur also honor selections. Blur samples from the full
neighborhood, but only writes where the selection allows it. **Preview Levels…**
and **Preview Gaussian Blur…** show a movable, unscaled crop from the active layer before
masks and blends. Apply still uses the entire selected area, not just that crop.

### Fill or smudge a precise area

Choose **Bucket fill**, enter a 12-digit RGB color and **Fill alpha**, then
click a pixel to fill its connected neighbors on the active layer. At
**Tolerance** 0 all four stored RGBA channels must match the clicked pixel
exactly. Raise it to allow a difference in any channel. **Replace** writes
the chosen RGBA; **Source over** composites it. A selection limits the fill.

Choose **Smudge** and drag from existing paint into a neighboring area.
**Pickup %** controls how quickly the stroke takes on new paint; **Opacity %**
controls how strongly it mixes into the destination. Width, hardness, texture,
and selection all apply. Clicking without dragging does not paint. Smudge
works on the active pixel layer, not its mask, and does not use pen pressure.

#### Try it: fill Prismatic Valley

[Download the finished layered example](user-guide/examples/prismatic-valley.gmp16)
to inspect it in GMPDT. Use **Download raw file** if GitHub opens a file page
instead. The two layers are editable; the dashed selection itself is not saved.

1. To start from unfilled artwork, run the
   [original artwork generator](user-guide/examples/make-prismatic-valley.py)
   with Python 3 (no additional packages). It writes the starter project in
   your current directory. Run this from a scratch directory or pass a new
   output filename if a starter already exists.

   ```sh
   python3 /path/to/make-prismatic-valley.py
   ```

2. Choose **File → Open**, select `prismatic-valley-before.gmp16`, and select
   layer **2. Valley color fields**. The **16-bit** tab badge identifies the
   precision workspace. Choose **Fit** if the canvas isn't fully visible.
3. Choose **Select polygon**. Click four points, roughly at **32% across,
   43% down**; **66%, 44%**; **54%, 78%**; and **36%, 71%**, measured from the
   artwork's top-left corner. Press **Enter** or click **Finish Polygon**.
   Look for **Selection active** and the dashed boundary.
4. Choose **Bucket fill**. Enter `F7A1BA123D09` in **RGB hex**, set
   **Tolerance** to `0` and **Fill alpha** to `65535`, and leave **Replace**
   selected. Click the teal area inside the selection, about **46% across,
   61% down**. Only the connected matching teal changes to gold; matching
   pixels outside the polygon and neighboring shades stay unchanged.
5. Choose **Inspect** and click solid gold to verify **R 63393, G 47634,
   B 15625, A 65535**. Save the example under a new name with
   **Save Layered Project** to preserve both layers, or use **Save PNG Copy**
   for a rendered 16-bit image.

![GMPDT's native 16-bit tab shows a gold bucket-filled parcel bounded by a dashed polygon over teal mountains and a moonlit violet sky.](user-guide/images/precision-polygon-bucket.png)

### Paint a soft or textured stroke at 16-bit precision

In a 16-bit document, select **Paint** or **Erase**. Leave **Hardness %**
at 100 for the original firm brush, or lower it for a softer edge. To
tile opacity across the canvas, choose **Load 16-bit Texture…** and pick
a grayscale 16-bit PNG no larger than 256 × 256 pixels. White lets paint
through, black blocks it, and intermediate samples give partial coverage.
If the texture has alpha, gray and alpha are multiplied. The texture stays
anchored to the canvas as you drag and respects the active selection.
Use **Clear Texture** to return to a plain brush. This does not change the
project file; hardness and texture are settings for this precision pane.
The layer mask brush and ordinary 8-bit Brush Lab are separate.

With a supported pen backend, the precision paint and eraser tools also use
**Settings → Pen & Tablet** for size, opacity, and sensitivity. Mouse input is unchanged and mask strokes do not use pressure.
Native Wayland and physical tablet behavior remain unverified.

### Use the precision viewport and gradients

Use **Zoom %**, **Fit**, or Ctrl+wheel. Zoom and scroll change the display
only; paint and inspection still address the original pixels. Each tab
keeps its own viewport. At high zoom, the bounded preview is magnified,
not used to generate image detail.

Choose **Gradient**, enter start and end 16-bit RGB and alpha values, and
drag between the stops. The drag guide is display-only. Releasing adds one
selection-aware gradient edit, preserving the layer mask. Press Escape
to cancel before release.

**Clip to Layer Below** limits the selected layer to its base group's alpha.
Consecutive clipped layers use the same nearest unclipped layer below.
A hidden or missing base cannot reveal its clipped layers. Clipped .gmp16
projects use a newer revision; current builds still read older unmasked
projects.

Use **Open Brush Preset…** and **Save Brush Preset…** to exchange exact width,
opacity, hardness, and optional embedded texture in a bounded .gmp16brush
file. Presets do not modify any document pixels or store external paths.

A precision tab uses the main workspace and its File Save, Export, and Edit
Undo/Redo commands. Its own drawing tools are available in the tab; ordinary
raster commands are disabled while it is active. **Save** (Ctrl+S) updates
the native `.gmp16` file you opened or last saved. New documents and PNG/PSD
imports ask for a new `.gmp16` file and never overwrite the source. **Save As**
always asks for a new filename. If the saved project moved or its contents
changed on disk, use **Save As** to keep your edits without overwriting it.
**Export** writes a 16-bit PNG copy without marking the layered project saved.

This is **not full 16-bit support for the ordinary raster toolset**. The precision workspace
stores samples in immutable 64×64 tiles. Its 8-bit, non-color-managed preview is
display-only and never feeds back into an edit or export. The main canvas,
including its existing brush presets, selections, masks, plugins, and filters,
still uses its 8-bit pipeline. The precision workspace supports its own paint,
erase, smudge, bucket fill, pen pressure, soft and textured brush opacity,
rectangular and polygon selections, nondestructive masks, compositing, and a
subset of color effects. Embedded ICC and HDR color metadata are retained,
not converted. HDR-tagged or mismatched color encodings cannot be silently
treated as linear sRGB or mixed in the same precision project.

For the planned main-editor migration, see [Main-canvas 16-bit migration](PRECISION-CANVAS-ROADMAP.md).
