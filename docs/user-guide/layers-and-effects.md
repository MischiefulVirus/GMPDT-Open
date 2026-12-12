# Layers, selections, and effects

[Back to the guide](README.md)

Use the [Afterimage starter](examples/afterimage-starter.ora) for the exercises
below. Save a separate working copy before editing.

## Bring in an image without flattening your project

- **File → Open** opens a new tab. To bring an image into the current tab, use
  **Layers → Import From File** or drag in a supported local image and choose a
  destination: **New layer**, **Active layer**, or **New image tab**.
- To place an image you copied, use **Edit → Paste**. Use **Paste Into New Layer**
  when the original layer must remain separate. **Paste As New Image** (Ctrl+Alt+V)
  opens an unsaved tab. Press Ctrl+S to keep it. The same applies when you drop
  an image from a browser into a new tab without a local file.
  **Copy Merged** copies from the visible composite rather than only the selected layer.
- If the pasted or imported pixels have move/resize handles, place them while
  the edit is still floating. Use the checkmark or **Enter** to commit, or use
  **Esc** to cancel. A formatted text field may handle paste itself; click the
  canvas before pasting an image.
- If a browser does not supply transferable image data, save the image locally
  and import it. This also helps distinguish a browser drag type from an
  unsupported image format.

## Opening and saving large OpenRaster projects

An ordinary layered `.ora` can use up to **48 million canvas pixels across all
layers**. For example, five layers fit on a 3840 × 2160 canvas; six exceed the
limit. A small, cropped layer still counts as one full canvas because GMPDT
expands it for editing. Layer pixels, raster masks and compact ink together
also have a **256 MiB** storage limit.

If saving would exceed the canvas or layer-storage limits, GMPDT refuses the
save **before replacing the existing file**. To keep the original artwork,
reduce the canvas size or merge layers in a separate copy. Opening also checks
the PNG inputs (96 million source pixels in total) and the archive sizes, so a
valid project made in another editor can be too large for GMPDT to open.

## Preview layer visibility and export a JPEG

Toggle **Visible** in **Layer Properties** to preview the layer on the canvas.
Choose **OK** to keep the change or **Cancel** to restore the previous visibility.

When you choose JPEG in **File → Export**, set **JPEG quality** from 1 to 100.
The default is 90. Lower values compress more and usually produce smaller files.

## Use the right kind of layer

| Goal | Tool |
| --- | --- |
| Paint without touching the background | **Layers → Add New Layer**. Paint on the new transparent layer. |
| Confine paint to the nontransparent pixels already on this layer | **Layers → Illustration layers → Toggle Alpha Lock**. |
| Keep a color or texture inside another layer's visible shape | Place the color above its base and choose **Toggle Clip to Layer Below**. |
| Hide and reveal parts without deleting the underlying pixels | Add a **Layer Mask** and paint its coverage. |
| Work on a sketch that must not show up in delivery | **Layers → Mark Active Layer as Draft**. It stays editable and visible in the canvas but is skipped by rendered exports. |
| Hide or reveal a layer in the composite | Click that layer's eye, even if another row is selected. Click again to show it, or undo the visibility change. |
| See an individual layer without altering the delivered composite | **View → Solo Active Layer**. |
| Organize related layers | Use **Folder from Layer and Layer Below…** for adjacent layers, or use **Layers → Color Labels**. |

![Click the eye for Alternate cloud without changing the selected Moon halo layer.](images/walkthrough-layers.png)

**Erase through layers:** Select the Eraser and turn on **All layers** in the
tool options. Stroke across the canvas to erase the visible raster layers
under the brush in one undo step. A selection limits the edit; hidden and
alpha-locked layers, editable text/shapes and comic panels, adjustments, clipped
mask/stencil rows and ordinary layer masks stay unchanged. Turn **All layers**
off to erase only the active layer.

A draft layer marked after a timelapse was recorded does not remove pixels from
already-captured frames. Save the editable project as ORA; another ORA reader
may display a visible GMPDT draft as hidden. PSD export will not silently send
draft layers; remove drafts from a delivery copy or keep the work in ORA.

### Preview layer opacity and blend

Open **Layer Properties** by double-clicking the layer row, pressing **F4**,
or clicking the sliders icon at the bottom of **Layers**. Drag the opacity
slider or set a percentage next to it. The canvas and layer row show the
change while the dialog is still open. Try a blend mode in the same dialog,
then click **OK** to keep both changes as one undo step or **Cancel** to
restore the original. These instructions are for ordinary raster documents;
16-bit tabs use their own layer controls.

## Exercise: mask the horizon light

1. Select **Horizon light**, then press **Ctrl+D** to clear any selection.
2. Choose **Layers → Illustration layers → Layer Mask → Add Mask from Selection
   or White**. With nothing selected, the white mask reveals the whole layer.
3. Choose **Edit Mask with Brush**. Select the regular Paintbrush and set the
   foreground to black. Paint across a small piece of the moon to conceal it.
4. Switch to white and paint back over part of the hidden area. Gray gives
   partial coverage. Turn off **Edit Mask with Brush** before painting the
   original artwork again.
