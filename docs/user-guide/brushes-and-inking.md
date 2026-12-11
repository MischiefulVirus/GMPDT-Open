# Brushes, inking, and flat color

This guide uses the unified Windows/Linux desktop editor. Start with a plain
pen and separate ink and color layers, then build specialty brushes in
**Brush Lab**. The recipes give starting values, not required settings.


**Canvas shortcuts for the regular raster brush:** Hold **Alt** and left-click
to sample a color without switching tools. This also works with Pencil.
With Brush, hold **Alt** and right-drag horizontally to change the diameter;
**Esc** cancels the size change. The brackets still work. These mouse shortcuts
leave pen input, layer-mask editing, and editable vector-ink gestures alone.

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

## Pick a brush and colors for the job

| If you want… | Start here |
| --- | --- |
| Tapered outlines and detail lines | **Fine Inker** |
| An even, untapered outline | **Monoline Pen** |
| Soft shadows that build up gradually | **Soft Airbrush** on a separate layer |
| A crisp single-pixel correction | **Pencil**, not Paintbrush |

Use **Find a brush** in the Brushes pane to search built-in and custom
presets across collections. Search by name or by the descriptions of the
Anime / VN presets. Press **Enter** to select the first match and **Esc**
to return to your collection. Click the star next to the search field to
save the active preset, then choose **Favorites** in the collection dropdown
to reach it again. Favorites are saved on this computer.

In the Colors pane, open **Palette → Full-size palettes**. Each preset fills
one 48-swatch page. Try **Portrait Studio** for skin and shadow ramps,
**Terrain Atlas** for backgrounds, or **Night Signal** for dark neutrals and
bright accents. Choosing a palette changes the available swatches; it does
not recolor existing artwork.

## Anime and visual novel brush collections

Open the **Brush collection** dropdown in the Paintbrush pane. Six **Anime / VN**
collections contain seven original presets each. The swatch is a real rendered
stroke; hover any preset or select it to see what it is designed to do.

If you know the mark you want but not the collection, use the search box at
the top of the **Brushes** pane. It searches every collection — preset name,
collection, custom group, or words from the Anime / VN brushes’ usage notes.
For example, type `window reflection` to find **Window Catchlight Pair** in
the list (hover a row to read its usage note), then press **Enter** or click
the row to use it. Typing a search never changes the active brush or its
size; **Esc** clears the search without changing them either. The star beside
the search box adds the active brush to **Favorites**.

| Collection | Use it for |
| --- | --- |
| Inking | Face contours, upper and lower lashes, hair wisps, seams, silhouettes, and sketch cleanup. |
| Cels | Opaque flats and deliberately hard-edged shadow shapes. |
| Eyes & Hair | Iris details, eye reflections, and directional hair marks. |
| Rendering | Glazes, blush, fabric transitions, and portrait light. |
| Backgrounds | Scenic textures, foliage, clouds, and environmental paint marks. |
| Accents | Decorative stamps, lighting marks, and manga effects. |

For a 2000s-style sprite, keep the main face and clothes shadows hard in the
**Cels** collection. Use **Eyes & Hair** on a separate layer, then soften
just the blush or bounce light with **Rendering**. Try the pens with a mouse
and a tablet: pressure-capable brushes add more control when the hardware
supplies pressure; the presets also have usable mouse defaults.

