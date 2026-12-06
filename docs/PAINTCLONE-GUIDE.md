# GMPDT editing and automation

## Editing on the canvas

- **Image tabs** each have a close button. Middle-click a tab to close it, or use **Ctrl+W** for the active tab. Dirty tabs ask whether to save.
- **Images** dragged onto an open document can go on a new layer, on the active layer, or in a new image tab. For a layer placement that is larger than the document, choose **Resize canvas** or **Keep size**. Drag inside the placement to move it and drag a corner to resize it. **Shift** keeps the aspect ratio. **Enter** or **Finish** applies the placement in one undo entry. **Esc** or **Cancel** discards it. Clipboard paste and **Layers → Import From File** use the same placement controls.
- **Text** starts on the canvas when you click with the Text tool. Type directly and change font, size, formatting, alignment, color, or antialiasing while the draft is live. Drag the text box to move it. **Enter** finishes and **Shift+Enter** starts a new line. Editable text is placed on its own layer by default. To revise it later, select that layer and choose **Layers → Illustration layers → Edit Text Layer**. Turn off **Editable text** to paint text onto the current raster layer.
- **Shapes** remain editable after you release the mouse. Drag inside to move the draft, drag a corner to resize, or hold **Shift** for proportional resizing. Use the shape preset menu for polygons, arrow variations, callouts, stars, and symbols. Choose **Bézier curve** with the Line tool to expose two curve control points. Use **Enter** to finish or **Esc** to cancel.
- **Gradient** stays live after mouse-up. Drag either endpoint again or change the gradient mode or active colors. **Enter** renders the full-resolution result. The existing GPU viewport preview is reused during the edit.
- **Move Selected Pixels** and **Move Selection** also expose corner handles and use **Enter** to finish. Hold **Ctrl** when starting Move Selected Pixels to transform a copy. Move Selected Pixels has bicubic, bilinear, and nearest-neighbor resampling. **Arrow keys** nudge an active placement by one image pixel and **Ctrl+arrow** nudges it by ten. While typing text, the arrow keys move the caret.
- **Paintbrush** offers decimal brush size, hardness, spacing, patterned fills, stroke smoothing, antialiasing, blend mode including Overwrite, and smooth or pixel-snapped clipping at the selection boundary. **[** and **]** adjust brush size. Hold **Ctrl** for steps of five. Recolor uses the secondary color as the match target, the primary color as the replacement, and the tolerance setting to control the match.
- In the **Brushes** panel, try **G-Pen Nib** for tapered inking, **Square Cel Block** and **Flat Shadow Chisel** for hard-edged shading, **Soft Round Glaze** for building up transparent shading in several strokes, and **Layout Pencil** or **Broad Graphite Side** for underdrawing. **Dry Ink Rake** leaves parallel bristle marks. **Petal Stamp**, **Sparkle Stamp**, and **Ink Stipple** leave spaced marks you can spread out further with the Spacing control.

## Everyday editing

- On large canvases, brush edits recompose only the changed area for independent raster layers, including layers with blend modes. Clipping groups and live effects can still require a full composite. Undo history retains up to 60 entries and trims older entries when stored bitmaps exceed 1 GiB, keeping the current and previous states.

- When zoomed in, use **Shift+mouse wheel**, a tilt wheel, or a trackpad that sends horizontal scrolling to pan left and right. **Ctrl+mouse wheel** zooms.
- Choose **Bicubic**, **Bilinear**, or **Nearest neighbor** under **Image → Resize**, in the toolbar while placing an image, or with **Move Selected Pixels**. Bicubic is the default for image resize. Use Nearest neighbor to keep pixel-art edges sharp. **Canvas Size** changes the available space around the artwork without scaling it.

- With the optional Magick.NET development profile, open or import WebP, ICO, CUR, AVIF, HEIC/HEIF, JPEG XL, JPEG 2000, QOI, DDS, TGA, PSD/PSB, OpenEXR, HDR, Netpbm, PCX, XBM, and XPM. These are still-image imports. Layered and animated formats open as one raster image. **Save As** also exports WebP, ICO, AVIF, JPEG XL, QOI, TGA, JPEG 2000, and DDS. ICO export fits artwork inside 256 × 256 pixels.
- Text drafts and committed text use the same image-coordinate raster. Layer blend modes each have a distinct icon in Layer Properties and the Layers panel.

