# Monochrome ink layers

Use **Layers → Monochrome Ink** for line art that uses one color and a separate
amount of coverage per pixel.

- **New 1-bit Ink Layer** makes a transparent layer for hard-edged ink. Coverage
  below 50% is cleared; coverage at or above 50% becomes fully opaque.
- **New 8-bit Ink Layer** makes a layer for soft edges. It keeps all 256 alpha
  levels, so pressure opacity, erasing, and antialiasing can stay gradual.
- **Convert Alpha to 1-bit Ink** and **Convert Alpha to 8-bit Ink** convert the
  current raster layer using its existing transparency. They replace all its
  colors with the foreground tint.
- **Extract Dark Lines as 8-bit Ink** converts lightness and existing alpha into
  ink coverage. White paper becomes clear; dark marks keep more ink.
- **Set Ink Color from Foreground** recolors the whole ink layer without changing
  its coverage. Changing the foreground swatch by itself does not change the
  layer's color.
- **Convert Ink to Regular Layer** keeps the current appearance and lets you
  paint and apply color effects normally. Editable text, vector shapes, and
  comic panel objects are not directly convertible to ink.

Ink conversion, painting, and recoloring are undoable. The ink layer's current
paint preview can use the drawing color during an active stroke; the committed
stroke uses the layer tint and coverage. An RGB-only effect will not create
multiple colors on a compact layer. Convert it to a regular layer first if you
want an RGB effect. Opacity, blending, and layer masks still work separately.

Save as **OpenRaster (.ora)** to keep the ink depth, tint, and exact coverage.
The current painting surface uses a regular bitmap as an editable preview,
but committed ink history and the project extension use real packed 1-bit or
8-bit coverage. OpenRaster files also include compatible ordinary layer PNGs
for other editors. Those editors and PSD/PNG exports can preserve the
appearance but not GMPDT's editable ink mode.
