# Layers, selections, and effects

[Back to the guide](README.md)

Use the [Afterimage starter](examples/afterimage-starter.ora) for the exercises
below. Save a separate working copy before editing.

## Bring in an image without flattening your project

- **File → Open** opens a new tab. To bring an image into the current tab, use
  **Layers → Import From File** or drag in a supported local image and choose a
  destination: **New layer**, **Active layer**, or **New image tab**.
- To place an image you copied, use **Edit → Paste**. Use **Paste Into New Layer**
  when the original layer must remain separate. **Paste As New Image** opens a
  separate tab. **Copy Merged** copies from the visible composite rather than
  only the selected layer.
- If the pasted or imported pixels have move/resize handles, place them while
  the edit is still floating. Use the checkmark or **Enter** to commit, or use
  **Esc** to cancel. A formatted text field may handle paste itself; click the
  canvas before pasting an image.
- If a browser does not supply transferable image data, save the image locally
  and import it. This also helps distinguish a browser drag type from an
  unsupported image format.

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

![GMPDT Layers panel showing a hidden alternate layer and independently selected ink layer](images/layer-eyes.png)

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

## Selections and transforms

Start with **Rectangle Select**, **Ellipse Select**, **Lasso**, or **Magic Wand**.
The selection constrains where operations apply. Use **Edit → Illustration
selection** for a color range, expanding/contracting the edge, or the Selection
Brush. Try **Ctrl+D** if an operation seems unexpectedly clipped.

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

## Exercise: turn Afterimage into a glitch variant

1. Open your Afterimage copy. Select **Highlights** and choose
   **Layers → Duplicate Layer** (**Ctrl+Shift+D**).
2. Choose a filter from **Effects**. For a glitch piece, try the **Denpa** or
   **Glitch** section. An effect with parameters previews on the canvas; change
   a value, compare, and accept only the version you want. Some simple effects
   apply immediately, so keep the duplicate.
3. Lower the duplicate's opacity in the Layers panel, or try a different
   blending mode in **Layer Properties** (**F4**).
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
