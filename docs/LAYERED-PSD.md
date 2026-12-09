# Layered Photoshop PSD interchange

In the unified editor on Windows and Linux, use **File → Open** for an existing
PSD and **File → Save As → Photoshop PSD (layered RGB)** to share an editable
copy. A dropped PSD defaults to opening in a new tab; placing it on an existing
canvas instead uses its composite. Local MCP can use **open_image** and
**save_as** with a PSD path. The portable build does not need Magick.NET for PSD.

This is a raster interchange format, not a full Photoshop document editor.
Keep an OpenRaster master and keep the original PSD. The first Save after
opening a PSD asks for a destination so the original isn't silently replaced.

- Supports 8-bit RGB PSD v1 raster layers, their pixel content/positions, names
  (including Unicode), visibility, opacity, common blend modes, alpha lock,
  clipping, editable grayscale raster masks, and single-level pass-through
  folders. PSD stores layer opacity with 8-bit precision.
- Reads raw, PackBits/RLE, ZIP, and ZIP-prediction layer pixels; writes raw
  channels and a merged composite. Windows and Linux share the same codec.
- Does not support PSB, non-RGB/high-bit-depth documents, nested/isolated/masked
  folders, off-canvas pixels or masks, custom blend ranges, protected layer
  positions, smart objects, editable Photoshop text/shapes, vector masks,
  mask feathering/density, or live effects. Unsupported editable layer content
  is rejected rather than flattened. If a GMPDT document uses live
  text/shapes/effects, keep the OpenRaster original and rasterize a copy before
  writing PSD.
- Image resources such as ICC profiles, metadata, print settings, and guide
  definitions are not preserved by PSD interchange; color rendering in another
  editor can differ. Imported unlinked raster masks use GMPDT's linked
  canvas-mask editing model.
- Current guardrails: 256 MiB per PSD, no dimension above 30,000 px, 2,048 layer
  records, up to 48 million expanded canvas-layer pixels. A stack of ten
  1920 × 1080 raster layers uses about 21 million of those pixels.

The format follows [Adobe's PSD specification](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/).
GMPDT's tests include a synthetic RGB document written using ImageMagick, in
addition to its own round-trip and rejection cases.
