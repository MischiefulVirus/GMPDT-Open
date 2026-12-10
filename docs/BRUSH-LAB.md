# Brush Lab and studio tools

Select Paintbrush and choose **Edit** in the brush pane to open Brush Lab. Use the
generated stroke and the scratch pad to compare settings without drawing on the
active image. Cancel keeps the current preset and canvas unchanged; Apply stores
the edited brush in the local custom library. Existing presets without advanced
settings keep their original defaults.

- **Dynamics:** Override pressure-to-size, pressure-to-opacity, and the response
  curve per brush, or inherit the global settings. Set minimum width/opacity,
  flow, start or end taper, speed response for width/opacity/spacing, scatter
  particle size/jitter, or an outline using the other swatch. Hardware input
  still depends on the desktop backend. End taper works on bounded strokes and
  does not replay multi-branch symmetry strokes.
- **Materials:** Add up to eight small color stamps from local images, the active
  layer, or the merged canvas. Capture respects the current selection. Materials
  can retain their color or use the foreground swatch. Choose sequential or
  deterministic random order, and reorder the materials in the editor.
- **Components:** A base brush can have up to two simpler paint overlays. Set
  width, offset, opacity, swatch, and blend for each overlay, or clip it to the
  base brush. The gesture still has a single undo. Overlay components are round
  brushes, not full nested presets.
- **Stipple and color:** In **Dynamics**, turn on **Non-overlapping stipple** to
  space discrete base dabs so their footprints do not overlap within the stroke.
  **Hue variation ±°** varies the hue per dab using the preset seed. A new stroke
  can paint over earlier strokes.
- **Paper texture:** Load an image as a repeating tile or try the original built-in
  **Subtle Paper**. Adjust the tile scale and strength. **Mask** changes coverage
  and has a minimum depth control; **Multiply** and **Overlay** affect pigment
  color. Optional per-stroke shifts are stable when a stroke is replayed.
- **Ribbon:** In **Materials**, enable **Roller / ribbon stroke** and choose
  **Repeat first tip**, **Repeat all tips**, or **Draw one tile**. The second
  and third choices follow **Tip order** (sequential or seeded random). Set
  the repeat length independently of brush width. Ribbon mode keeps pressure,
  selection, and paper texture and has separate ribbon hue controls; it ignores
  dab spacing, scatter, angle, flow, stipple, and wet pigment carry.
- **Library:** In the brush pane's **…** menu, create named groups, duplicate or
  delete custom brushes, and save favorite sizes. Export and import data-only
  `.gmpbrushes` packs locally. Import adds renamed copies if names collide. Packs
  do not contain or execute code.

## Other studio controls

- **View → Open Reference Image** opens a multi-image Reference Board with
  independent zoom and orientation, plus color sampling. Reference files are
  local and kept only in the window's session.
- **View → Navigator / Second View** opens a live view of the active document's
  composite. Zoom, pan, mirror, or rotate it without changing the image.
- **View → Color Studio** has an optional hue/saturation/value triangle and a
  session history of recently used foreground colors.
- **View → Solo Active Layer** shows just the selected layer in the editor. It
  does not toggle layer visibility or change the composite used for export.
- **Layers → Mark Active Layer as Draft** keeps the layer editable on the canvas
  but leaves it out of rendered exports, future timelapse captures, and rendered
  animation frames. In ORA projects GMPDT can reopen the layer in the same editing
  state; other readers see it hidden. Layered PSD export rejects draft layers
  rather than sending them unnoticed. Keep a native project copy for editing.
  Previously recorded timelapse frames are not retroactively changed.
- **Settings → User Interface → Keyboard Shortcuts…** lets you record and reset custom bindings for
  supported commands. Reserved shortcuts for text entry and draft navigation
  remain protected.
- **File → Recovery** can create bounded local snapshots without overwriting
  images. [Recovery details](RECOVERY.md).
- The animation timeline's **Onion settings** controls neighboring frame colors
  and opacity, paper removal, and a first-frame background guide. None of
  those display guides appear in exports.

See the [brush roadmap](BRUSH-ROADMAP.md) for differences still open.
