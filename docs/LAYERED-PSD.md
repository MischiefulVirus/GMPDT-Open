# Layered Photoshop PSD interchange

In the unified editor on Windows and Linux, use **File → Open** for an existing
PSD and **File → Save As → Photoshop PSD (layered RGB)** to share an editable
copy. A dropped PSD defaults to opening in a new tab; placing it on an existing
canvas instead uses its composite. Local MCP can use **open_image** and
**save_as** with a PSD path. **open_image** returns `psdImportNotes` when
there are import details to review. The portable build does not need
Magick.NET for PSD.

This is a raster interchange format, not a full Photoshop document editor.
Keep an OpenRaster master and keep the original PSD. The first Save after
opening a PSD asks for a destination so the original isn't silently replaced.

- Supports 8-bit RGB PSD v1 raster layers, their pixel content/positions, names
  (including Unicode), visibility, opacity, common blend modes, alpha lock,
  clipping, editable grayscale raster masks, and single-level pass-through
  folders. PSD stores layer opacity with 8-bit precision.
- Reads raw, PackBits/RLE, ZIP, and ZIP-prediction layer pixels; writes raw
  channels and a merged composite. Windows and Linux share the same codec.
- The layered codec does not support PSB, non-RGB/high-bit-depth documents, nested/isolated/masked
  folders, off-canvas pixels or masks, custom blend ranges, protected layer
  positions, smart objects, editable Photoshop text/shapes, vector masks,
  mask feathering/density, or live effects. Unsupported editable layer content
  is rejected rather than flattened. If a GMPDT document uses live
  text/shapes/effects, keep the OpenRaster original and rasterize a copy before
  writing PSD.
- When a PSD opens with **PSD import notes** in the status bar, select it for
  details on what did not transfer. **PSD: single image** means the source had no
  usable layer stack, so GMPDT opened its saved composite as one editable
  Background layer. This does not make unsupported Photoshop layers editable.
  Other import notes include print resolution, guides,
  layer color labels, Photoshop layer comps, and XMP/EXIF/IPTC metadata.
  Imported unlinked raster masks use GMPDT's linked canvas-mask editing model.
  When source Photoshop data could not be copied, saving changes to the
  original PSD path is blocked. Choose a new PSD filename or an OpenRaster copy.
- Verified embedded sRGB profiles are read without changing RGB pixels and
  carried into PSD copies saved from that tab. An OpenRaster copy uses the
  same sRGB values but does not retain the original ICC bytes. If the embedded
  profile cannot be verified as sRGB, GMPDT refuses the import rather than
  assigning sRGB silently. Convert a **separate copy** to sRGB in a color-managed
  editor, or explicitly export a flattened sRGB PNG. Do not remove the profile
  before converting the colors.
- Named clipping paths, spot color rendering, non-square pixels, and legacy
  global mask modes are rejected rather than opened with a potentially
  different result. Standard per-layer raster masks remain editable.
  Known Photoshop layer blocks give specific errors for editable text,
  Smart Objects, vector masks, styles, and adjustments.
- Current guardrails: 256 MiB per PSD, no dimension above 30,000 px, 2,048 layer
  records, up to 48 million expanded canvas-layer pixels. A stack of ten
  1920 × 1080 raster layers uses about 21 million of those pixels.

## Opening 16-bit PSD artwork

**File → Open** automatically opens a flattened, opaque, three-channel RGB16 PSD v1
in a native 16-bit tab. Raw and PackBits/RLE composite compression retain the
original 16-bit values. ZIP, 16-bit Photoshop layers or masks, extra channels,
embedded ICC profiles and PSB are not accepted by this import path. Keep the
source PSD: this is an import, not a PSD16 round trip. Save the editable result
as `.gmp16`, or export a flattened 16-bit PNG. The precision PSD import does not
carry EXIF, XMP or IPTC into the exported PNG.

The format follows [Adobe's PSD specification](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/).
GMPDT's tests include a synthetic RGB document written using ImageMagick, in
addition to independent synthetic PSD resource and ICC fixtures, round-trip
coverage, and rejection cases.
