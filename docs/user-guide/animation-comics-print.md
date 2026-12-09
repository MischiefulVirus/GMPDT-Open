# Animation, comics, and print

Keep an editable master and export a separate delivery file. Use **.gmpanim** for a layered animation timeline, **.gmpcomic** for ordered editable pages or a cover spread, and **.ora** for a standalone layered illustration. GIF, APNG, print PNG, and CMYK exports are rendered copies.

[Back to the guide](README.md)

## Make a frame-by-frame loop

The timeline is for frames you deliberately create and time. A *cel* is the artwork for a frame; one cel can have separate ink, color, and background layers.

1. Start a small transparent canvas, for example **256 × 256 px**. Paint a ball on its own layer and leave empty space around it. Or open the [layered Afterimage practice file](examples/afterimage-starter.ora) and animate one layer across a few cels without resizing the canvas. Open **Studio → Animation Timeline…** and click **Capture canvas** to make the first frame.
2. Use **Duplicate frame** to start from the same art, or **New blank frame** to draw a pose from scratch. Select a row and click **Edit selected frame** to edit that cel's layers in a linked canvas tab. Repeat for the contact and rebound poses. Use **Earlier** and **Later** to change the order. **Replace frame** is for intentionally replacing the selected frame with the current canvas, not the normal way to save changes to a linked cel.
3. Turn on **Onion skin** while editing a cel. Open **Onion settings…** to choose which neighboring frames to see, give them contrasting tints, and adjust opacity. Try 25% opacity. If the white paper in an adjacent cel hides its drawing, enable **Remove white paper from ghosts**. **Show first frame behind the current cel** is useful for lining up a recurring background; neither it nor the other ghosts becomes part of the artwork or export.
4. Select each frame and set **Duration (ms)**. Try **120 ms** in the air, **70 ms** at contact, and **90 ms** on the rebound. Click **Play / pause** and adjust until it loops cleanly. Every frame must have the same canvas size; make an intentionally smaller pose on a layer, not by resizing its cel. For long animations, use separate shots: the timeline caps at 240 frames and 4096 px per side, and large timelines can hit the total pixel limit sooner.
5. Use **Save project…** in the timeline to keep the layered cels, order, and timings in a `.gmpanim` file. Reopen it with **Open project…** in the timeline. Keep the project even if all you need to share is one rendered loop.

![Animation Timeline with five synthetic bouncing-ball frames and per-frame duration](images/animation-timeline.png)

**Export APNG…** keeps full per-pixel transparency, so it is the better choice for an antialiased ball over a transparent background when the viewer supports it. An APNG can have a `.png` extension; check the loop in an animation-capable viewer. **Export GIF…** is useful when a destination requires GIF, but its indexed palette and limited transparency can change gradients or soft edges. **Import GIF…** and **Import APNG…** bring in rendered frames, not their original layers. They must match the existing timeline dimensions, or you can start a fresh timeline.

### Record a drawing process instead

Turn on **Studio → Timelapse → Record edits** before drawing. Work on the document, then choose **Studio → Timelapse → Export Timelapse…** to create a GIF of the recorded edits. You can set its playback speed and choose whether to include a project summary. It needs at least two captures and cannot recover edits made before recording. A timelapse is neither a recording of your whole desktop nor a replacement for a `.gmpanim` project.

## Organize a comic and lay out a cover

1. Choose **Studio → Create Comic Page…**. Start with **US Comic at 300 ppi** for a print exercise or **Web page, 1080 × 1920** for a vertical read. Set **Panel rows**, **Panel columns**, and **Border margin**. For a six-panel page, try 3 rows and 2 columns.
2. To split one frame into two, use **Rectangle Select** around that frame and choose **Studio → Divide Comic Panel…**. Choose rows or columns, the panel count, gutter, and border thickness. Preview the result and click **Apply**. The borders land on a new, undoable layer; the tool does not cut or erase existing artwork. With no selection, the division applies to the page inside its inset margin.
3. Open or create the other pages and choose **Studio → Save Comic Project…**. Use the organizer to order them, exclude scratch tabs without closing them, and save a `.gmpcomic` project. **Open Comic Project…** restores them in reading order. Saving a page tab alone does not update that project: run **Save Comic Project…** again after changes. Projects allow up to 128 pages and have file-size and layered-pixel limits, so split large books into volumes.
4. Use **Studio → Export Comic Project Pages…** to produce numbered PNGs in project order. **Export Open Tabs as Comic Pages…** is a different command: it includes all open tabs in their present order. Neither is a substitute for the per-page crop and DPI choices in **Export Comic Print PNG…**.

### Example: a 6 × 9 inch paperback cover

Ask the printer for the exact face size, spine width, bleed, and safe inset before creating real files. The spine depends on the paper and page count. Convert inches to pixels by multiplying by the requested DPI and rounding to the nearest pixel.

