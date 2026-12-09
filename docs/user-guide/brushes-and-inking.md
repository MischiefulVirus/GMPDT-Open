# Brushes, inking, and flat color

This guide uses the unified Windows/Linux desktop editor. Start with a plain
pen and separate ink and color layers, then build specialty brushes in
**Brush Lab**. The recipes give starting values, not required settings.

## Ink and color a shape

1. Open the [Afterimage starter project](examples/afterimage-starter.ora), or
   use **File → New…** to create a white canvas. Choose **Layers → Add New
   Layer** and use **Layers → Layer Properties…** to name the new layer
   `Ink`. Keep the background separate.
2. Pick **Paintbrush** and select **Fine Inker** in the brush pane. Choose a
   dark primary color. Draw a closed silhouette, such as a leaf, and add a
   few detail lines. For a less tapered, uniform line, choose **Monoline
   Pen**. Change **Brush size** for the next stroke; leave **Antialiasing**
   on for smooth-edged ink.
3. Add a layer named `Flats`; use **Layers → Move Layer Down** to place it
   directly below `Ink` and above the background. Select `Ink` again and
   choose **Paint Bucket**. In the sampling dropdown, choose **Reference
   layer/folder**, then click **Use Active as Reference**.
4. Select `Flats`, choose a color, and click inside the silhouette. The
   bucket reads the ink boundary but writes the flat color to `Flats`.
   Leave **Close gaps (px)** at 0 for a closed outline. For a small break,
   try 1 or 2 in contiguous mode; raise it only enough to stop the leak.
   If a narrow region stops filling, reduce the setting or close the
   break by hand.
5. Save a working copy as **OpenRaster (.ora)** to keep the layers
   editable. Export a PNG when you want a flattened image to share.

### Pencil and eraser

Use **Pencil** at high zoom for a crisp one-pixel correction or pixel-art
outline. It draws continuous, aliased one-pixel lines: left-drag paints the
primary swatch; right-drag paints the secondary swatch. It does not use
Brush Lab dynamics, pen pressure, or guide snapping. Use **Eraser** to remove
pixels from the active layer to transparency rather than painting white over
them. On `Ink`, this leaves `Flats` untouched. Eraser can snap to drawing
guides but does not use the Paintbrush preset engine.

### Fill from several ink layers

Keep separate line layers for objects or details without changing the bucket
workflow. Select the upper of two neighboring line layers and choose
**Layers → Illustration layers → Folder from Layer and Layer Below…**.
With a member of that folder active, select **Paint Bucket**, set
**Reference layer/folder**, and click **Use Active Folder**. Select the flats
layer outside the folder and fill there. The reference is the visible folder
composite, including its masks and opacity; hide any sketch inside the folder
that should not define a boundary. The fill only modifies the selected
destination layer. **Eraser Bucket** and **Magic Wand** can use the same
reference; **Color Picker** can sample its color.

## Set up Brush Lab and tablet pressure

Select **Paintbrush**, choose a preset, then click **Edit** in the brush pane.
Give the edited preset a new **Name** to keep the original/custom settings
separate. The **Live sample** varies pressure and speed automatically, and
you can draw in the **Test pad** without touching the artwork. Both use fixed
preview swatches; test on a spare canvas layer to check your chosen colors.
**Mouse test pressure %** simulates pressure in that pad only. **Clear test pad** lets you
compare fresh strokes; **OK** saves and selects the custom preset, and
**Cancel** leaves the current preset and canvas unchanged.

![GMPDT Brush Lab with a live sample, two test-pad strokes, and brush controls](images/brush-lab.png)

For a real pen, **Edit → Pen Pressure** offers **Pressure changes brush
size**, **Pressure changes brush opacity**, and **Pressure curve**. Size
pressure is on by default; opacity is off. A curve of 1 is linear; below 1
makes lighter input produce a stronger response, and above 1 makes you
press harder. A mouse or touch pointer does not supply variable pressure
to the canvas; speed response can still vary as you draw. These pressure
controls apply to Paintbrush only.