5. Toggle **Mask Enabled** to compare. Save the `.ora`, close it, and reopen it
   to keep the underlying artwork and mask editable.

To use a selection as a mask, make the selection before adding the mask. Use
**Edit → Deselect All** when you're done; an active selection can restrict later
brush edits. Use a clipping layer instead if you want another separate layer,
such as shading, to follow the silhouette of a base layer.

## Paint a separate clipped mask or stencil

A clipped control is a separate 8-bit row, unlike the attached layer mask
above. Select the artwork, then choose **Layers → Monochrome Ink → New Clipped
Mask (8-bit)** or **New Clipped Stencil (8-bit)**.

- **Mask:** blank areas leave the art visible; white strokes hide it.
- **Stencil:** blank areas hide the art; white strokes reveal it. The group
  can disappear when you first add an empty stencil. Start painting with white.
- Gray and translucent marks make a partial change. Brush with black or use
  the regular Eraser to clear coverage. The control row's opacity scales its
  effect, and its eye icon turns the effect on or off without editing the art.

Each control affects the clipping group below it, including earlier clipped
paint, so adding or moving a nonclipped layer can change which group it
controls. Existing 8-bit ink can be converted from the same menu. Use **Return
to Regular 8-bit Ink** to keep the white coverage as a regular paint layer
instead. Save as ORA to edit the roles in GMPDT. Other ORA editors may ignore
those roles; use a flattened PNG or flatten a delivery copy when matching the
composite is more important than keeping all layers editable. Layered PSD
export does not silently drop the controls.

## Reuse a replaceable artwork layer

1. Select an ordinary raster layer with your placeholder artwork (or make a
   rectangular selection to specify the frame). Choose **Layers → Mark as
   Replaceable Artwork**. The current pixels do not change.
2. To place a cover or label at an angle, choose **Layers → Perspective Warp**,
   drag the four handles and press **Enter**. Mark the layer before warping so
   GMPDT can store the new frame. An ordinary layer mask can keep the artwork
   behind other objects.
3. Choose **Layers → Replace Artwork…** and pick a local image. Different aspect
   ratios are center-cropped to fill the same frame. The swap keeps the layer
   mask, opacity, blend mode, clipping and live effects; **Ctrl+Z** restores
   the previous artwork.
4. Save the template as **OpenRaster (.ora)**. Use **Export** to make a flattened
   image without changing the template. To keep the current pixels but stop
   treating the layer as a template, use **Layers → Remove Artwork Frame**.

Different tools can still edit the raw pixels, which the next swap replaces.
Full-layer Mesh Warp and nonrectangular image crops bake the frame; use
Perspective Warp or a layer mask when you need the artwork to stay replaceable.
This is a native GMPDT template feature, not a linked file or Photoshop Smart
Object.

## Selections and transforms

Start with **Rectangle Select**, **Ellipse Select**, **Lasso**, or **Magic Wand**.
The selection constrains where operations apply. Use **Edit → Illustration
selection** for Color Range, Expand Selection, Contract Selection, Feather
Selection, or the Selection Brush. Try **Ctrl+D** if an operation seems
unexpectedly clipped.

**Feather Selection** softens the existing selection edge for the next paint,
fill, or adjustment. Set a radius from 1 to 127 image pixels. A selection that
touches the canvas edge is treated as continuing past that edge. **Ctrl+Z**
restores the previous selection.

- **Move Selected Pixels** manipulates the contents. **Move Selection** moves
  only the marquee. Finish or cancel the floating operation before changing
  tools if you want to control exactly what is committed.
- **Image → Resize** resamples pixels. **Image → Canvas Size** changes the
  available canvas around the existing art. These do different things.
- For a [mesh warp](../MESH-WARP.md), choose **Layers → Mesh Warp**, set the
  knot columns and rows, and choose whether to constrain the warp to
  **Selected pixels only**. After starting, drag the handles and press **Enter**
  to apply or **Esc** to cancel. **Layers → Perspective Warp** still uses four
  corners to distort the whole layer.
- For a caption you will revise, use the **Text** tool and keep it on an editable
  text layer. Reopen it with **Layers → Illustration layers → Edit Text Layer**.
  Likewise, keep shapes editable when you expect to change them. Rasterize a copy
  when a raster-only operation asks for one.

## Exercise: align two objects as one undo

1. Add a transparent layer, make a small solid shape on it, commit the shape,
   and **Rasterize Active Layer** if it is still editable. Repeat for another
   shape on another layer. Start with both shapes away from the canvas edge.
2. In the Layers list, click one layer and **Ctrl-click** the other. Use
   **Shift-click** for a range. The active row still matters for single-layer
   tools, even while several rows are selected.
3. Open **Layers → Selected Layers**. Choose an alignment to the canvas or
   the combined bounds. Try moving by an offset or flipping the group.
4. Press **Ctrl+Z** once; an accepted group operation has a single undo entry.