- Drag the dotted divider next to Tools, Brushes, or Layers and Colors to resize that sidebar. Double-click a divider to restore its default width, or focus it and use the arrow keys.

- Drag an image onto the editor to bring its window forward. While placing or transforming image pixels, drag a corner past its opposite corner to mirror across that axis. Crossing both axes mirrors both directions.
- **Effects → Color → Advanced Dithering** includes ordered patterns, clustered dots, seeded noise, and four error-diffusion methods. Choose a preset for a starting look or choose **Custom** to set the algorithm, palette, and levels yourself. Pattern effects use cell size and angle. Diffusion effects use the scan direction.

- **Ctrl+V** pastes a clipboard image for placement. Move or resize the image, then press **Enter** to place it or **Esc** to cancel. Clipboard PNG, bitmap, and copied image files are supported. Text fields retain their usual paste shortcut.
- **Shift-click** a filter or press **Shift+Enter** on the highlighted filter in **Adjustments** or **Effects** to apply its defaults and keep the menu open. Click normally to tune parameters. Effects that require choices outside the usual preview dialog still open their own dialog.
- Save and export dialogs start in your system Pictures folder. A normal save of an existing file uses its current path.
- **Studio → Timelapse → Export Timelapse…** exports the active document's recorded edits as an animated GIF. Adjust the frame rate in the export dialog. Recording starts automatically and can be paused with **Record edits**. It captures committed appearances, including undo and redo. It skips selection-only changes and repeated identical frames. OpenRaster saves retain the recording. Long recordings thin older frames to keep storage bounded. Exports end with a four-second summary showing the filename, canvas dimensions, layer count, and estimated editing time. Timing adds intervals up to two minutes between committed edits while recording. It is saved in OpenRaster files and cannot reconstruct earlier work. Turn off **Include project summary** to export only the artwork. Frames are up to 640 pixels on the longest edge.

## Workspace themes

GMPDT starts with the Black theme. Open **View → Theme…** to customize the window, panels, headers, canvas surround, borders, text, accent, and selection colors. Type a `#RRGGBB` value or click **Pick…**. Changes preview immediately. **Apply** keeps the theme for future launches and **Cancel** restores the previous theme. Choose **Reset to Black** and then **Apply** to restore the default.

The **Theme preset** dropdown previews seven dark palettes inspired by the seasonal color pairings of kasane no irome. Choose Sakura, Yanagi, Fuji, Yamabuki, Momiji, Yuki, or Kōbai, then adjust any individual color before applying or exporting.

Use **Export…** to save a theme as JSON and **Import…** to load it. A theme file can specify any subset of the nine colors. Omitted colors use the Black defaults. For example, this file gives the black workspace an orange accent.

```json
{
  "version": 1,
  "colors": {
    "accent": "#FFAA66"
  }
}
```

The color keys are `window`, `surface`, `raised`, `canvas`, `border`, `text`, `muted`, `accent`, and `selection`. The active theme is saved to `%LOCALAPPDATA%\PaintClone\theme.json`.

## Custom plugins

Drop a package folder containing `plugin.json` and its compiled DLL onto the canvas. Confirm the package once and it is copied, enabled, and listed under Effects. Packages with an already installed ID are left in place.

## Digital brush browser

Selecting Paintbrush opens the brush browser beside the canvas. Digital illustration presets include inking pens, storyboard pencils, cel shading, airbrushing, and highlight brushes. Each row previews a stroke rendered by the brush engine. Traditional presets are in **Other brushes**, and imported or edited presets appear in **Custom** for the current session. Select a preset to load its recommended size and hardness where available, then adjust those settings in the toolbar.

## MCP without desktop input

Start GMPDT with `--enable-mcp` and use the local bridge. The CLI command `GMPDT.Mcp.exe list` shows the available tools and their exact arguments. Start with `get_state`, `get_editor`, or `get_preview`. Use `list_brushes` before `select_brush`, then `paint_stroke` with image coordinates. Use `edit_image`, `edit_layers`, and `edit_selection` for common editing commands, `place_image` to insert pixels directly from a file, and `timelapse` to export a GIF. `detect_plugins` rescans the local plugin catalog. Enabling executable packages requires approval in the editor.