Actual tablet pressure requires the OS and desktop backend to deliver pen
events with pressure. Physical-tablet behavior is not verified on both
platforms. On Linux, if native Wayland does not vary the stroke, compare the
regular launcher without `GMPDT_BACKEND=wayland` (X11, or XWayland in a
Wayland session). Try the same thin-to-thick stroke on a plain
**Fine Inker** preset with size pressure enabled before changing drivers or
editing a custom curve. The test pad’s simulated pressure is a way to
design a preset, not a check that your tablet is sending pressure.

## Brush recipes

Start each recipe from **Round** or **Fine Inker** as indicated and give it a
separate name. Under **Dynamics**, turn on **Enable advanced dynamics for
this preset** before using advanced settings in the recipes. The brush
pane’s **…** menu has **Export brush pack…** and **Import brush pack…**
for local `.gmpbrushes` files. Packs contain preset data and do not run code.

### Responsive inker: pressure, speed, and taper

1. Start from **Fine Inker**. In **Brush**, try **Default size (0 keeps
   current)** of 6 and keep hardness at 100. In **Dynamics**, set
   **Size by pressure** to **On** and **Minimum width %** to 8.
2. In **Response curves**, enable **Pressure → size**. At the five
   input points (0%, 25%, 50%, 75%, 100%), enter `0, 25, 55, 82, 100`.
   The horizontal axis is light to heavy pressure, and the numbers are
   output percentages. The minimum width still gives even the faintest
   stroke a small floor.
3. For a mouse-friendly flick, also enable **Speed → size** and enter
   `100, 100, 90, 78, 65`. Draw one slow arc and one quick arc in the
   pad. Change just one curve at a time to see which input caused a
   difference.
4. If the last part still feels blunt, try **End taper %** at 70 and
   **End taper length (brush diameters)** at 2. Test very short and long
   strokes. End taper does not replay strokes replicated by
   multi-branch symmetry rulers.

![Brush Lab’s pressure-to-size graph with editable response points](images/brush-response-curves.png)

There are independent size, opacity, and spacing curves for both pressure
and speed. An enabled curve overrides the matching simpler response in
**Dynamics**; leave the curve off to keep the simpler setting. For a soft
shading brush, try a rising **Pressure → opacity** curve instead of narrowing
the stroke. **Stroke opacity %** sets the opacity of the stroke;
**Flow per dab %** changes how much successive dabs build up.

### Offset accent: layer two colors in one stroke

Start from a solid **Round** preset with hardness 100 and a size around
24. Set the primary color to dark blue and the secondary color to a light
blue. In **Stroke passes → Stacked brush passes**, check **Overlay 1**.
Try **Width ×** `0.45`, **Vertical offset ×** `-0.18`, **Horizontal
offset ×** `0`, and **Opacity %** `65`. Turn on **Use secondary color**
and **Clip to base stroke**. Start with **Blend → Normal**; compare
**Screen** to lighten or **Multiply** with a darker secondary color.

Turn on **Overlay 2** only if you need another accent. An offset is in
canvas directions, not a fixed distance to the left or right of a curving
path. Without clipping, the overlay can extend beyond the base. Both
overlays are simpler round passes, not nested brush presets or separate
document layers, and the whole gesture is one undo. For an even two-color
outline instead, try **Dynamics → Outline width %** on a plain brush; that
outline setting does not apply to brushes with a custom tip or materials.

### Diamond stamps and a repeating ribbon

1. Download the original [diamond SVG](examples/diamond-tip.svg) or the
   [striped ribbon PNG](examples/ribbon-tip.png) to your computer. These
   guide files are not built-in brush presets. In **Materials → Add image…**,
   select one. **Tint selected tip with brush color** uses the primary swatch
   instead of the file’s own colors; leave it off for the multicolor PNG.
2. For spaced diamond stamps, leave ribbon mode off, set **Preset spacing %**
   in **Brush** to about 125, and drag a test line. A single dab leaves one
   stamp. Add further tips if you want variation, then choose **Tip order →
   Sequential** to cycle or **Seeded random** for a reproducible ordering.
   **Earlier** and **Later** change which material comes first.
3. For a continuous patterned stroke, put the PNG first, enable **Repeat
   first tip as a ribbon**, and drag a long straight stroke, then a gentle
   curve. A click alone does not lay a ribbon. Start at a **Ribbon repeat
   length ×** of 1, then compare 0.5 for a shorter repeat and 2 for a longer
   one at the same width.

