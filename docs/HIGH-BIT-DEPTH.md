# 16-bit PNG tool

In the unified Windows/Linux editor, use **File → 16-bit PNG Tool**. Open a still
16-bit-per-channel PNG or .gmp16 project, or create a transparent canvas, then click or scrub the preview to read exact RGBA
sample values (0–65,535). Grayscale is shown as the same value in R, G, and B.
The inspector shows full opacity for images without alpha, except pixels
matching a PNG transparency key.

Use **Mirror Horizontally**, **Mirror Vertically**, or **Rotate 90° Clockwise**
to move samples without resampling. **Save PNG Copy** writes a fresh file. A single visible layer at full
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
and **Redo** cover the last stroke or edit, and **Save PNG Copy** never
overwrites the original.

Use **New Layer** to make a transparent layer, or **Add PNG Layer** to import
a same-size PNG with matching color metadata. Layers have independent
visibility, opacity, stacking order, and six blend modes. **Save Layered Project** stores the
full original-depth layers separately in a `.gmp16` archive; you can reopen and
edit them. The layer limit is 12 and their total storage is bounded at about
16.8 million pixels. Levels edits the selected layer; the inspector reports
its raw samples, while the preview shows the visible stack. Blending defaults to stored sample space. Enable **Linear sRGB** to blend
in linear light for sRGB-tagged or untagged artwork. Files with their own ICC
profile, or with gamma/chromaticities but no sRGB tag, keep stored-space blending;
GMPDT does not convert those encodings in this workspace. Mirror
and rotation are currently single-layer commands.

This is **not 16-bit precision for the main editor**. The tool's internal array
stores 16-bit samples directly; its on-screen preview is a separate 8-bit,
non-color-managed bitmap. The painting canvas, layers, masks, plugins, and
effects still use the normal raster format. The main editor's Open/Save paths
do not inherit any precision guarantees from this tool. The separate workspace has real 16-bit layers, paint, erase, compositing,
Levels, and Gaussian Blur, but it does not support the main canvas's selections, other filters,
pressure curves, layer masks, or plugins.

For the planned main-editor migration, see [Main-canvas 16-bit migration](PRECISION-CANVAS-ROADMAP.md).
