# 16-bit PNG tool

In the unified Windows/Linux editor, use **File → 16-bit PNG Tool**. Open a still
16-bit-per-channel PNG, then click or scrub the preview to read exact RGBA
sample values (0–65,535). Grayscale is shown as the same value in R, G, and B.
The inspector shows full opacity for images without alpha, except pixels
matching a PNG transparency key.

Use **Mirror Horizontally**, **Mirror Vertically**, or **Rotate 90° Clockwise**
to move samples without resampling. **Save PNG Copy** writes a fresh file with
the same 16-bit channel layout. It never replaces the source or another file.
Standard grayscale, RGB, grayscale-alpha, and RGBA inputs are supported,
including Adam7 interlacing; output is noninterlaced. The tool retains PNG color,
transparency, and physical-resolution metadata, swapping the resolution axes
after a 90-degree rotation. It does not copy unrelated metadata (for example,
text or EXIF), and it does not handle APNG. The upper bounds are 96 MiB encoded,
8,388,608 pixels, and 32,768 pixels per side.

This is **not 16-bit precision for the main editor**. The tool's internal array
stores 16-bit samples directly; its on-screen preview is a separate 8-bit,
non-color-managed bitmap. The painting canvas, layers, masks, plugins, and
effects still use the normal raster format. The main editor's Open/Save paths
do not inherit any precision guarantees from this tool. Supporting 16-bit
painting will require a higher-precision layer and history representation,
precision-aware compositing, brush and filter paths, and matching document and
interchange formats—not a bit-depth label on today's 8-bit document.