A preset can hold up to eight materials. You can also capture **Use active
layer** or **Use merged canvas**; select the artwork first to limit the
capture. Raster imports are PNG, BMP, or GIF; tips are stored at up to
128 × 128 pixels. SVG import only accepts a single filled path in a
`viewBox`, not general SVG illustrations. Use a solid hex color, black,
or white; omit transforms, styles, groups, gradients, and external
references. The path is retained for larger raster renders, but painting
with it still produces raster pixels.

Ribbon mode uses only the first material. It respects brush pressure,
the current selection, and paper texture, but ignores dab spacing,
scatter, angle, flow, stipple, and hue variation. Disable it to return to
individual stamps.

### Grainy stipple with paper showing through

1. Start from **Round**. Set **Default size (0 keeps current)** near 8, hardness to 100,
   **Preset spacing %** near 100, and **Scatter %** around 65. Under
   **Dynamics**, turn on **Non-overlapping stipple**. For subtle color
   variation, try **Hue variation ±°** at 8 with a saturated primary color.
2. Go to **Paper texture → Use Subtle Paper**. Choose **Texture blend →
   Mask**, **Scale (canvas pixels per texture pixel)** near 1, and
   **Texture strength (%)** near 60. A **Minimum coverage in Mask mode (%)**
   around 25 keeps the paper from making the darkest marks too sparse.
   For a tonal effect without changing coverage, compare **Multiply** or
   **Overlay**. **Load Texture…** accepts a local PNG, BMP, or GIF tile; **Shift pattern
   for each stroke** offsets the repeating tile between strokes.
3. Use a single slow pass for a sparse shadow and a second pass to darken
   it. Non-overlap is checked across the base dabs within one stroke;
   later strokes can paint over earlier ones. Hue variation changes dab
   color, not placement. Keep ribbon mode off.

## Draw along curves and projected axes

Both guides are overlays scoped to the open tab. They do not appear in
exports and are not saved in **Guide Presets**. Make sure **View → Drawing
Guides → Show Guides** and **Snap Brush and Eraser** are on. Use a fresh ink
layer so you can undo or remove the painted line without starting over.

### Trace a Bézier arc

1. Choose **View → Drawing Guides → Bézier Snap Guide → Place Bézier
   Guide**. For a simple arch, click the start low on the left, the first
   control point above it, the second control point high on the right,
   and the end low on the right. The middle points bend the curve; the
   painted line does not go through them.
2. To change the arc, choose **Edit Bézier Handles**, drag a handle,
   then press **Enter** or choose **Apply Handle Edits**. **Esc** cancels
   the pending edit.
3. Select **Paintbrush** or **Eraser**, start within about eight screen
   pixels of the curve, and drag along it. Start farther away for a
   freehand stroke if there is no other applicable guide. You can use
   **Remove Bézier Guide** after tracing; the strokes stay.

### Ink in three directions with a 3D Perspective Box

1. Choose **View → Drawing Guides → 3D Perspective Box → Configure
   Perspective Box…**. Adjust **Box yaw (degrees)** and **Box pitch
   (degrees)** to show the sides you need; **Box roll (degrees)** rolls
   the box in the view. **Box depth (%)** changes its proportions. Use
   **Box scale (canvas pixels)**, **Box camera distance**, and **Box
   field of view (degrees)** to frame the wireframe, then click **Apply**.
2. Choose **Move Perspective Box Center** and click to put the center
   where the construction belongs. **Esc** cancels repositioning.
3. Start a new brush or eraser stroke within eight screen pixels of a
   projected edge or the center. Drag first in the direction of the axis
   you want; the stroke follows that choice rather than switching axes
   as you move. Use separate strokes to construct the object. This tool
   guides strokes in the flat illustration; it does not draw faces or
   create a 3D layer. **Remove Perspective Box** hides it without erasing
   any ink.

For related controls, see [Brush Lab reference](../BRUSH-LAB.md) and
[Illustration workflows](../ILLUSTRATION-WORKFLOWS.md).

![GMPDT perspective box with colored axes and projected snap lines over a painted block study](images/perspective-box.png)

The colored guides are display overlays; only the painted block is part of the artwork.