- In **Studio → Create Cover Spread…**, try **1800 px** face width and **2700 px** height, **90 px** spine, **38 px** outer bleed, **75 px** safe inset, and **300** Print DPI. These are example numbers, not a printer's specification.
- The spread is **3766 × 2776 px**: back cover on the left, spine in the middle, front cover on the right. Extend background art to the outer edge and keep text inside the face's safe guides. **Studio → Toggle Manuscript Guides** toggles the overlay without adding marks to the image. Save with **Save Comic Project…**; saving only an ORA keeps the art, not the cover's print geometry.
- Open **Studio → Export Comic Print PNG…** on that tab. **Full canvas / bleed** keeps all **3766 × 2776 px**; **Trimmed page** removes the outer bleed for **3690 × 2700 px**; **Safe area** crops farther in, so don't send that to a printer requesting bleed. The guides and draft layers are not printed. Changing **Print DPI** updates the PNG density tag, not its pixel count or sample detail. If a printer asks for more detail, pick the correct dimensions before drawing rather than retagging at a higher DPI.

![A GMPDT cover spread showing the left back cover, narrow center spine, right front cover, outer trim, and inner safe guides](images/comic-cover-guides.png)

The screenshot uses a small mountain-cover study to show the guides. Apply your own printer's dimensions for a production spread.

## Soft-proof and deliver a print file

1. Work in the normal sRGB canvas. Ask the print provider which CMYK output profile and file type they need. Use **Studio → Document Print Profile… → Choose ICC…** to assign their `.icc` or `.icm`. Save the working artwork to ORA; GMPDT stores the profile with it. Assigning it does not recolor the layers, and you can undo the change or use **Clear Profile**.
2. Open **Studio → CMYK Soft Proof…**. Compare **Original (sRGB)** with **CMYK proof**. Use **Simulate paper white** to see the expected change in paper tone. For example, if an electric blue loses separation from nearby purple in the proof, adjust those colors in the sRGB master, then open a fresh proof. The view is a snapshot on white, not an always-on display filter or a monitor-calibrated proof.
3. Export the format approved by the provider. Keep the ORA for future edits.

| Delivery option | What it produces |
| --- | --- |
| **Studio → Export CMYK PSD…** | A flattened, 8-bit-per-channel CMYK PSD with the printer ICC embedded. It composites transparency onto white and excludes draft layers. If no profile is assigned, the exporter lets you select one for this export without changing the document. |
| **Studio → Export CMYK TIFF…** | A flattened, 8-bit-per-channel CMYK TIFF, also composited onto white. It uses the separate generic conversion with no embedded printer ICC; it does not use the assigned profile or the soft-proof settings. |
| **Studio → Export Comic Print PNG…** | A raster PNG with the requested crop and density tag, not the profiled CMYK conversion. |

If soft proof or CMYK PSD reports a dependency error, check for Little CMS 2 (`liblcms2.so.2` on Linux or `lcms2.dll` available to GMPDT on Windows). The app does not bundle the library or printer profiles. An RGB display profile is not a CMYK printer output profile. If the printer requires profiled TIFF, layered CMYK, or 16-bit CMYK, these export commands do not supply it. Ordinary layered PSD interchange supports a subset of 8-bit **RGB**, not layered CMYK.

## Inspect or rotate a 16-bit PNG without reducing precision

If the job is just to check sample values or rotate a high-precision PNG, keep it out of the main painting workspace.

1. Choose **File → 16-bit PNG Tool… → Open 16-bit PNG…** and select a still 16-bit-per-channel PNG. Click or scrub the preview for the original **RGBA** values, each in the range **0–65,535**. For a grayscale file, the inspector repeats its gray sample as R, G, and B.
2. Try **Rotate 90° Clockwise**, then inspect the same landmark at its new position. For example, if a landmark read **32768, 12000, 50000, 65535**, the same sample should still read those numbers. **Mirror Horizontally** and **Mirror Vertically** also move samples without resampling.
3. Use **Save PNG Copy…** with a new filename. The tool keeps the 16-bit channel layout and supported color, transparency, and physical-resolution metadata. It swaps resolution axes after a quarter turn, writes noninterlaced output, and drops unrelated metadata such as text or EXIF. It will not overwrite an existing file.

The preview bitmap is 8-bit and not color-managed; what you see is not a precision test. The readout and saved copy are the 16-bit paths. The main editor's painting, layers, masks, plugins, and effects still use 8-bit raster data. The tool supports grayscale, RGB, grayscale with alpha, and RGBA still PNGs, including interlaced input. APNG is not supported here. The tool limits inputs to 96 MiB encoded, 8,388,608 total pixels, and 32,768 pixels per side.

Further references: [Illustration workflows](../ILLUSTRATION-WORKFLOWS.md), [Comic workflow](../COMIC-WORKFLOW.md), [Print profiles](../PRINT-PROFILES.md), [Layered PSD interchange](../LAYERED-PSD.md), and [High-bit-depth PNG](../HIGH-BIT-DEPTH.md).