Pass `resampling` to `edit_image` with `action: "resize"`, or to `set_placement` while an imported image is pending. The choices are `Bicubic`, `Bilinear`, and `Nearest neighbor`.

Open **Effects → Manage Plugins…** to detect packages, enable or disable them immediately, and inspect errors. Use the [plugin SDK guide](PAINTCLONE-PLUGIN-SDK.md) and the `GMPDT.PluginStarter.zip` beside the executable to build filters and image generators. The starter includes two examples, a build script, and instructions for AI coding agents. Use `list_plugins`, `list_effects`, and `apply_effect` through MCP to test custom effects directly in the editor.

## Control the app without the mouse

You can use either the CLI or the MCP server. Both call the editor's own commands against the open document. Use them to verify edits and inspect results programmatically.

### Enable local control

In a running GMPDT window, select **Automation → Enable local MCP control**. To start with control enabled, launch from PowerShell in the folder containing the executables.

```powershell
Start-Process .\GMPDT.exe -ArgumentList '--enable-mcp'
```

Control is opt-in for each launch. It uses a Windows named pipe restricted to your Windows user. Enable it for trusted local clients. It has no HTTP listener or general command execution tool. Close editor dialogs before calling tools.

### CLI

Run these commands in the directory containing both executables. The bridge picks the single editor process running from that installation. If there are multiple instances, pass `--pid 1234` before `call`.

```powershell
.\GMPDT.Mcp.exe list
.\GMPDT.Mcp.exe call get_state
'{"width":900,"height":600,"name":"Scratch","transparent":true}' |
    .\GMPDT.Mcp.exe call new_image -
'{"shape":"Rectangle","x":60,"y":60,"width":280,"height":140,"fill":1,"color":"#215BE2","finish":false}' |
    .\GMPDT.Mcp.exe call draw_shape -
'{"x":80,"y":70,"width":300,"height":120}' |
    .\GMPDT.Mcp.exe call set_placement -
.\GMPDT.Mcp.exe call finish_edit
'{"x":100,"y":100,"merged":true}' | .\GMPDT.Mcp.exe call sample_pixel -
'{"maxSize":900}' | .\GMPDT.Mcp.exe call get_preview -
```

The CLI returns JSON with `ok` and either `value` or `error`. A tool error exits with a nonzero code. The dash reads JSON arguments from stdin. Preview results contain base64 PNG data. Verify graphics through **get_preview**, committed pixel values through **sample_pixel**, and tabs, layers, history, and pending state through **get_state**.

### MCP client configuration

Set the MCP server command to the absolute path of **GMPDT.Mcp.exe** beside **GMPDT.exe**, with no arguments for a single instance. The server communicates over stdio and has been verified with the MCP 2025-11-25 handshake. A typical client configuration looks like this.

```json
{
  "mcpServers": {
    "paintclone": {
      "command": "C:\\Tools\\GMPDT\\GMPDT.Mcp.exe",
      "args": []
    }
  }
}
```