Group transforms are menu commands, without on-canvas group handles. Keep
editable originals; flips and quarter turns can require rasterizing live
text or shapes. Adjustments aren't ordinary raster layers. A transform that
would cut pixels off the canvas may be rejected; move the objects inward or
increase the canvas size, then try again.

## Find and compare effects

In a standard raster document, open **Effects → Find Effects…**. Search by
name, category, or words from an effect's description. Try `glitch dct`, or
choose a category to narrow the list. The finder includes adjustments and
already enabled plug-ins. The original effects and adjustment menus still work.

![Find Effects searching for glitch, with categories, Favorites, Recent, and Preview visible.](images/find-effects-glitch.png)

- Turn on **Recent only** to reopen a successfully applied effect with fresh
  defaults. Trying a preview and canceling does not add it. **Ctrl+F** stays
  separate: it repeats the last effect with the exact accepted settings.
- Select a result and choose **Add Favorite**. Turn on **Favorites only** to get
  back to it, or choose **Remove Favorite** to unpin it. Favorites are saved
  locally in your editor profile. They remember the effect, not slider settings.
  A saved plug-in favorite may be unavailable while its plug-in is disabled.
- Choose **Preview…** to try the selected effect on the canvas without changing
  its layer. You can also use **↑/↓** and **Enter** from the search box or results.
  Even a simple effect such as **Invert Colors** can preview from the finder; its
  original menu command still applies immediately. A result labeled **Open Tool…**
  opens that tool's own workflow instead.
- In the preview dialog, turn on **Show original (before)** to see the canvas
  without this pending effect. Clear it to see the latest render. Use **Tab** to
  focus the checkbox and **Space** to toggle it. Changing parameters while looking
  at the original still updates the preview in the background.
- **Before/after split** keeps both views visible on the same canvas. Drag the
  slider in the effect dialog (or focus it and use the arrow keys) to move the
  divider: original artwork on the left, preview on the right. The slider
  waits for the current preview; it never changes what **Apply** commits.
- **Apply** uses the latest ready effect, even while the original is visible.
  **Ctrl+Z** undoes the edit in one step. **Cancel** keeps your pixels and undo
  history as they were.

To work with a native 16-bit document, use the [precision tab's own controls](../HIGH-BIT-DEPTH.md).

## Reuse a nondestructive effect recipe

1. On an ordinary raster document, choose the layer you want to change, then
   open **Layers → Effect Stack**.
2. Click **Load VHS Cover** to stage CRT Signal Damage, Chromatic Aberration,
   and Film Grain. The stack runs from top to bottom. While **Preview on canvas**
   is checked, the result updates onscreen for canvases up to 4 megapixels,
   including while you adjust an effect's parameters.
3. Pick a row and use **Edit Parameters**, **Toggle Effect**, or **Move Up/Down**.
   Uncheck **Preview on canvas** to compare with the layer before your changes.
   Click **Apply** to make one undoable edit; the original layer pixels stay intact.
4. Type a recipe name and use **Save Recipe** to save a standalone `.gmpfx` file.
   In a different project, open **Effect Stack → Open Recipe** to reuse it.
   Loading a recipe replaces the staged list, but does not affect the layer
   unless you apply the changes.
5. Save the project as `.ora` to reopen and edit the stack in GMPDT. Export the
   **composite** to include the effect in a flattened PNG. Individual layer
   PNG exports still contain the original layer pixels.

Recipes carry up to eight supported built-in effects, in order, with their
parameters, on/off state, and noise seed. They do not contain source artwork or
load plugins. Existing editable single effects in older projects still work.
Opening the stack editor lets you convert compatible built-in single effects.

## Exercise: turn Afterimage into a glitch variant

1. Open your Afterimage copy. Select **Highlights** and choose
   **Layers → Duplicate Layer** (**Ctrl+Shift+D**).
2. Open **Effects → Find Effects…** and try **Denpa** or **Glitch**. Compare the
   duplicate using **Show original (before)**, then choose **Apply**.
3. Lower the duplicate's opacity in the Layers panel, or try a different
   blending mode in **Layer Properties**. Double-click the layer row, click the **Layer Properties** sliders icon at the bottom of the Layers panel, choose **Layers → Layer Properties…**, or press **F4**.
4. To keep a supported effect editable, instead choose **Layers → Illustration
   layers → Set Editable Effect on Layer**. To affect the layers underneath, use
   **Add Adjustment Layer**. Not every effect is available in editable form.
5. Save the working ORA. Use **File → Export** for a PNG copy. You can undo a
   committed edit with **Ctrl+Z**; leave the original starter unchanged.

For your own color effects, choose **Effects → Custom Pixel Filter…**.
A [short formula recipe](../CUSTOM-PIXEL-FILTER.md) shows how to offset color
channels, adjust sliders, and save a local preset without writing a plugin.

Individual effects and parameter ranges are listed in the
[effect reference](../REFERENCE.md). To use another app, see
[RGB PSD interchange limits](../LAYERED-PSD.md).

Testing a candidate? See [how to reproduce and share effect workflow results](../EFFECT-WORKFLOW-VERIFICATION.md).
