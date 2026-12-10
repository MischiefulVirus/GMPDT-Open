# Open and export old image formats with a codec pack

The **Legacy Image Formats** pack adds eight formats to **File → Open** and **File → Export…**. Open a Sun workstation image or an X11 screen dump, edit it, then export a copy for another tool. You can also start with an ordinary PNG and export it in a legacy format.

<a href="../examples/legacy-codec-pack/legacy-image-formats.gmpdtcodecs"><img src="../examples/legacy-codec-pack/thumbnail.png" alt="An illustrated floppy disk labeled Legacy Image Formats" width="192" height="144"></a>

## Install and try it

1. Download [legacy-image-formats.gmpdtcodecs](../examples/legacy-codec-pack/legacy-image-formats.gmpdtcodecs). On the GitHub file page, use **Download raw file** rather than saving the HTML page. If a browser adds a `.txt` suffix, remove that suffix.
2. In a GMPDT build that supports codec packs, open **Settings → Plugins → Image Codec Packs… → Install Pack…**. Pick the downloaded manifest, review its formats, and confirm. You don't need to restart.
3. Download [quadrants.ras](../examples/legacy-codec-pack/samples/quadrants.ras) the same way. Use **File → Open**, or drag the local file onto the editor. Zoom in: the top row should be red and green and the bottom row blue and yellow. The test image really is just **8 × 6 pixels**. You can [compare the reference PNG](../examples/legacy-codec-pack/samples/reference.png).
4. Choose **File → Export…**, select **Sun raster**, then give the copy a new name such as `quadrants-edited.ras`. Open that copy to check it. Use **Export…**, not **Save As**, for legacy formats. GMPDT won't export over the file you imported.
5. To remove these choices from the open and export pickers, return to **Image Codec Packs…** and remove the pack. Installing or removing a pack never converts your files.

## What's included

| Format ID | File extensions | What it opens and exports |
| --- | --- | --- |
| `sgi` | `.sgi`, `.rgb`, `.rgba`, `.bw` | Silicon Graphics images with an SGI header, not headerless raw RGB. Preserves transparency on export. |
| `sun` | `.ras`, `.sun` | Sun Raster workstation bitmaps. Exports one opaque image. |
| `xwd` | `.xwd` | Raster screen/window dumps from the X Window System. Exports one opaque image. |
| `wbmp` | `.wbmp` | Type 0 Wireless Bitmap for early mobile devices. Export uses black or white only: Rec. 709 weighted brightness below 128 becomes black, otherwise white. No gray or dithering. |
| `dcx` | `.dcx` | ZSoft multipage Paintbrush documents. Opens the **first page only**; exports **one** opaque page, never a multipage document or layer stack. |
| `avs` | `.avs` | AVS X raster images, not AviSynth scripts. Preserves transparency on export. |
| `mtv` | `.mtv` | MTV raytracer images, not movie files. Exports one opaque RGB image. |
| `hrz` | `.hrz` | Headerless slow-scan TV images. Export requires **exactly 256 × 240** and stores **6 bits per RGB channel** in 184,320 bytes. GMPDT refuses other sizes rather than scaling: resize a copy yourself if needed. |

**Transparency:** SGI and AVS are the choices for artwork that needs to stay transparent. For the other six formats, GMPDT composites transparent and semi-transparent pixels onto **white** in the exported copy. If you want another matte color, put a filled layer behind your artwork before exporting. The export itself doesn't change your working layers.

An export is a rendered still, not an editable project or an archival conversion. Save your layered project separately; don't expect an extra page, metadata or higher-precision source channels to survive a round trip. The pack limits files to 32 MiB, 16,384 pixels per side, and 16,777,216 total pixels. Headers and padding count toward the exported byte limit.

## Make or distribute a pack

A `.gmpdtcodecs` file is plain UTF-8 JSON. This is a complete pack that enables just Sun Raster and SGI:

```json
{
  "schemaVersion": 1,
  "name": "Workstation Rasters",
  "codecs": ["sun", "sgi"]
}
```