The bridge supports discovery through `tools/list` and returns image content from `get_preview`. The preview and pixel tools read the **committed** document. Use `finish_edit` before inspecting final pixels. [MCP stdio transport specification](https://modelcontextprotocol.io/specification/2025-11-25/basic/transports)

| What to do | Tools |
| --- | --- |
| Inspect the editor | `get_state`, `get_preview`, `sample_pixel` |
| Work with image tabs | `new_image`, `open_image`, `select_tab`, `close_tab` |
| Work with layers | `add_layer`, `select_layer`, `set_layer` |
| Place or transform objects | `place_image`, `set_placement`, `select_rectangle`, `clear_selection`, `transform_selection`, `resize_canvas` |
| Draw | `draw_text`, `update_text`, `draw_shape`, `paint_stroke`, `draw_gradient` |
| Effects and results | `list_effects`, `apply_effect`, `finish_edit`, `cancel_edit`, `history`, `save_as` |

- Positions are image pixels. Layer and tab indices start at zero. Layer indices count from the bottom of the stack. Color accepts `#RRGGBB` or `#AARRGGBB`.
- `place_image` and `transform_selection` default to a pending edit. `draw_text` and `draw_shape` default to applying immediately. Pass `finish: false` to keep them editable.
- File tools take absolute local Windows paths. `save_as` writes layered OpenRaster (`.ora`) or PNG. PNG export from a multilayer document leaves the layered document available. Replacing a file requires `overwrite: true`. Closing a tab with unsaved work or a pending draft requires `discard: true`.
- Where an effect requires a special dialog or external input, it is omitted from the direct effect list. Call `list_effects` for each effect's ordered values and ranges.

## Paint.NET feature comparison

| Area | Added in this build | Remaining gaps |
| --- | --- | --- |
| Brush and blend | Soft edges, spacing, smoothing, fill patterns, Overwrite, selection quality, Recolor, Reflect and Glow blends | Windows Ink pressure and the full Recolor sampling and alpha-tolerance options. [Paintbrush](https://paint.net/doc/latest/Paintbrush.html) · [Recolor](https://paint.net/doc/latest/RecolorTool.html) · [Blend modes](https://paint.net/doc/latest/BlendModes.html) |
| On-canvas editing | Editable text, 29 documented presets plus Cross, Line, and Freeform Shape, Bézier controls, image placement, gradient endpoints, selection scaling | Rotation handles, custom XAML shapes, and DirectWrite rendering modes. [Text](https://paint.net/doc/latest/TextTool.html) · [Shapes](https://paint.net/doc/latest/ShapeTools.html) · [Move tools](https://paint.net/doc/latest/MoveTools.html) |
| Documents and formats | Individual tab closing and layered OpenRaster | Tab reordering, native PDN, newer codecs, plugin compatibility, and full ICC color management. [Paint.NET feature overview](https://paint.net/doc/latest/) |

## Build locally

Run these from the source directory.

```powershell
dotnet build .\PaintClone.csproj -c Release
dotnet build .\Mcp\PaintClone.Mcp.csproj -c Release
```

For default discovery, place the bridge's build output beside the editor executable. A separate build folder can connect to a known test instance using `--pid`.



## Palettes and brush libraries

Open **Palette** in the Colors panel. Click the palette name or choose **Choose palette…** to select the original Default palette, one of 20 built-in presets, or an imported palette. Imports are saved in the local palette library and remain available on later launches. Import a file to replace the current swatches, append a file, add the primary color, or edit and export a palette. Click a swatch for the primary color or right-click for the secondary color. Alpha is retained when the format carries it. Large palettes are paged. **Use as startup palette** saves the active palette as a local GMPDT preference.

| Palette formats | Import | Export |
| --- | --- | --- |
| Paint.NET TXT, GIMP GPL, JASC PAL, hex lists, CSS, JSON, CSV | Yes | Yes |
| Adobe ASE, ACO, ACT | Yes | Yes |
| RIFF PAL, Krita KPL, Procreate Swatches, SVG, TSV | Yes |  |
| PNG, GIF, BMP | Embedded color tables or sampled swatches |  |

Paint.NET TXT uses AARRGGBB. CSS, hex lists, and JSON hex strings use RRGGBB or RRGGBBAA. Use JSON to keep names and alpha together. GPL, JASC, ASE, and ACO exports convert swatches to RGB and omit alpha. ACT supports up to 256 colors and one fully transparent entry. Imported Lab and CMYK values are converted to display RGB. Custom profiles and proprietary spot-color data are outside this swatch workflow. [Adobe color formats](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/) · [GIMP palette readers](https://github.com/GNOME/gimp/blob/master/app/core/gimppalette-load.c)

On the **Paintbrush** toolbar, **Brush presets** includes seven presets and can open a searchable local folder. Import a PNG, BMP, or GIF to use its alpha as a brush tip. Opaque tips use inverse luminance, with black marking full coverage. GMPDT JSON presets include tip data and dynamics. Configure grain, scattering, rotation, angle jitter, texture scale, start taper, stabilization, dual color, and mixing with existing pixels. The watercolor, bristle, marker, graphite, and crayon presets approximate their namesake media in a raster brush engine.

## Illustration tools

- **Layers → Illustration layers** includes clipping, alpha lock, folders, editable adjustment layers, editable effects on a single layer, editable text and vector layers, transparent PNG export, and screentones. Clip a layer to keep its pixels within the first unclipped layer below it. Adjustment layers affect the stack below them. An editable layer effect applies to its own layer. Current folders group adjacent layers and can be moved, toggled, and offset together. Layers added inside a folder inherit its grouping.
- **Text** has outline, character spacing, line spacing, and vertical layout. **Vector layer** on the Shape toolbar saves geometry for re-editing through **Edit Vector Layer**. Text, vector, clipping, and effects are preserved in GMPDT's OpenRaster metadata. Other OpenRaster readers can use the raster layers and merged preview. Painting directly on an editable text or vector layer converts it to raster. Save a copy if you need to retain the editable data while making raster edits.
- **Mesh Warp** and **Perspective Warp** are under **Layers**. Move the grid or corner handles, then press **Enter** to apply or **Esc** to cancel. They transform the entire active layer.
- **Smudge Brush**, **Blur Brush**, **Liquify Push**, **Lasso Fill**, **Lasso Eraser**, **Eraser Bucket**, and **Selection Brush** are available in the Tools panel. Right-click with the Selection Brush to subtract. In **Edit → Illustration selection**, choose color range, expand or contract the current selection, or fill or erase enclosed transparent regions. **Pick Layer** chooses the top visible layer containing the clicked pixel.
- **View** contains the separate reference window and drawing rulers. Rulers offer straight, circular, elliptical, radial, mirror, kaleidoscope, array, and perspective-array brush behavior. Set the anchor on the canvas for the radial and repeating modes.
- **Effects** includes 44 new entries, including three-stop Gradient Map, Color Balance, color-key background removal, stroke and glow effects, comic lines and grids, chromatic aberration, bloom, hexagonal pixelation, and lens effects. Alpha-keyed background removal works by matching a color. The new anime and manga effects are conventional image filters.
- **Studio** includes the animation timeline, comic-page templates, export of open tabs as numbered pages, manuscript guides, paper preview, a local artwork browser, QR placement, and CMYK TIFF export. Timeline frames are captured from the canvas, can be reordered and timed, and export as an animated GIF. The timeline is session-based. CMYK TIFF export uses generic conversion and composites transparency over white. [GIF89a specification](https://www.w3.org/Graphics/GIF/spec-gif89a.txt) · [QRCoder](https://github.com/Shane32/QRCoder)

### New MCP and CLI commands

Use `GMPDT.Mcp.exe list` to see the argument schemas. The bridge exposes 53 tools. Enable local automation before sending calls, as described above.

| Task | Tools |
| --- | --- |
| Choose and inspect palettes | `list_palettes`, `select_palette`, `get_palette` |
| Import and use swatches | `load_palette`, `use_swatch`, `save_palette` |
| Change the brush | `load_brush`, `select_brush`, then `paint_stroke` |
| Edit nondestructively | `set_adjustment`, `set_layer_effect`, `edit_text_layer`, `edit_vector_layer` |
| Transform or export | `warp_layer`, `resize_selection`, `place_qr`, `export_layer_png`, `export_cmyk` |

`set_layer` accepts `alphaLock` and `clipped`. Use `editableLayer: true` with `draw_text` or `draw_shape` to create an editable layer. Effects take the ordered values shown by `list_effects`; color parameters accept hex strings. For example, stage an editable three-stop gradient map on the active layer.

```powershell
'{"effect":"Gradient Map","values":["#121326","#BE5676","#FEE8A7",50,100]}' |
    .\GMPDT.Mcp.exe call set_layer_effect -
```

### Remaining scope from the illustration list

The local tools cover the core workflows above. Nested folders, freehand vector strokes and node editing, tablet pressure curves, 3D layers, smart recognition of freehand shapes, AI subject extraction, persistent multi-page manuscript and timeline packages, proprietary brush sharing, cloud sync and publishing, community services, and mobile or macOS ports remain open. GPU acceleration continues to cover the existing supported effects and gradient paths. The new features use CPU rendering where their implementations call for it.

## Denpa effects

Open **Effects → Denpa** for 28 deterministic effects spanning psychological transformations, optics and photography, fine art, computational reconstruction, and growth simulation. Use live preview, selection clipping, Cancel, and Undo as usual. Expensive effects simulate on smaller fields before mapping the result back to the layer.

Add a blank raster layer with **Alpha Lock** off to generate artwork on transparency. Ornamental Assimilation, Capillary Ink Simulation, Textual Reconstruction, Differential Growth, Wave Interference, Phototropic Growth, Stress Fracture, Lichtenberg Growth, and Physarum Simulation generate their own patterns. Use **Seed** to change the result.

**Glyph Mosaic** reconstructs a picture with tone-matched glyphs. **Transparent ink** leaves the gaps clear. Choose **Procedural terminal** to generate a glyph field on a blank layer. Textual Reconstruction uses longer fragments and follows the direction of image contours when present.

**Wired Skyline** draws original, seeded scenes with sagging cable runs, receding poles, crossarms, insulators, and transformers. The default **Wires over image** also works on a blank layer. Choose **Full sky scene** for the preset sky palette, **Bright areas only** to mask dark foreground silhouettes, or **Wires only (transparent)** to isolate the poles and cables.

Ontological Erasure uses your selection as its reconstruction target and falls back to subject estimation when the canvas has no selection. For Shadow Autonomy on an empty layer, make a selection in the shape that should cast the shadow. Its projection can extend beyond the selection.

Large Denpa resizes use a Direct3D 11 shader when hardware acceleration is available. The CPU fallback preserves the same premultiplied-alpha sampling, and the iterative simulations still run on the CPU. See the [reference Denpa effect tables](REFERENCE.md#denpa-effects) for all 28 implementations.

## Still-image glitch effects

Open **Effects → Glitch**. The collection has 52 effects grouped by compression, pixel data, signal, warps, feedback, analog, experimental, and effect stacks. They use the normal live preview, selection clipping, Undo, and MCP effect commands. A seed gives repeatable results across renders with the same input and parameters. The dice button beside a seed picks a new variation. Mode choices are zero-based in MCP, and `list_effects` returns them in order.

| Menu | Effects |
| --- | --- |
| Analog | VHS Tracking Failure, Signal Ghosting, Circuit Bending, Sync Collapse |
| Experimental | Identity Fragmentation, Luminance Collapse, Corrupted Dithering, Entropy Displacement, Cellular Automata |
| Compression | Datamosh Motion Vectors, Macroblock Desync, JPEG DCT Damage, JPEG DC Predictor Fault, JPEG Recompression, Chroma Subsample Damage, Packet Loss and Scanline Tear, Adaptive Block Corruption |
| Pixel Data | Pixel Sort, Bit Plane Corruption, Byte Stream Databend, Spatial Permutation, Overflow Color Wrap, Wavelet Band Damage, Hilbert Remap, Palette Index Damage, Stride Corruption, FFT Corruption, Hilbert Curve Sorting |
| Signal | Channel Field Warp, Channel Cross-Contamination, Moiré Interference, Scanline Phase Modulation, Rotated Bayer Dither, CRT Signal Damage |
| Warps | Self Displacement, Gradient Pixel Flow, Quantization Contour Explosion, Voronoi Fracture, Modular Coordinate Folding, Luminance Coordinate Folding, Edge Map Hallucination, Distance Field Distortion, Fractal Displacement |
| Feedback | Recursive Image Feedback, Luma-Keyed Feedback, Spectral Echo, Stateful Databend, Palette Feedback, Reaction-Diffusion |
| Stacks | JPEG Mosh Sort, Content-Aware Destruction, Seeded Corruption |

**JPEG DCT Damage** transforms 8×8 blocks, quantizes luma and chroma separately, then changes the selected coefficient bands before reconstruction. **JPEG DC Predictor Fault** accumulates block-level DC errors until the next simulated restart. **JPEG Recompression** uses the Windows JPEG encoder in memory and puts the original alpha channel back. **Datamosh Motion Vectors** creates a motion field from one still image and can steer it along edges. The datamosh effects operate on image pixels and simulate motion and block prediction artifacts. **Reaction-Diffusion** runs a bounded Gray–Scott simulation, seeded from image luminance. [ITU-T T.81 JPEG specification](https://www.w3.org/Graphics/JPEG/itu-t81.pdf) · [Pearson, Complex Patterns in a Simple System](https://arxiv.org/abs/patt-sol/9304003)

```powershell
'{"effect":"JPEG DCT Damage","values":[28,12,4,42,64]}' |
    .\GMPDT.Mcp.exe call apply_effect -
'{"effect":"Datamosh Motion Vectors","values":[16,55,0,55,3,85,42]}' |
    .\GMPDT.Mcp.exe call set_layer_effect -
```