Technique references include [ibisPaint's Dip Pen lesson](https://ibispaint.com/lecture/index.jsp?no=07),
[Re Move's eye workflow](https://ibispaint.com/art/906514081/), and
[animator Nicca's cel-coloring lesson](https://www.clipstudio.net/how-to-draw/archives/162911).
The GMPDT recipes and tip shapes are original, not imported brush files.


## Set up Brush Lab and tablet pressure

Select **Paintbrush**, choose a preset, then click **Edit** in the brush pane.
Give the edited preset a new **Name** to keep the original/custom settings
separate. The **Live sample** varies pressure and speed automatically, and
you can draw in the **Test pad** without touching the artwork. Both use fixed
preview swatches; test on a spare canvas layer to check your chosen colors.
**Mouse test pressure %** simulates pressure in that pad only. **Clear test pad** lets you
compare fresh strokes; **OK** saves and selects the custom preset, and
**Cancel** leaves the current preset and canvas unchanged.

![Brush Lab with arrows to Default size, the Test pad, and OK.](images/walkthrough-brush.png)

For a real pen, **Settings → Pen & Tablet** offers **Pressure changes brush
size**, **Pressure changes brush opacity**, and **Pressure curve**. Size
pressure is on by default; opacity is off. A curve of 1 is linear; below 1
makes lighter input produce a stronger response, and above 1 makes you
press harder. A mouse or touch pointer does not supply variable pressure
to the canvas; speed response can still vary as you draw. These pressure
controls apply to the regular Paintbrush, not Pencil or Eraser. Native
16-bit documents use a separate brush library (`.gmp16brush`); the Anime / VN
collections and `.gmpbrushes` packs are for the regular Paintbrush.

Actual tablet pressure requires the OS and desktop backend to deliver pen
events with pressure. Automated pen tests simulate those events and do not
validate a physical tablet or its driver. On Linux, if native Wayland does
not vary the stroke, compare the
regular launcher without `GMPDT_BACKEND=wayland` (X11, or XWayland in a
Wayland session). Try the same thin-to-thick stroke on a plain
**Fine Inker** preset with size pressure enabled before changing drivers or
editing a custom curve. The test pad’s simulated pressure is a way to
design a preset, not a check that your tablet is sending pressure.
Brush dynamics don't use stylus tilt, rotation, or the inverted eraser tip.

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

### Make a dry ink pool at a pause

Start with **Round**, then enable **Dynamics → Ink pool on pause**. Try
**Ink pool strength %** at 65 and **Ink pool delay (ms)** at 150. Draw
a slow curved line, keep the pointer held while stopped for a fraction
of a second, then resume. The brush widens at the pause without making
a separate undo step. Use the **Test pad** to compare a held dot and an
ordinary click; the **Live sample** includes one deliberate pause.

Ink pooling is for dry round strokes. Turn off wet carry/mix, dual
color, flow reduction, custom tips, ribbon, scatter, stipple, outline,
hue jitter, stroke overlays, scripts and drawing guides when using it.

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
path. Without clipping, the overlay can extend beyond the base. For a
broken accent, try **Dab spacing %** at `180` and **Load Tip…** with the
[diamond SVG](examples/diamond-tip.svg), then enable **Tint image with
selected swatch**. Set spacing back to `0` to follow the base spacing.
For different grain in the accent, turn on **Override base paper texture**,
expand **Overlay 1 paper texture**, and try **Use Subtle Paper**. With the
override on and no texture loaded, the overlay stays untextured. Stipple
keeps overlays on accepted base dabs instead of using separate spacing.
Use **Compositing → Keep overlap** or **Cut overlap** to turn an overlay
into a stencil for the passes below instead of adding color; it never
erases paint already on the layer.

These are not nested presets or separate document layers, and the whole
gesture is one undo. For an even two-color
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
3. For a continuous patterned stroke, put the PNG first and enable **Roller /
   ribbon stroke**. Choose **Ribbon layout → Repeat first tip**, then drag a
   straight stroke and a gentle curve. A click alone does not lay a ribbon.
   Compare **Ribbon repeat length ×** at 0.5, 1, and 2 at the same width. For
   alternating bands, add a second image tip and choose **Repeat all tips**.
   Turn on **Draw one tile** to end a long stroke after the first tile.
   These last two layouts use the sequential or seeded-random **Tip order**.

A preset can hold up to eight materials. You can also capture **Use active
layer** or **Use merged canvas**; select the artwork first to limit the
capture. Raster imports are PNG, BMP, or GIF; tips are stored at up to
128 × 128 pixels. SVG import only accepts a single filled path in a
`viewBox`, not general SVG illustrations. Use a solid hex color, black,
or white; omit transforms, styles, groups, gradients, and external
references. The path is retained for larger raster renders, but painting
with it still produces raster pixels.

Ribbon mode keeps brush pressure, selection, and paper texture and has
its own hue shift and seeded hue variation per tile. It ignores dab
spacing, scatter, angle, flow, stipple, and wet pigment carry. Disable it
to return to individual stamps.

### Carry and blend watercolor

1. Start from **Watercolor** in **Other brushes**, or turn on **Dynamics →
   Carry wet pigment** on a brush that uses individual dabs. Draw across
   two existing colors on the **same layer**, then onto a blank part of
   that layer. The brush carries the picked-up color into the blank area.
2. Raise **Pigment pickup %** to take up more underlying color. Raise
   **Pigment replenishment %** to get back to the selected color faster,
   or set it to 0 to keep carrying paint. A new stroke always starts
   with a fresh charge.
3. **Fresh paint load %** controls how much new paint the brush starts
   with and reloads. Set it to 0 to drag existing color without adding
   the selected one. **Water dilution %** makes the wash thinner; it
   does not erase or change the paint below it.
4. To try it without touching the document, look for the two color
   strips in **Live sample**, or choose **Add test colors** and draw
   across the swatches in the **Test pad**.

The older **Brush → Wet mix %** still changes local mixing directly
under each painted pixel; it does not carry anything down the stroke.
Only the base brush dabs pick up paint. Overlay passes and continuous
ribbon tips do not; neither do pixels outside the current selection.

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

## Write a procedural brush

In **Paintbrush → Edit → Brush Lab**, click **Edit brush script…** (or the **Script** tab). Enter one formula per line; `#` starts a comment. Start with the following and compare the live sample and test pad:

```text
# A stroke with pressure-shaped dabs and slightly uneven spacing
size = mix(0.35, 1.2, pressure)
opacity = 1 - 0.55 * speed
spacing = 1 + 0.5 * sin(distance * pi)
hue = 25 * (noise(floor(distance)) - 0.5)
```

- Inputs: `pressure` and `speed` run from 0 to 1; `distance` is distance along the stroke in brush diameters. Mouse pressure on the canvas is 1; use the test-pad pressure slider to try other values without a tablet.
- The formulas multiply the existing `size` (0.05–2), `opacity` (0–1), and `spacing` (0.25–4) and add an offset in degrees to the `angle` (−360 to 360) and `hue` (−180 to 180). Angle is visible with an asymmetric image or mask tip. Ribbons only use size and opacity.
- Use `+`, `-`, `*`, `/`, `%`, parentheses, and the constant `pi`. Supported functions are `sin`, `cos`, `abs`, `floor`, `fract` (fractional part), `clamp` (0–1), `min`, `max`, `pow`, `mix(a,b,t)` (interpolation), and `noise(x)` (deterministic, based on the brush seed).
- **OK** saves a valid script with the brush; **Clear script** restores ordinary brush behavior. Scripts travel with exported GMPDT presets and brush packs. A line number identifies invalid input and saving stays disabled until it is corrected.

These formulas are bounded brush settings, not general-purpose programs. They cannot access files, the network, canvas pixels, or app commands, and do not import FireAlpaca scripts.

## Block in a shared-camera 3D scene

Choose **View → Drawing Guides → 3D Perspective Scene…**. The scene starts with a box. Add a second **box** or a **plane**; the default plane is horizontal and makes a useful floor. On **Objects**, select a shape and change its X/Y/Z position, size, and yaw/pitch/roll independently. Use the **Camera** tab to change the angle, distance, field of view, and frame center for the whole scene without moving its objects. **Apply** shows the wireframes on your canvas; **Cancel** discards the draft.

With snapping enabled, begin a brush or eraser stroke within eight screen pixels of a wireframe or its center. The stroke follows the closest direction from that object's axes and keeps that direction until release. The guides don't appear in exports or change your painting history.

To preserve the setup, use **View → Drawing Guides → Guide Presets… → Save Current Guides** and name it. In that dialog, **Apply** restores the full saved scene; **Apply Camera Only** brings the saved camera into your current scene without replacing its objects. The standalone **3D Perspective Box** remains available. Scenes are wireframe drawing guides, not rendered 3D art; use a guide preset to save one separately from the canvas file.

## Import Photoshop ABR tips

In the **Brushes** pane, choose **Import** and pick a local `.abr`. Open **Custom** to find the imported tips; GMPDT selects the first. A duplicate name gets an **(import)** suffix. The original ABR and your existing brushes stay unchanged.

This imports the **sampled tip shapes**, not the Photoshop brush engine. ABR versions 1 and 2, plus 6 and 10 (subversions 1 and 2), support raw and PackBits-compressed 8- or 16-bit grayscale masks. Names and spacing are retained for legacy records when present. Modern samples use the filename and tip number. Computed brushes, descriptor-only brush presets, textures, and Photoshop dynamics are not transferred. Set pressure, flow, taper and other behavior with the brush pane's **Edit** button (Brush Lab) after selecting a tip.

GMPDT preserves mask proportions and averages larger tips onto its 256-pixel native grid. Each import is limited to 128 sampled tips, 64 MiB on disk, 4096 pixels per source side, and 32 megapixels across the set. A malformed or unsupported sampled tip rejects the batch rather than silently leaving a partial import.