Pick unique IDs from the table; the name is a display label. A pack **selects reviewed readers and writers already shipped with GMPDT**, by ID. It can't add a DLL, tell the app to launch an external converter, or register a URL as a codec. Supporting a genuinely new algorithm requires adding it to the application, reviewing it and shipping a build containing it, then referencing its ID in a pack. A new manifest alone cannot add an unknown algorithm. The same manifest works for all eight imports and exports; use a GMPDT build that includes the writers.

For an Exchange listing, the upload is the **manifest itself**, not a ZIP of this example directory. The [thumbnail](../examples/legacy-codec-pack/thumbnail.png) is a separate optional image. Sample files and developer scripts below are for trying the formats, **not** payloads to install. The Exchange must validate and scan a submission before distributing it. An official maintainer pack can skip the human approval queue, not the scan. If scanning is unavailable, uploads stay paused rather than being labeled clean. A downloaded manifest can also be imported locally; that does not imply it went through the Exchange.

## Golden sample files

Each file was built from original four-color test artwork with no third-party content. The samples' expected colors, dimensions, frame counts and decoded RGB checksums are [recorded here](../examples/legacy-codec-pack/samples/expected.json).

| Test | Files | Expected |
| --- | --- | --- |
| Workstation formats | [SGI](../examples/legacy-codec-pack/samples/quadrants.sgi) · [Sun Raster](../examples/legacy-codec-pack/samples/quadrants.ras) · [XWD](../examples/legacy-codec-pack/samples/quadrants.xwd) | 8 × 6 with red, green, blue and yellow quadrants. |
| Raytracer and visualization formats | [AVS](../examples/legacy-codec-pack/samples/quadrants.avs) · [MTV](../examples/legacy-codec-pack/samples/quadrants.mtv) | The same four colors at 8 × 6. |
| Wireless bitmap | [WBMP](../examples/legacy-codec-pack/samples/quadrants.wbmp) · [reference](../examples/legacy-codec-pack/samples/reference-mono.png) | 8 × 6. Top left and bottom right are black; the other corners are white. |
| Multipage Paintbrush | [DCX](../examples/legacy-codec-pack/samples/quadrants.dcx) | Two 8 × 6 pages. The editor should show the first page in the usual four colors, **not** the inverted second page. |
| Slow-scan TV | [HRZ](../examples/legacy-codec-pack/samples/quadrants.hrz) | Same four colors, with each quadrant 128 × 120. The larger download is the native uncompressed format. |

To independently inspect the checked-in sample set, run the following from the repository root with Python 3 and ImageMagick 7 on your path:

```sh
python examples/legacy-codec-pack/make_samples.py
```

This compares **every RGB pixel** against its expected value. Add `--check-pillow` if Pillow is installed for a second implementation's check on SGI, Sun Raster, and DCX. Pass `--write` only to regenerate the committed inputs. Four samples (WBMP, AVS, MTV and HRZ) are written directly by the Python reference encoders; the other four use the ImageMagick CLI.

### Check files exported by GMPDT

1. Open each `quadrants.*` legacy sample and export it to the **same format and filename in a different directory**, e.g. `codec-output/quadrants.ras`. Don't overwrite the input samples.
2. Run `python examples/legacy-codec-pack/make_samples.py --verify-exports codec-output --check-pillow`. This reads the **exported files**, verifies their dimensions and every RGB pixel, and requires exactly one output image per file, including DCX.
3. To check transparency, run `python examples/legacy-codec-pack/make_samples.py --make-alpha-inputs alpha-input`. Separately open and export `alpha-8x6.png` to seven formats and `alpha-256x240.png` to HRZ. Name the results `alpha-output/alpha.sgi`, `alpha-output/alpha.ras`, etc., using the first extension listed in the table.
4. Run `python examples/legacy-codec-pack/make_samples.py --verify-alpha-exports alpha-output --check-pillow`. It checks alpha retention, the white matte, the WBMP black/white cutoff, and HRZ's reduced precision. Omit `--check-pillow` to use only ImageMagick.

The verifier never installs a pack, calls the Exchange or writes into an export folder. Its export modes inspect files you've already generated in GMPDT.
