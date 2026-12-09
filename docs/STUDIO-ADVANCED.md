# Advanced illustration studio

## Select and edit layers together

Use Ctrl or Shift in the Layers list to select individual rows or a range.
**Layers → Selected Layers** moves the group by an offset or aligns the selected
content to the canvas or to its combined bounds. It also offers group flips and quarter turns.
An accepted operation gets one undo entry. The default single-layer tools stay
single-layer. Raster masks follow the layer. Live text and vector layers can move
without rasterizing, but some transforms and effects require explicitly rasterizing
a copy first. Transforms that would clip off-canvas pixels are rejected instead of
cropping them silently.

## Brush Lab curves and vector tips

In **Brush Lab**, enable per-preset dynamics and add pressure or speed response
curves for size, opacity, or spacing. Existing presets inherit their original
settings. **Materials** accepts a restricted single-path SVG with a viewBox and
solid fill. It keeps the path for brush-size rendering and a small raster
fallback in the saved preset. Scripts, external references, styling, and arbitrary
SVG scenes are not accepted.

## Perspective and workspace

**View → Drawing Guides → 3D Perspective Box** adds a rotatable wireframe with
camera, scale and depth controls; reposition it on the canvas and draw near it
to snap a stroke along a projected axis. Like the Bézier guide, the box is
per open tab and is not part of the saved or exported artwork.

**Studio → Arrange Panels** swaps the Tools and Inspector sides, moves History,
Layers and Colors up or down, and opens their live controls in floating panels.
Close a floating panel to put it back. Save a named layout to reuse the
arrangement. The default workspace is unchanged.

## Comic covers and print color

- **Studio → Create Cover Spread** makes a back/spine/front canvas based on
  separate cover, spine, bleed and safe dimensions. The print guides never
  become image pixels. Save as a comic project to keep the cover setup together
  with the editable artwork; the cover geometry isn't stored in standalone ORA.
- **Studio → Export Comic Print PNG** exports the full, trimmed, or safe
  rectangle at original pixel resolution and writes a print DPI tag. It does
  not change the source canvas or resample the image.
- **Studio → Document Print Profile** assigns a CMYK printer ICC/ICM profile for
  proofing and export. OpenRaster keeps the output profile. The ordinary
  editing canvas still uses sRGB; this is not a selectable RGB working-space
  pipeline. See [print profiles](PRINT-PROFILES.md).
- **Studio → Export CMYK PSD** writes a separate, flattened, 8-bit CMYK PSD
  with the printer profile embedded. It composites transparency onto white and
  requires Little CMS 2, as does CMYK soft proof. It is not layered CMYK PSD
  editing or a replacement for the working ORA project.

## Inspect 16-bit files without reducing precision

**File → 16-bit PNG Tool** opens a separate PNG workspace. Inspect original
16-bit channel values, mirror or rotate the image, then export a new PNG while
preserving sample depth. The on-screen preview is for inspection and is
8-bit; the file samples stay 16-bit. This does not enable 16-bit painting,
compositing, effects, or layered documents in the main editor. See [high-bit-depth PNG](HIGH-BIT-DEPTH.md).

The project still lacks the original editor's specialized low-bit-depth ink
layer storage and a full high-bit-depth paint/compositing pipeline. These are
separate from the PNG inspection tool.
