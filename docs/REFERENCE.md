# GMPDT

**GMPDT — Graphical Manipulation, Paint and Drawing tool — is a Windows raster editor for layered illustration, procedural effects, glitch art, animation, and local script automation.**

GMPDT combines a tabbed painting workspace with illustration-oriented tools, a large built-in effect catalog with a 28-entry Denpa suite, editable layer effects, OpenRaster project storage, a 52-entry glitch suite, and an opt-in MCP bridge that lets local clients inspect and edit the running application without simulating mouse input.

The product is named **GMPDT**, while the internal root namespace and local preference folder retain the older **PaintClone** name. This is why the executable is `GMPDT.exe`, the bridge is `GMPDT.Mcp.exe`, and preferences appear under `%LOCALAPPDATA%\PaintClone`.

- **Repository:** https://github.com/lowonopsec/GMPDT-Open
- **Releases:** https://github.com/lowonopsec/GMPDT-Open/releases
- **Platform:** Windows x64
- **Runtime:** .NET 10, Windows Forms
- **Rendering:** 32-bit ARGB CPU pipelines with optional Direct3D 11 acceleration for supported blur and gradient paths
- **Automation:** Local, current-user-only named pipe; stdio MCP bridge and PowerShell-friendly CLI
- **Extensibility:** C# plugin SDK v1

---

## Table of contents

- [Highlights](#highlights)
- [Requirements](#requirements)
- [Install and run](#install-and-run)
- [Build from source](#build-from-source)
- [Workspace overview](#workspace-overview)
- [Documents, history, and image operations](#documents-history-and-image-operations)
- [Selection and transform workflows](#selection-and-transform-workflows)
- [Painting and drawing](#painting-and-drawing)
- [Text and shapes](#text-and-shapes)
- [Layers and illustration workflows](#layers-and-illustration-workflows)
- [Color, palettes, and themes](#color-palettes-and-themes)
- [Effects and rendering](#effects-and-rendering)
- [Still-image glitch suite](#still-image-glitch-suite)
- [Advanced dithering](#advanced-dithering)
- [Studio, timelapse, and animation](#studio-timelapse-and-animation)
- [File formats and persistence](#file-formats-and-persistence)
- [MCP and CLI automation](#mcp-and-cli-automation)
- [Plugin SDK v1](#plugin-sdk-v1)
- [Project architecture](#project-architecture)
- [Command-line reference](#command-line-reference)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Known limitations](#known-limitations)
- [Troubleshooting](#troubleshooting)
- [Frequently asked questions](#frequently-asked-questions)
- [Additional documentation](#additional-documentation)

---

## Highlights

- **Layered raster editing:** 32-bpp ARGB layers, 27 blend modes, opacity, visibility, clipping, alpha lock, folders, adjustment layers, and editable layer effects.
- **Illustration tools:** Editable text, 32 shape presets, Bézier controls, mesh and perspective warp, screentones, clone stamp, smudge, blur, liquify, lasso fill/erase, and selection brushing.
- **Brush engine:** 19 built-in digital and traditional-media presets, custom image tips, grain, scatter, rotation, taper, stabilization, dual-color mixing, wet mix, patterned fills, and selection-aware clipping.
- **Large effect catalog:** 209 entries in the main Effects catalog, plus seven adjustment entries. The catalog includes object, blur, photo, distortion, noise, stylization, render, artistic, comic, pixelation, glitch, dithering, and Denpa tools.
- **Signature Denpa suite:** 28 deterministic effects under **Effects → Denpa**, covering psychological transformations, optics and photography, fine art, computational reconstruction, and growth simulation.
- **Dedicated glitch suite:** 52 entries covering compression damage, pixel-data manipulation, signal interference, coordinate warps, recursive feedback, analog faults, and combined effect stacks.
- **Animation workflows:** Automatic edit timelapse recording, a manual animation timeline, animated GIF export, comic-page templates, manuscript guides, and numbered-page export.
- **Color tooling:** HSL color wheel, alpha-aware palettes, 20 curated built-in presets, a persistent imported-palette library, broad palette import/export support, startup palettes, and a nine-role theme system with JSON import/export.
- **OpenRaster projects:** Layered `.ora` saving with GMPDT-specific metadata for editable text, vectors, effects, adjustments, blend extensions, and timelapse state.
- **Local automation:** 53 MCP tools for documents, layers, selections, drawing, effects, palettes, brushes, studio operations, export, and inspection.
- **Plugin SDK:** Framework-dependent .NET 8 plugins with filters, generators, live layer effects, cancellation, deterministic rendering, and MCP discovery.

---

## Requirements

### Running GMPDT

- Windows x64
- Windows x64 .NET 10 Desktop Runtime 10.0.15 or later
- A Direct3D 11 feature-level 11.0 GPU for accelerated blur and gradient paths; CPU fallback is used when acceleration is unavailable or unsuitable

### Building GMPDT

- Windows x64
- .NET 10 SDK
- PowerShell for the packaged helper scripts

### Optional automation clients

- An MCP client that supports stdio servers
- Or PowerShell for direct `GMPDT.Mcp.exe` CLI use

GMPDT does not require an account, cloud service, HTTP listener, or external API for normal editing.

---

## Install and run

### Release package

Download a Windows x64 artifact from the [releases page](https://github.com/lowonopsec/GMPDT-Open/releases).

- Use **`GMPDT.exe`** for the single-file editor. Both downloads require the Windows x64 .NET 10 Desktop Runtime.
- Use **`GMPDT-win-x64.zip`** for the complete editor package, including the MCP bridge, guides, and plugin starter kit.

Keep the package files together so the MCP bridge, guides, and plugin starter remain available. The bridge discovers the editor by looking for a GMPDT or PaintClone process launched from the same installation folder.

### Development build

From the source directory:

```powershell
dotnet build .\PaintClone.csproj -c Release
dotnet build .\Mcp\PaintClone.Mcp.csproj -c Release
```

The editor is written to:

```text
bin\Release\net10.0-windows\GMPDT.exe
```

The bridge is written to:

```text
Mcp\bin\Release\net10.0\GMPDT.Mcp.exe
```

Copy the bridge output beside the editor for default same-folder discovery:

```powershell
Copy-Item .\Mcp\bin\Release\net10.0\* .\bin\Release\net10.0-windows\ -Force
```

Launch the editor:

```powershell
.\bin\Release\net10.0-windows\GMPDT.exe
```

To launch with local automation enabled:

```powershell
.\bin\Release\net10.0-windows\GMPDT.exe --enable-mcp
```

---

## Build from source

```powershell
git clone https://github.com/lowonopsec/GMPDT-Open.git
cd GMPDT-Open

dotnet build .\PaintClone.csproj -c Release
dotnet build .\Mcp\PaintClone.Mcp.csproj -c Release
```

The repository contains separate projects rather than a single solution:

| Project | Output | Purpose |
| --- | --- | --- |
| `PaintClone.csproj` | `bin/Debug/net10.0-windows` or `bin/Release/net10.0-windows` | Windows Forms editor |
| `Mcp/PaintClone.Mcp.csproj` | `Mcp/bin/Debug/net10.0` or `Mcp/bin/Release/net10.0` | Stdio MCP/CLI bridge |
| `PluginSdk/PaintClone.PluginSdk.csproj` | Plugin SDK assembly | Public plugin API |
| `PluginStarter/PaintClone.Example.csproj` | Starter plugin package | Example filter and generator |

The editor project:

- Targets `net10.0-windows`
- Uses Windows Forms
- Enables unsafe code
- References QRCoder 1.7.0
- References Vortice.Direct3D11 and Vortice.D3DCompiler 2.4.2
- Embeds the application icon and HLSL compute-shader resource
- Excludes MCP, SDK, and starter sources from its own compilation

---

## Workspace overview

GMPDT opens to an 800×600 document when no image path is supplied. The main window is a tabbed multi-document workspace with:

- A **tool sidebar**
- A **contextual options bar** for the active tool
- A **brush browser** when Paintbrush is active
- A **layers/history/colors sidebar**
- Resizable dividers between workspace panels
- Canvas zoom, pan, pixel grid, and fit controls
- A status area for tool hints and editor state
- Per-tab zoom and offset state
- Composite thumbnails on document tabs

Press **F6** to hide or show the workspace side panels. Drag the dotted dividers next to Tools, Brushes, or Layers and Colors to resize them. Double-click a divider to restore its default width.

### Menus

The main menu bar contains:

- **File**
- **Edit**
- **View**
- **Image**
- **Layers**
- **Adjustments**
- **Effects**
- **Studio**
- **Automation**
- **Help**

Plugin packages add their own categories beneath **Effects**.

---

Open **Help → Find Command** or press **Ctrl+Shift+P** in the editor to search menu commands, including effects. Use the command name, its menu, or both (for example, `layers duplicate`). Use **↑/↓** to choose, **Enter** to run, or **Esc** to cancel. The shortcut can be changed in Settings.

## Documents, history, and image operations

### Documents

Each document owns:

- Full-canvas 32-bpp ARGB layer bitmaps
- A per-pixel byte selection mask
- An active-layer index
- File and export metadata
- A cached composite
- Undo/redo snapshots

New images can use a white or transparent background. Dimensions range from 1×1 to 20,000×20,000 pixels, subject to available memory.

### Image commands

The Image menu and automation API support:

- Crop to selection
- Aspect-constrained image resize
- Canvas resize with nine placement anchors
- Horizontal and vertical flips
- 90°, 180°, and 270° rotation
- Flatten

Image resize resamples every layer. Canvas resize repositions existing pixels rather than resampling the artwork. Image transforms clear the active selection.

### History

History is snapshot-based and capped at **60 states**. Snapshots share frozen layer bitmaps; undo and redo restore cloned working bitmaps.

Selection-only changes reuse the current pixel revision and do not create timelapse frames. This keeps selection work from polluting both the undo stack and recorded animation history.

---

## Selection and transform workflows

### Selection modes

GMPDT supports five selection combination modes:

- Replace
- Add
- Subtract
- Intersect
- Xor

Selection tools include rectangle, ellipse, lasso, magic wand, color range, selection brush, and enclosed transparent-region operations.

### Pending canvas edits

Image placement, text drafts, shape drafts, gradients, and selection transforms use a pending-edit model:

- **Enter** finishes the edit
- **Esc** cancels it
- Drag inside a placement to move it
- Drag a corner to resize it
- Hold **Shift** for proportional resizing
- Drag a corner past its opposite corner to mirror across that axis
- Use arrow keys to nudge by one image pixel
- Use **Ctrl+arrow** to nudge by ten image pixels

Finishing a placement creates one undo entry.

### Move Selected Pixels vs. Move Selection

- **Move Selected Pixels** lifts the masked pixels into a floating bitmap, transforms them, and recomposites them into the active layer.
- **Move Selection** moves only the selection boundary.

Pixel transforms support:

- Bicubic resampling
- Bilinear resampling
- Nearest-neighbor resampling
- Copy-on-transform with **Ctrl**

### Warp

Two layer-wide warp modes are available under **Layers**:

- **Mesh Warp:** a fixed 3×3 knot grid
- **Perspective Warp:** four projective corner controls

Both operate on the entire active layer and replace it when committed.

---

## Painting and drawing

### Tools

The tool registry includes:

- Rectangle and ellipse selection
- Lasso and magic wand
- Move Selected Pixels and Move Selection
- Zoom and pan
- Bucket fill
- Gradient
- Paintbrush
- Eraser
- Recolor
- Pencil
- Color picker and layer picker
- Smudge Brush
- Blur Brush
- Liquify Push
- Lasso Fill and Lasso Eraser
- Eraser Bucket
- Selection Brush
- Clone Stamp
- Text
- Ruler anchor
- 32 shape tools

### Brush presets

GMPDT includes **19 built-in brush presets**:

1. Round
2. Fine Inker
3. Bold Manga Pen
4. Felt Liner
5. Monoline Pen
6. Rough Storyboard
7. Cel Fill
8. Cel Shadow Edge
9. Soft Airbrush
10. Blush Shader
11. Hair Highlight
12. Rim Light
13. Screentone Dust
14. Watercolor
15. Oil bristle
16. Alcohol marker
17. Graphite
18. Crayon
19. Spray

The brush browser groups presets into:

- **Digital illustration**
- **Other brushes**
- **Custom**

Imported and edited presets appear in Custom for the current session. Each browser row renders a sample stroke with the actual brush engine.

### Brush dynamics

Brush controls include:

- Decimal brush size
- Hardness
- Spacing
- Patterned fills
- Stroke smoothing
- Antialiasing
- Blend mode, including Overwrite
- Smooth or pixel-snapped selection clipping
- Grain
- Scatter
- Rotation and rotation jitter
- Stroke-following rotation
- Texture scale
- Wet mix
- Start taper
- Stabilization
- Dual-color mixing

Use **[** and **]** to adjust brush size. Hold **Ctrl** for steps of five.

### Custom brush tips

Import PNG, BMP, or GIF images as brush tips. GMPDT uses:

- The image alpha channel when transparency is present
- Inverse luminance for opaque images, where black represents full coverage

GMPDT JSON brush presets can include tip data and dynamics. Brush files are limited to 2 MB, and tips are limited to 256×256 pixels.

### Recolor and fill behavior

- **Recolor** uses the secondary color as the match target, the primary color as the replacement, and a tolerance control.
- **Bucket fill** supports tolerance and contiguous or global matching.
- **Color-range selection** can optionally compare alpha.
- **Lasso Fill** and **Lasso Eraser** operate inside a drawn lasso.
- **Enclosed transparent-region fill/erase** targets transparent areas bounded by existing pixels.
- **Selection Brush** adds to the selection; right-click subtracts.

### Drawing rulers

The ruler system supports:

- Straight
- Circular
- Elliptical
- Radial
- Mirror
- Kaleidoscope
- Array
- Perspective Array

Controls include angle, copies, spacing, ellipse ratio, canvas anchor, visible guides, and a clear command. Radial and repeating modes use an anchor placed on the canvas.

### Gradients

Gradient modes are:

- Linear
- Reflected
- Diamond
- Radial

Gradients remain live after mouse-up. Drag either endpoint, change the mode, or change the active colors before committing. Hold **Shift** to snap the angle. Right-button dragging reverses the colors. **Enter** renders the full-resolution result; **Esc** cancels.

The existing GPU viewport preview is reused while editing.

---

## Text and shapes

### Editable text

Click with the Text tool to start typing directly on the canvas. The draft remains live while you adjust:

- Font
- Size
- Style
- Alignment
- Primary and secondary colors
- Antialiasing
- Outline
- Character spacing
- Line spacing
- Vertical layout

Drag the text box to move it. **Enter** finishes the text; **Shift+Enter** inserts a new line.

Editable text is placed on its own layer by default. To revise it later, select the layer and choose **Layers → Illustration layers → Edit Text Layer**. Turn off **Editable text** to paint text directly onto the current raster layer.

Painting directly onto an editable text layer converts it to raster. Save a copy first if you need to retain the editable text data.

### Shapes

To clean up a hand-drawn shape, choose **Freeform Shape** in the shape preset picker and turn on **Draw and hold**. Sketch a roughly straight line or closed, axis-aligned ellipse with the mouse or stylus, then hold still for about half a second without lifting. Recognized strokes snap to a regular shape. Release, then drag its endpoints or corner handles to refine it. Press **Enter** to finish or **Esc** to cancel. Turn on **Vector layer** before sketching to keep the result editable after finishing. Unrecognized strokes and strokes released before the hold ends use the normal freeform behavior.

GMPDT includes **32 named shape presets**, covering:

- Lines and Bézier curves
- Freeform polygons
- Rectangles, ellipses, triangles, and other basic geometry
- Stars
- Arrow variations
- Callouts
- Lightning
- Check and cross marks
- Gear
- Heart
- Additional symbols

Shapes support:

- Outline and fill modes
- Dash styles
- Antialiasing
- Constrained drawing with **Shift**
- Post-mouse-up movement and resizing
- Optional editable vector-layer metadata

Choose **Bézier curve** with the Line tool to expose two curve control points. **Enter** finishes the shape; **Esc** cancels it.

Shapes use fixed presets rather than an arbitrary vector-path editor.

---

## Layers and illustration workflows

### Layer model

Layers support:

- Visibility
- Opacity
- 27 blend modes
- Clipping
- Alpha lock
- Live adjustments
- Editable layer effects
- Text and vector metadata
- Flat folder grouping

The 27 blend modes are:

```text
Normal, Multiply, Additive, ColorBurn, ColorDodge, Overlay,
Difference, Negation, Lighten, Darken, Screen, Xor, Reflect,
Glow, LinearBurn, DarkerColor, LighterColor, SoftLight,
VividLight, LinearLight, PinLight, HardMix, Divide, Hue,
Saturation, Color, Luminosity
```

### Clipping

A clipped layer keeps its pixels within the first unclipped layer below it. Consecutive clipped layers are composited as an isolated group over their base layer.

### Alpha lock

Alpha lock prevents painting and effect operations from changing the existing alpha silhouette. Effect commits restore the original alpha when alpha lock is active.

### Adjustment layers

Adjustment layers affect the layer stack below them. They select from effects that are safe to run live during compositing.

Raster tools reject direct painting onto adjustment layers. To turn an adjustment into ordinary pixels, merge it downward or use the appropriate rasterization workflow.

### Editable layer effects

An editable layer effect applies to its own layer before final blending. Compatible built-in and plugin effects can remain non-destructive.

Missing or failing plugin effects are bypassed during rendering, while their settings remain stored in OpenRaster so a compatible plugin can restore the appearance later.

### Folders

Folders are flat metadata groups. The folder command groups the active layer with the layer below it and supports:

- Visibility toggling
- Group movement
- Pixel offsets
- Ungrouping

Nested folder hierarchies are not implemented.

### Illustration Layers menu

The **Layers → Illustration layers** menu includes:

- Create and edit adjustment layers
- Edit text layers
- Edit vector layers
- Editable layer effects
- Clipping and alpha-lock toggles
- Folder operations
- Rasterization workflows
- Layer PNG export
- Screentone creation
- Pick Layer

**Pick Layer** chooses the top visible layer containing the clicked pixel.

### Screentones

Screentone generation creates a staggered dot-pattern layer and respects the current selection.

### Reference window

**View → Open Reference Image** opens a separate always-on-top reference window for visual comparison while painting.

### Layer export

Active-layer and all-layer PNG exports save the raw layer bitmap rather than a composited stack. Active-layer export rejects adjustment layers; all-layer export skips them. Layer opacity, visibility, blend mode, clipping, adjustments, and live effects are not applied to those exported layer PNGs. Transparent pixels retain their alpha.

---

## Color, palettes, and themes

### Color panel

The Colors panel provides:

- HSL color wheel
- Primary and secondary colors
- Color swapping
- RGB hex entry
- Alpha control
- A paged swatch palette

Click a swatch for the primary color. Right-click a swatch for the secondary color.

### Palette workflows

License details and source revisions are in [provenance and licensing](LICENSING.md).

Click the palette name in the Colors panel, or open **Palette → Choose palette…**, to select the original Default palette, a professional preset, a full-size palette, or an imported palette.

Palette actions include:

- Choose the default, professional, full-size, or imported palette
- Import a file to replace the current palette
- Append a file
- Add the primary color
- Edit and rename swatches
- Remove swatches
- Export the palette
- Restore defaults
- Use the active palette as the startup palette

Large palettes are paged. Palette files are limited to 8 MB and 4,096 colors.

### Built-in professional palettes

GMPDT includes 20 built-in palettes, including 15 original designs and five MIT-licensed themes. Each preset exposes its credit, source, and description in the chooser tooltip.

| Palette | Aesthetic or professional use | Credit / source |
| --- | --- | --- |
| Iron Oxide | Dark earths, rusty reds, and soft highlights | GMPDT |
| Quarry | Cool gray stone with mineral accents | GMPDT |
| Inkwash | Blue-gray ink fading into pale paper | GMPDT |
| Saffron Glass | Honeyed gold against blue-green glass | GMPDT |
| Heliotrope | Layered plum, lilac, and cream | GMPDT |
| Brass Instrument | Warm metal and subdued blue shadows | GMPDT |
| Arid Dawn | Dry landscape colors with a cool morning sky | GMPDT |
| Candy Paper | Bright paper-cutout colors with a deep shadow | GMPDT |
| Slate and Mist | Obscured horizon colors in mineral blues | GMPDT |
| Peach and Plum | Warm portrait midtones and purple shadows | GMPDT |
| Garden Nocturne | Muted foliage with amber lamplight | GMPDT |
| Phosphor Grid | Cool blacks and bright terminal greens | GMPDT |
| Storm Fable | Painted clouds, pale sky, and forest shadows | GMPDT |
| Furnace Night | Hot orange against navy and cool steel | GMPDT |
| Forest Signal | Deep woodland greens with warm red and lemon accents | GMPDT |
| Solarized | Scientific low-contrast terminal and UI system | [Ethan Schoonover](https://ethanschoonover.com/solarized/) |
| Gruvbox Dark | Warm retro groove palette | [Morhetz](https://github.com/morhetz/gruvbox) |
| Nord | Arctic-inspired theme system | [Nord Theme](https://www.nordtheme.com/) |
| Catppuccin Mocha | Soothing pastel accents over mocha surfaces | [Catppuccin](https://catppuccin.com/palette/) |
| Dracula | High-contrast dark theme accents | [Dracula Theme](https://draculatheme.com/contribute) |

### Full-size palettes

Choose **Full-size palettes** for presets that fill all 48 slots (12 columns by 4 rows) without paging. Each palette has eight six-color ramps ordered dark to light: **Print Room**, **Portrait Studio**, **Terrain Atlas**, **Soft Focus**, **Night Signal**, and **Open Color Studio**. Open Color Studio selects swatches from the MIT-licensed [Open Color project](https://github.com/yeun/open-color/blob/3a716ee1f5ff5456db33cb8a6e964afdca1e7bc3/open-color.json); the other five were designed for GMPDT.

### Imported palette library

Imports are saved in the local GMPDT palette library and appear under **Imported palettes** on later launches. Identical name-and-color imports are deduplicated; different palettes with the same name receive a numeric suffix. The active imported palette ID is preserved by `get_palette`/`list_palettes` automation.

The imported library is stored at:

```text
%LOCALAPPDATA%\PaintClone\Palettes
```

### Palette formats

| Format | Import | Export |
| --- | --- | --- |
| Paint.NET TXT | Yes | Yes |
| GIMP GPL | Yes | Yes |
| JASC PAL | Yes | Yes |
| Hex lists | Yes | Yes |
| CSS | Yes | Yes |
| JSON | Yes | Yes |
| CSV / TSV | Yes | CSV |
| Adobe ASE | Yes | Yes |
| Adobe ACO | Yes | Yes |
| Adobe ACT | Yes | Yes |
| RIFF PAL | Yes | No |
| Krita KPL | Yes | No |
| Procreate Swatches | Yes | No |
| SVG | Yes | No |
| PNG, GIF, BMP | Embedded tables or sampled swatches | No |

Format notes:

- Paint.NET TXT uses `AARRGGBB`.
- CSS, hex lists, and JSON hex strings use `RRGGBB` or `RRGGBBAA`.
- JSON preserves names and alpha.
- GPL, JASC, ASE, and ACO exports convert swatches to RGB and omit alpha.
- ACT supports up to 256 colors and one fully transparent entry.
- Imported Lab and CMYK values are converted to display RGB.
- Custom ICC profiles and proprietary spot-color data are outside the swatch workflow.

The startup palette is stored at:

```text
%LOCALAPPDATA%\PaintClone\startup-palette.json
```

### Themes

GMPDT starts with the **Black** theme. Under **Settings → User Interface**, select a **Theme preset** and click **Apply Theme**. Choose **Customize / Import / Export Theme…** to change individual colors:

- Window and menus
- Panels and toolbars
- Headers and hover surfaces
- Canvas surround
- Borders
- Primary text
- Secondary text
- Accent
- Selection

Changes preview immediately. **Apply** saves the theme; **Cancel** restores the previous theme. **Reset to Black** followed by **Apply** restores the defaults.

Themes can be exported and imported as version-1 JSON. A file may specify any subset of the nine color roles; omitted roles use the Black defaults.

```json
{
  "version": 1,
  "colors": {
    "accent": "#FFAA66"
  }
}
```

Valid color keys are:

```text
window, surface, raised, canvas, border, text, muted, accent, selection
```

The active theme is stored at:

```text
%LOCALAPPDATA%\PaintClone\theme.json
```

Theme files are limited to 64 KB. On supported Windows versions, GMPDT also applies DWM dark-titlebar and caption colors.

---

## Effects and rendering

### Catalog size

The main Effects catalog contains **209 entries**:

| Module | Entries | Category breakdown |
| --- | ---: | --- |
| Core | 56 | Object 6, Blurs 9, Photo 7, Distort 10, Noise 4, Stylize 6, Render 6, Artistic 8 |
| Extended | 30 | Artistic 3, Blurs 4, Distort 7, Object 4, Photo 11, Uncategorized 1 |
| Studio | 44 | Color 9, Object 11, Artistic 10, Pixelation 4, Distort 3, Comic 4, Render 3 |
| Glitch | 39 | Compression 8, Pixel Data 8, Signal 6, Warps 8, Feedback 6, Stacks 3 |
| Experimental Glitch | 13 | Analog 4, Experimental 5, Pixel Data 3, Warps 1 |
| Advanced Dithering | 1 | Color |
| Denpa | 28 | Psychological 5, Optics & Photography 5, Fine Art 4, Computational 6, Growth & Simulation 6, procedural skyline 1 |

These are catalog entries, not 209 independent algorithms. Several entries share kernels or expose different parameter combinations.

Four Extended entries are special actions rather than pixel kernels:

- Apply Mask
- Paste Alpha
- Meme Maker
- Random Effect

That leaves 205 main-catalog entries with render delegates. The Adjustments menu adds seven more runnable entries:

- Black and White
- Sepia
- Invert Colors
- Brightness / Contrast
- Hue / Saturation
- Levels
- Posterize

### Core effects

Core effects cover:

- **Object:** Drop Shadow, Inner Shadow, Outer Outline, Feather Edges, Alpha to Grayscale, Grayscale to Alpha
- **Blurs:** Gaussian, Box, Surface, Zoom, Motion, Radial, and related blur tools
- **Photo:** Sharpen, Vignette, Curves, Technicolor, and tonal controls
- **Distort:** Pixelate and coordinate displacement
- **Noise:** Seeded Gaussian noise and grain
- **Stylize:** Emboss and Sobel-style edge detection
- **Render:** Procedural clouds, fractal noise, and marble
- **Artistic:** Paint-like and stylized filters

### Extended effects

Extended effects add:

- Dream, Pastel, and Splatter
- Bokeh Blur, Fragment Blur, Gradient Blocks, and Sketch Blur
- Crystalize, Dents, Jitter, Morphology, Stitch, Tile Reflection, and Twist
- Bevel Object and Trail
- Film, Glow, Red Eye Removal, Remove Dust, Straighten, and auto horizon correction
- Horizontal and vertical seam carving
- Sharpen Landscape and Soften Portrait
- Apply Mask, Paste Alpha, Meme Maker, and Random Effect actions

### Studio effects

Studio effects emphasize illustration and comic workflows:

- Three-stop Gradient Map
- Color Balance
- Color-key background removal
- Stroke and glow effects
- Directional bevel, relief, and extrusion
- Chromatic aberration
- Bloom and cross-filter
- Crystallization
- Cartoon posterization with edge recombination
- Hexagonal and square dot patterns
- Lens effects
- Comic speed lines and grids
- God rays
- Frame blur
- Rain

### Denpa effects

Open **Effects → Denpa** to access **28 built-in effects**. The category is organized into psychological image operations, optics and photography, fine-art processes, computational reconstruction, and growth simulation.

**Wired Skyline** draws original, seeded scenes with sagging cable runs, receding poles, crossarms, insulators, and transformers. Choose a preset and use **Full sky scene** to see its sky palette, **Wires over image** to overlay the infrastructure, or **Bright areas only** to preserve dark foreground silhouettes. Set pole and cable counts, horizon, perspective, sag, hardware, line weight, grain, mask threshold, and opacity independently.

The Denpa catalog is deterministic for the same active-layer pixels, parameters, and seed. Effects use the normal preview, commit, Cancel, and Undo pipeline; respect the document selection mask; preserve source alpha; and check cancellation during processing. Expensive iterative algorithms work on reduced-resolution simulation fields, then map the result back to the active layer, keeping previews and commits practical on larger images. Growth, wave-interference, and electrical-discharge effects are illustrative procedural approximations, not full physical simulations.

Normal built-in effects receive only the active layer pixels, not the full layer stack. **Shadow Autonomy**, **Dream Substitution**, **Textual Reconstruction**, and similar effects therefore use self-derived image fields or built-in/procedural sources rather than sampling other layers.

#### Psychological

| Effect | Implementation |
| --- | --- |
| Hemorrhagic Shadows | Builds soft shadow masks from luminance, then bleeds and blooms them into dark, diffuse regions. |
| Shadow Autonomy | Separates shadow-shaped regions from the active image and evolves them independently as self-derived source material. |
| Ontological Erasure | Uses luminance, edges, and seeded masks to progressively remove object-like regions while retaining contextual traces. |
| Contradictory Illumination | Combines incompatible light directions and tonal responses so highlights and shadows imply conflicting illumination. |
| Associative Memory | Finds repeated patches or structural motifs and recombines them into self-referential echoes of the source. |

#### Optics & Photography

| Effect | Implementation |
| --- | --- |
| Chemical Solarization | Applies a partial tone reversal with solarization thresholds and fine chemical-style density variation. |
| Emulsion Delamination | Separates RGB/emulsion responses, offsets the layers, and exposes lifted edge and grain structure. |
| Holographic Encoding | Encodes channel phase into interference-like fringes and reconstructs shifted or overlapping views. |
| Retinal Persistence | Creates deterministic afterimage trails from lagged luminance and edge fields in the still image. |
| Photochemical Development | Maps exposure and luminance to developed density, contrast, and granular tonal response. |

#### Fine Art

| Effect | Implementation |
| --- | --- |
| Ornamental Assimilation | Grows decorative borders and repeating motifs from edges, corners, or salient image features. |
| Capillary Ink Simulation | Simulates pigment wicking and branching spread with paper-like noise and edge-guided flow. |
| Dream Substitution | Replaces image regions with internally generated or self-derived dreamlike fields rather than content from other layers. |
| Textual Reconstruction | Builds glyph-like marks and raster textures from image features or built-in procedural sources. |

#### Computational

| Effect | Implementation |
| --- | --- |
| Gradient Domain Reconstruction | Reconstructs tone and color by integrating or solving over derived gradient fields. |
| Optimal Transport | Computes a transport mapping that redistributes source color mass toward a self-derived target field. |
| Differential Growth | Iteratively expands curves or surfaces at uneven rates to produce coiled, organic growth. |
| Image Turing Machine | Runs deterministic local state transitions and rewrite rules across a pixel or tile grid. |
| Wave Interference | Superposes seeded wave phases with image-derived phase shifts to produce moiré and interference bands. |
| Phototropic Growth | Grows directional structures toward image-derived light, luminance, or color stimuli. |

#### Growth & Simulation

| Effect | Implementation |
| --- | --- |
| Stress Fracture | Propagates branching fractures through a stress field derived from edges, contrast, and seeded weaknesses. |
| Chromatic Chromatography | Separates colors into pigment-like fronts and carries them through a simulated absorbent medium. |
| Image Sonification Reconstruction | Maps image features to synthesized frequency and amplitude envelopes, then reconstructs visual structure from those signals. |
| Wave Function Collapse | Propagates local constraints across tiles or patches and resolves remaining choices with seeded selection. |
| Lichtenberg Growth | Grows branching discharge-like trees from seeded paths guided by image structure. |
| Physarum Simulation | Runs agent-based transport and trail reinforcement to form a Physarum-like network attracted to image features. |

### Preview and commit behavior

Generic effect previews:

1. Render the active-layer bitmap on a worker thread
2. Debounce parameter changes by approximately 33 ms
3. Cancel stale renders
4. Display the accepted preview on the canvas
5. Commit on **OK**
6. Restore the source on **Cancel**

After an effect runs, the document selection mask blends the result over the source:

- Mask `0` preserves the original pixel
- Mask `255` uses the result
- Intermediate values interpolate full ARGB

Alpha lock restores the original alpha channel on commit.

**Shift-click** a filter, or press **Shift+Enter** on a highlighted filter in Adjustments or Effects, to apply its defaults and keep the menu open.

### CPU and GPU rendering

Most image processing uses CPU pixel arrays with row-based parallelism for sufficiently large images.

Direct3D 11 acceleration is used for:

- Box blur
- Gaussian blur
- Surface blur
- Motion blur
- Gradient rendering

The GPU path:

- Creates a feature-level 11.0 device lazily
- Prefers a high-performance adapter
- Skips software adapters
- Compiles compute shaders as `cs_5_0`
- Falls back to CPU when the device, dimensions, radius, or pixel count is unsuitable

GPU blur declines work when:

- Either dimension exceeds 16,384
- The image has fewer than 65,536 pixels
- Gaussian radius exceeds 60
- Motion radius exceeds 100
- Device creation or shader execution fails

GPU gradient surfaces are limited to 16,384 pixels per dimension and 16 million total pixels.

Glitch, dithering, and layer-compositing paths remain CPU implementations. Some Studio and Extended effects call GPU-capable blur helpers internally, so those individual effects can use the accelerated blur path when it is suitable.

### Seeds and repeatability

Most glitch effects use deterministic hash-based randomness. A seed produces repeatable output for the same input and parameters.

Some effects use `System.Random(seed)`, while a small number of conveniences are intentionally unseeded, such as core Film Grain and Random Effect's choice. Use `list_effects` to inspect each effect's controls, ranges, and choice ordering.

---

## Still-image glitch suite

Open **Effects → Glitch** to access **52 entries** grouped by signal domain. They use the normal live preview, selection clipping, Undo, and MCP effect commands.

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

### Notable implementations

- **JPEG DCT Damage** transforms 8×8 blocks, quantizes luma and chroma separately, modifies selected coefficient bands, and reconstructs the image.
- **JPEG DC Predictor Fault** accumulates block-level DC errors until the next simulated restart interval.
- **JPEG Recompression** uses the Windows JPEG encoder in memory and restores the original alpha channel.
- **Datamosh Motion Vectors** creates a motion field from a still image and can steer displacement along edges.
- **Reaction-Diffusion** runs a bounded Gray–Scott simulation seeded from image luminance.
- **FFT Corruption** operates on tiled frequency data.
- **Hilbert Remap** and **Hilbert Curve Sorting** reorder pixels through a space-filling curve.
- **Adaptive Block Corruption** uses quadtree-style splitting driven by contrast.
- **Seeded Corruption** combines multiple operators in a repeatable multi-pass stack.

The glitch effects operate on image pixels and simulate compression, signal, and motion artifacts. They do not require an external video decoder or a recorded video stream.

---

## Advanced dithering

**Effects → Color → Advanced Dithering** exposes nine algorithms:

- Floyd–Steinberg
- Atkinson
- Sierra Lite
- Stucki
- Bayer 2×2
- Bayer 4×4
- Bayer 8×8
- Clustered dots
- Seeded noise

It also provides six palettes:

- Per-channel RGB
- Grayscale
- Handheld Greens
- Amber Terminal
- CGA
- Custom Duotone

Seven presets provide starting points, and **Custom** exposes the algorithm, palette, and level controls.

Error diffusion uses three row buffers, optional serpentine traversal, strength and bias controls, and preserves source alpha. Ordered modes can run in parallel and leave fully transparent pixels unchanged.

---

## Studio, timelapse, and animation

### Automatic edit timelapse

GMPDT can record committed document appearances automatically.

Behavior:

- Recording starts automatically
- It can be paused with **Record edits**
- It captures committed appearances, including undo and redo
- It skips selection-only changes
- It skips repeated identical frames
- Frames are scaled to at most 640 pixels on the longest edge
- Storage is bounded to 480 frames and 32 MB
- Older intermediate frames are thinned when the cap is exceeded
- Active editing intervals over two minutes are ignored
- Recording state is saved in OpenRaster files

Export through:

```text
Studio → Timelapse → Export Timelapse…
```

The export dialog supports 1–30 fps. The exported GIF can include a four-second summary card showing:

- Filename
- Canvas dimensions
- Layer count
- Estimated editing time

Turn off **Include project summary** to export only the artwork.

### Manual animation timeline

The separate Animation Timeline captures manual composite frames and supports:

- Frame replacement
- Frame removal
- Frame reordering
- Playback
- Per-frame delays from 20 to 60,000 ms
- Animated GIF export

Limits:

- 240 frames
- 4,096 pixels per side
- Identical canvas dimensions for all frames
- 120 million total frame pixels

The manual timeline is session-based.

### Comic and page tools

Studio also includes:

- A5, US Comic, and Web page templates
- Configurable panel grids and margins
- Manuscript guides
- Paper preview
- Export of open tabs as numbered pages
- QR-code placement
- A searchable local artwork browser
- CMYK TIFF export

The local artwork browser is limited to 5,000 files.

### CMYK TIFF

CMYK TIFF export:

- Uses the flattened composite
- Converts RGB to CMYK
- Composites transparency over white
- Writes a minimal uncompressed 8-bit four-channel TIFF

It is an export-only path and does not provide a full ICC or spot-color workflow.

---

## File formats and persistence

### Image import

The Open dialog advertises:

- PNG
- JPEG
- BMP
- GIF
- TIFF
- OpenRaster (`.ora`)

Ordinary images are decoded through GDI+ into 32-bpp ARGB bitmaps.

### Image save and export

Save supports:

- OpenRaster (`.ora`)
- PNG
- JPEG
- BMP
- GIF
- TIFF

For multilayer documents saved to a flattened format, GMPDT offers a flattened export copy or prompts you to switch to OpenRaster. JPEG and BMP exports composite transparency over white.

PNG export from a multilayer document leaves the layered document available.

### OpenRaster

GMPDT writes an OpenRaster package containing:

- `mimetype` with `image/openraster`
- Version-0.0.3 `stack.xml`
- PNG layer data
- `mergedimage.png`
- Optional Base64-JSON `pc:settings` metadata
- GMPDT-specific `pc:blend` values for extended blend modes
- Automatic timelapse data

Loading restores:

- Layer order
- Visibility
- Opacity
- Blend mode
- Editable settings
- Adjustment parameters

OpenRaster saves do **not** preserve:

- The active selection
- Undo/redo history

Other OpenRaster readers can use the raster layers and merged preview even when they do not understand GMPDT-specific metadata. Extended blend modes may be stored as `svg:src-over` plus a `pc:blend` value, so another reader may show the layer without recompositing it with GMPDT's intended blend.

### Clipboard

Copy includes both Bitmap and PNG data. Paste reads PNG formats first, then Bitmap or file-drop data.

Paste targets:

- Active layer
- New layer
- New image tab

Text fields retain their normal text paste shortcut.

### Drag and drop

Images dragged onto an open document can be placed:

- On a new layer
- On the active layer
- In a new image tab

Dropped OpenRaster files default to a new tab.

Placements larger than the document offer:

- Resize canvas
- Keep size

### Safe writes

Save and export operations generally stage output to a temporary file before replacing the destination. This reduces the chance of leaving a partially written image or project.

---

## MCP and CLI automation

GMPDT exposes the running editor through a local named-pipe service. The separate `GMPDT.Mcp.exe` process provides both:

- A command-line interface for PowerShell and scripts
- An MCP stdio server for AI agents and other local clients

The current bridge manifest contains **53 tools**. `GMPDT.Mcp.exe list` is the authoritative source for names, descriptions, and argument schemas.

### Enable local control

In a running GMPDT window:

```text
Settings → Automation → Enable local MCP control
```

Or launch with:

```powershell
Start-Process .\GMPDT.exe -ArgumentList '--enable-mcp'
```

Control is opt-in for each launch.

### Security model

The editor listens on:

```text
paintclone.editor.<process-id>
```

The pipe uses:

- Windows named pipes
- Byte transmission mode
- Asynchronous operation
- `PipeOptions.CurrentUserOnly`

Important boundaries:

- The channel is local to the current Windows user
- There is no HTTP listener
- There is no general shell or command-execution tool
- Requests larger than 2,000,000 characters are rejected after the line is buffered, so this is a validation limit rather than a streaming memory cap
- Commands are marshalled to the UI thread
- Commands are refused while a modal editor dialog is open
- File-taking tools require fully qualified local Windows drive paths
- UNC paths, network drives, and alternate-data-stream colon syntax are rejected

Enable automation only for trusted local clients.

### CLI syntax

```text
GMPDT.Mcp.exe [--pid N] [list | call TOOL [JSON|-]]
```

Examples:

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

'{"x":100,"y":100,"merged":true}' |
    .\GMPDT.Mcp.exe call sample_pixel -

'{"maxSize":900}' |
    .\GMPDT.Mcp.exe call get_preview -
```

The dash reads JSON arguments from stdin.

CLI results use:

```json
{ "ok": true, "value": "..." }
```

or:

```json
{ "ok": false, "error": "..." }
```

Tool errors return a nonzero exit code.

### Multiple editor instances

If more than one editor is running from the same installation, pass its process ID:

```powershell
.\GMPDT.Mcp.exe --pid 12345 call get_state
```

Without `--pid`, the bridge selects the sole matching editor process. Multiple matches require an explicit PID.

### MCP client configuration

Configure the MCP client to launch the bridge over stdio:

```json
{
  "mcpServers": {
    "gmpdt": {
      "command": "C:\\path\\to\\GMPDT.Mcp.exe",
      "args": []
    }
  }
}
```

For a specific editor process:

```json
{
  "mcpServers": {
    "gmpdt": {
      "command": "C:\\path\\to\\GMPDT.Mcp.exe",
      "args": ["--pid", "12345"]
    }
  }
}
```

The server advertises MCP protocol `2025-11-25` and supports compatible older handshake versions. It implements:

- `initialize`
- `ping`
- `tools/list`
- `tools/call`

`get_preview` returns image content in MCP clients.

### Tool inventory

| Area | Count | Tools |
| --- | ---: | --- |
| Inspection and tabs | 7 | `get_state`, `get_preview`, `sample_pixel`, `new_image`, `open_image`, `select_tab`, `close_tab` |
| Layers and pending placement | 7 | `add_layer`, `select_layer`, `set_layer`, `place_image`, `set_placement`, `finish_edit`, `cancel_edit` |
| Drawing and drafts | 5 | `draw_text`, `draw_shape`, `paint_stroke`, `draw_gradient`, `update_text` |
| Selection and canvas | 4 | `select_rectangle`, `clear_selection`, `transform_selection`, `resize_canvas` |
| Effects, plugins, history, and saving | 6 | `list_plugins`, `list_effects`, `detect_plugins`, `apply_effect`, `history`, `save_as` |
| Palettes and brushes | 8 | `list_palettes`, `select_palette`, `get_palette`, `load_palette`, `save_palette`, `use_swatch`, `load_brush`, `select_brush` |
| Editable layers and studio | 9 | `set_adjustment`, `set_layer_effect`, `edit_text_layer`, `edit_vector_layer`, `warp_layer`, `export_layer_png`, `export_cmyk`, `place_qr`, `resize_selection` |
| Editor and workflow utilities | 7 | `get_editor`, `set_editor`, `list_brushes`, `edit_selection`, `edit_image`, `edit_layers`, `timelapse` |

### Automation conventions

- Positions are image pixels.
- Layer and tab indices start at zero.
- Layer indices count from the bottom of the stack.
- Colors accept `#RRGGBB` or `#AARRGGBB`.
- `place_image` and `transform_selection` default to pending edits.
- `draw_text` and `draw_shape` default to immediate application.
- Pass `finish: false` to keep a draw operation editable.
- `save_as` writes layered OpenRaster or PNG.
- Replacing an existing file requires `overwrite: true`.
- Closing unsaved work or a pending draft requires `discard: true`.
- Effects that require special dialogs or external input are omitted from the direct effect list.
- `list_effects` returns each effect's ordered values, ranges, and choice labels.

### Workflow helpers

`edit_selection` supports:

- Select all
- Invert
- Fill
- Erase

`edit_image` supports:

- Resize
- Crop
- Flip
- Rotate
- Flatten

`edit_layers` supports:

- Duplicate
- Delete
- Merge
- Reorder
- Flip

`timelapse` supports:

- Status
- Record
- Pause
- GIF export

### Verification workflow

When scripting graphical edits:

1. Call `get_state` to inspect tabs, layers, pending edits, and history.
2. Use `get_preview` for visual verification.
3. Use `sample_pixel` for exact committed color assertions.
4. Call `finish_edit` before inspecting a pending draft.
5. Use `history` to verify Undo and Redo behavior.
6. Use `save_as` to persist a disposable test result.

---

## Plugin SDK v1

GMPDT plugins are C# packages that contribute same-size raster filters, generators, and optional live layer effects.

### Package layout

```text
Plugins/
  example.starter/
    plugin.json
    PaintClone.Example.dll
    PaintClone.Example.deps.json
    other dependency files, when required
```

Package folders are direct children of the plugin root. Keep the complete .NET publish output together, including dependency metadata.

Build a framework-dependent class library and reference the host's `PaintClone.PluginSdk.dll` with `Private="false"`.

### Manifest

```json
{
  "id": "yourname.example",
  "name": "Your Example",
  "description": "A short description for the plugin manager.",
  "version": "1.0.0",
  "apiVersion": 1,
  "assembly": "YourExample.dll",
  "entryType": "YourExample.MyPlugin"
}
```

Rules:

- Use a lowercase reverse-domain-style ID.
- IDs may contain letters, digits, hyphens, and dots.
- `assembly` is the DLL filename.
- `entryType` is the fully qualified public class name.
- The entry class must have a parameterless constructor.
- The entry class must implement `IPaintClonePlugin`.
- A package may register up to 64 effects.
- Each effect may expose up to 12 controls.

### Registration

```csharp
using System;
using PaintClone.PluginSdk;

public sealed class MyPlugin : IPaintClonePlugin
{
    public void Register(IPluginRegistrar registrar)
    {
        registrar.AddEffect(
            new EffectDefinition(
                "tint",
                "Example Tint",
                "Color",
                "Blend a color into the layer while keeping alpha.",
                new[]
                {
                    EffectParameter.Color("Tint", unchecked((int)0xFFEF7651)),
                    EffectParameter.Number("Strength", 0, 1, 0.5),
                    EffectParameter.Choice("Mode", 0, "Mix", "Multiply")
                },
                SupportsLiveLayers: true),
            Tint);
    }

    static void Tint(RenderContext context, Memory<int> output)
    {
        var values = context.Values.Span;
        int tint = (int)values[0];
        double strength = values[1];
        bool multiply = values[2] == 1;
        var source = context.Source.Span;
        var target = output.Span;

        for (int y = 0; y < context.Height; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int row = y * context.Width;

            for (int x = 0; x < context.Width; x++)
            {
                int index = row + x;
                int pixel = source[index];
                int red = Mix((pixel >>> 16) & 255, (tint >>> 16) & 255, strength, multiply);
                int green = Mix((pixel >>> 8) & 255, (tint >>> 8) & 255, strength, multiply);
                int blue = Mix(pixel & 255, tint & 255, strength, multiply);
                target[index] = (pixel & unchecked((int)0xFF000000)) | (red << 16) | (green << 8) | blue;
            }
        }
    }

    static int Mix(int source, int tint, double strength, bool multiply)
    {
        double applied = multiply ? source * tint / 255d : tint;
        return (int)Math.Round(source + (applied - source) * strength);
    }
}
```

### Render contract

The renderer receives:

- Width
- Height
- Read-only source pixels
- Ordered parameter values
- A cancellation token
- A separate output buffer

Requirements:

- Fill every output pixel before returning.
- Pixels are row-major `0xAARRGGBB` with straight alpha.
- A 1×1 image is valid.
- Do not retain source or output buffers after returning.
- Check cancellation at least once per row or tile.
- Check cancellation regularly inside expensive stages.
- Use local state.
- Keep output deterministic for a given input and seed.
- If parallelizing, write only to disjoint output ranges.

### Parameter kinds

- `EffectParameter.Integer` creates an integer slider.
- `EffectParameter.Number` creates a numeric slider.
- `EffectParameter.Choice` creates a dropdown and passes a zero-based index.
- `EffectParameter.Color` creates a color picker and passes signed ARGB stored in a `double`.

Parameter names must be unique within an effect. An integer control named `Seed` receives the editor's randomize button.

### Live layers

Set `SupportsLiveLayers: true` only when the effect is fast and predictable enough to run during document compositing.

Keep effect IDs and parameter order stable for saved editable effects. If a revision is incompatible, add a new effect ID rather than changing the meaning of an existing one.

### Build the starter

Extract `GMPDT.PluginStarter.zip`, then run:

```powershell
.\Build-Plugin.ps1
```

The script publishes a framework-dependent Release package and prints:

- Plugin folder
- Plugin root
- Plugin ID

### Development launch

In the archived WinForms editor, use a separate development instance with an isolated plugin root:

```powershell
$editor = 'C:\path\to\GMPDT.exe'
$root = Join-Path $PWD '.plugins'

& $editor --enable-mcp --plugins-dir "$root" --enable-plugin example.starter
```

These two developer overrides are WinForms-only. A session grant covers the initial local build. After rebuilding, restart with the same explicit command. In the unified Windows/Linux app use **Manage Plugins** and review the changed package instead.

Launch with `--no-plugins` to bypass startup plugins during recovery.

To inspect changed packages, use:

```text
Settings → Plugins → Manage Plugins… → Detect Plugins
```

Close the editor before replacing a native dependency if Windows keeps it open.

### Regular installation

Use **Manage Plugins… → Open Plugins Folder** to find the running account's plugin catalog on Windows or Linux. Copy the whole package into one direct child of that folder. The Windows path is `%LOCALAPPDATA%\PaintClone\Plugins`.

Then:

1. Open **Settings → Plugins → Manage Plugins…**
2. Click **Detect Plugins**
3. Review the package, check its box, and confirm the code-execution warning
4. Click **Apply**

Successfully loaded effects appear under **Effects**. Approval covers these exact package contents across restarts, not every future version with the same ID. After an update or migration from ID-only approvals, review and enable the package again.

Installing through the plugin folder picker (or package-folder drop where supported) copies and lists the package but leaves it disabled. Approve it separately in **Manage Plugins**. A package with an already installed ID is not overwritten.

### Plugin security

Plugins run inside the editor with your account permissions on both Windows and Linux. Content approvals are not signatures or a sandbox. Disabling a plugin stops future loads; close and restart the app to end the current session.

- Review source and dependencies before enabling a package.
- Treat AI-generated plugins as untrusted until inspected.
- MCP can detect and run installed effects.
- MCP cannot install or enable DLL packages.

The installer rejects:

- Reparse points and links
- Excessive nesting
- More than 2,048 package entries
- Packages larger than 512 MB
- Manifests larger than 64 KB
- Invalid API versions, IDs, assembly names, or entry types

Duplicate package IDs disable every duplicate package.

### Testing plugins through MCP

```powershell
.\GMPDT.Mcp.exe --pid 12345 call list_plugins

'{"pluginId":"example.starter"}' |
    .\GMPDT.Mcp.exe --pid 12345 call list_effects -

'{"width":128,"height":128,"name":"Plugin smoke test","transparent":false}' |
    .\GMPDT.Mcp.exe --pid 12345 call new_image -

'{"effect":"example.starter/tint","parameters":{"Tint":"#FF6633","Strength":0.75,"Mode":"Mix"}}' |
    .\GMPDT.Mcp.exe --pid 12345 call apply_effect -

'{"x":0,"y":0}' |
    .\GMPDT.Mcp.exe --pid 12345 call sample_pixel -

'{"action":"undo"}' |
    .\GMPDT.Mcp.exe --pid 12345 call history -
```

Use `get_preview` for visual checks and `sample_pixel` for exact color assertions.

---

## Project architecture

### Source map

| File or area | Responsibility |
| --- | --- |
| `App.cs` | Application startup, main window, menus, tabs, tool dispatch, file dialogs, effect previews, automation host |
| `Core.cs` | Pixel helpers, document/layer model, history, selection, compositing, image operations, core effects |
| `CanvasEdits.cs` | Shape and text rendering, editable drafts, vector metadata |
| `CanvasEditUi.cs` | Pending placements, handles, transforms, drag/drop, finish/cancel behavior |
| `SelectionCanvasEdit.cs` | Floating selected-pixel transforms |
| `WarpCanvasEdit.cs` | Mesh and perspective warp |
| `PaintingTools.cs` | Bucket, recolor, lasso, smudge, blur, liquify, and related tools |
| `BrushStroke.cs` | Dab generation, spacing, grain, scatter, tips, blending, stabilization |
| `BrushPresets.cs` | Built-in presets, import/export, brush dynamics |
| `BrushBrowser.cs` | Brush browser UI and stroke previews |
| `StrokeRulers.cs` | Symmetry and repeating brush rulers |
| `IllustrationUi.cs` | Illustration-layer commands, adjustments, folders, screentones, exports |
| `StudioProjects.cs` | Comic templates, timeline, QR, page export, and local artwork-browser entry points |
| `LocalCollectionUi.cs` | Searchable local artwork browser |
| `EditTimelapse.cs` | Automatic timelapse recording and GIF export |
| `TimelapseFrames.cs` | Frame storage, thinning, and serialization |
| `ColorPanel.cs` | Color wheel, swatches, palette actions |
| `PaletteLibrary.cs` | Default and professional presets, persistent imported-palette library |
| `PaletteFiles.cs` | Palette format readers and writers |
| `ThemeSettings.cs` | Theme model, validation, JSON import/export |
| `WorkspaceUi.cs` | Menu construction, effect browser, workspace styling |
| `GpuEffects.cs` | Direct3D 11 device and blur kernels |
| `GpuGradient.cs` | GPU gradient rendering |
| `GradientRendering.cs` | CPU/GPU gradient helpers and viewport composition |
| `EffectShaders.hlsl` | Compute shaders for blur and gradients |
| `GlitchCompression.cs` | DCT, JPEG, macroblock, chroma, and packet-loss algorithms |
| `GlitchPixelData.cs` | Sorting, bit planes, databending, wavelets, Hilbert and palette operations |
| `GlitchSignal.cs` | Channel warps, interference, Bayer, CRT, and coordinate effects |
| `GlitchFeedback.cs` | Recursive feedback and reaction-diffusion |
| `GlitchStacks.cs` | Combined corruption pipelines |
| `ExperimentalGlitch.cs` | Analog faults, FFT, stride, cellular automata, fractal displacement |
| `ExtendedEffects.cs` | Extended effect catalog and registration |
| `StudioEffects.cs` | Illustration and comic effect catalog |
| `DenpaEffects.cs` | Denpa catalog aggregation and shared deterministic image-sampling helpers |
| `DenpaPsychEffects.cs` | Shadow, erasure, illumination, and associative-memory effects |
| `DenpaOpticsEffects.cs` | Solarization, emulsion, holography, retinal, and photochemical effects |
| `DenpaFineArtEffects.cs` | Ornamental, capillary, dream-texture, and typographic effects |
| `DenpaComputationalEffects.cs` | Gradient, transport, automata, wave, and growth algorithms |
| `DenpaGrowthEffects.cs` | Fracture, chromatography, sonification, WFC, discharge, and Physarum effects |
| `ObjectEffects.cs` | Shadows, outlines, and feathering |
| `AdvancedDither.cs` | Diffusion and ordered dithering |
| `LayerBlending.cs` | Alpha-aware blend-mode formulas |
| `Automation.cs` | Named-pipe server, request validation, core command dispatch |
| `WorkflowAutomation.cs` | High-level image, layer, selection, brush, and timelapse commands |
| `StudioAutomation.cs` | Palette, editable-layer, warp, QR, and export commands |
| `Mcp/` | MCP stdio server, CLI, embedded tool schemas |
| `PluginHost.cs` | Plugin discovery, validation, loading, trust, and render errors |
| `PluginUi.cs` | Plugin manager UI |
| `PluginSdk/` | Public SDK contracts |
| `PluginStarter/` | Example plugin and build script |
| `CmykTiff.cs` | Minimal CMYK TIFF writer |
| `WindowsImageClipboard.cs` | PNG/Bitmap/file-drop clipboard integration |
| `TextLayerData.cs` | Editable text serialization |
| `PlatformPaths.cs` | Standard Windows folder resolution |

### Local data paths

| Data | Path |
| --- | --- |
| Theme | `%LOCALAPPDATA%\PaintClone\theme.json` |
| Startup palette | `%LOCALAPPDATA%\PaintClone\startup-palette.json` |
| Imported palette library | `%LOCALAPPDATA%\PaintClone\Palettes` |
| Plugins | `%LOCALAPPDATA%\PaintClone\Plugins` |
| Exact-version plugin approvals | `%LOCALAPPDATA%\PaintClone\Plugins\enabled.json` |

---

## Command-line reference

### Editor

```text
GMPDT.exe [--enable-mcp] [--no-plugins] [--plugins-dir <folder>] [--enable-plugin <id>]... [image paths...]
```

| Argument | Meaning |
| --- | --- |
| `--enable-mcp` | Enable the local automation pipe for this launch |
| `--no-plugins` | Disable startup plugin enablement |
| `--plugins-dir <folder>` | Archived WinForms editor only: use an alternate plugin catalog root |
| `--enable-plugin <id>` | Archived WinForms editor only: explicitly trust one local build for the session; repeatable |
| `image paths...` | Open one or more images at startup |

Flags are case-insensitive. Unrecognized arguments are treated as image paths.

### MCP bridge

```text
GMPDT.Mcp.exe [--pid N] [list | call TOOL [JSON|-]]
```

| Form | Meaning |
| --- | --- |
| No command | Run the MCP stdio server |
| `list` | Print available tool schemas |
| `call TOOL` | Invoke one tool |
| `call TOOL -` | Invoke one tool with JSON from stdin |
| `--pid N` | Target a specific editor process |

---

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+N` | New image |
| `Ctrl+O` | Open image |
| `Ctrl+S` | Save |
| `Ctrl+Shift+S` | Save As |
| `Ctrl+W` | Close active tab |
| `Ctrl+Z` | Undo |
| `Ctrl+Y` | Redo |
| `Ctrl+X` | Cut |
| `Ctrl+C` | Copy |
| `Ctrl+Shift+C` | Copy Merged |
| `Ctrl+V` | Paste |
| `Ctrl+Shift+V` | Paste Into New Layer |
| `Ctrl+Alt+V` | Paste Into New Image |
| `Delete` | Erase Selection |
| `Ctrl+A` | Select All |
| `Ctrl+D` | Deselect All |
| `Ctrl+I` | Invert Selection |
| `Ctrl+Shift+X` | Crop to Selection |
| `Ctrl+R` | Resize image |
| `Ctrl+Shift+R` | Resize canvas |
| `Ctrl+H` | Rotate 90° left |
| `Ctrl+J` | Rotate 90° right |
| `Ctrl+K` | Rotate 180° |
| `Ctrl+Shift+F` | Flatten |
| `Ctrl+Shift+N` | Add New Layer |
| `Ctrl+Shift+Delete` | Delete Layer |
| `Ctrl+Shift+D` | Duplicate Layer |
| `Ctrl+M` | Merge Layer Down |
| `F4` | Layer Properties |
| `F6` | Show or hide workspace panels |
| `Ctrl++` | Zoom in |
| `Ctrl+-` | Zoom out |
| `Ctrl+B` | Best Fit |
| `Ctrl+0` | Actual Size |
| `Ctrl+~` | Toggle pixel grid |
| `F1` | About |
| `[` / `]` | Decrease / increase brush size |
| `Ctrl+[` / `Ctrl+]` | Decrease / increase brush size by five |
| `Enter` | Finish pending edit |
| `Esc` | Cancel pending edit |
| `Shift+Enter` | New line in text; apply highlighted filter default |
| `Arrow` | Nudge active placement by one pixel |
| `Ctrl+Arrow` | Nudge active placement by ten pixels |

---

## Known limitations

GMPDT is a broad raster editor, but it is not a complete Paint.NET replacement.

### Documents and compatibility

- No native `.pdn` project support
- No Paint.NET plugin compatibility
- No full ICC color-management pipeline
- No tab reordering
- OpenRaster does not store the active selection or undo history
- GMPDT-specific editable metadata may be ignored by other OpenRaster readers

### Input and illustration

- No Windows Ink pressure integration
- No tablet pressure curves
- No arbitrary vector-path editor
- Shapes use fixed presets
- No nested folder hierarchy
- No freehand vector-stroke node editing
- No 3D layers
- No AI subject extraction or smart freehand-shape recognition

### Animation and studio

- Manual timeline frames are session-based
- No persistent multi-page manuscript package format
- Automatic timelapse cannot reconstruct work recorded before the feature was active
- CMYK TIFF is a generic export path without ICC profiles or spot colors

### Rendering and effects

- GPU acceleration covers supported blur and gradient paths, not the entire effect catalog
- Many advanced effects are CPU-bound
- Plugin SDK v1 supports same-size filters and generators only

### Automation

- Local current-user named pipe only
- No HTTP listener
- No general shell execution
- Modal dialogs block automation commands
- MCP cannot install or enable plugin DLLs

### Platforms and services

- Windows x64 only
- No macOS or mobile port
- No cloud sync, publishing, account system, or community service

---

## Troubleshooting

### MCP cannot connect

Check all of the following:

1. GMPDT is running.
2. **Settings → Automation → Enable local MCP control** is checked, or the editor was launched with `--enable-mcp`.
3. `GMPDT.Mcp.exe` is beside `GMPDT.exe`, or you passed the correct `--pid`.
4. No modal dialog is open in the editor.
5. Your client is running as the same Windows user.

List available tools:

```powershell
.\GMPDT.Mcp.exe list
```

### Multiple editor instances are running

Pass the target process ID:

```powershell
.\GMPDT.Mcp.exe --pid 12345 call get_state
```

### A plugin does not appear

1. Confirm the package folder is a direct child of the plugin root.
2. Confirm `plugin.json`, the DLL, and `.deps.json` are present.
3. Confirm `apiVersion` is `1`.
4. Open **Settings → Plugins → Manage Plugins…**.
5. Click **Detect Plugins**.
6. Inspect the package status and render error.
7. Launch with `--no-plugins` only when recovering from a broken startup package.

### A plugin cannot be rebuilt while GMPDT is open

Managed assemblies can often be reloaded, but Windows may lock native dependencies. Close the editor, rebuild, and restart.

### An effect is slow

Large CPU effects can take time, especially on high-resolution layers. Try:

- A smaller selection
- A lower-resolution working copy
- A GPU-accelerated blur or gradient when appropriate
- Closing other large documents

### Exported JPEG or BMP has a white background

JPEG and BMP do not preserve alpha in this workflow. GMPDT composites transparency over white. Use PNG or OpenRaster when transparency must be retained.

### Another OpenRaster reader does not show editable GMPDT features

Other readers may ignore `pc:*` metadata. They can still use the raster layers and `mergedimage.png`. Keep a GMPDT project copy when editable text, vectors, effects, or timelapse state matters.

---

## Frequently asked questions

### Is GMPDT Paint.NET?

No. GMPDT is a separate application with its own document model, renderer, effects, automation, and plugin SDK. It does not load native Paint.NET projects or Paint.NET plugins.

### Does GMPDT require the cloud?

No. Editing, effects, projects, plugins, and automation are local. The MCP bridge uses a local Windows named pipe, not an HTTP service.

### Can I automate GMPDT?

Yes. Enable local MCP control and use either `GMPDT.Mcp.exe` directly or an MCP client over stdio.

### Can I write my own effects?

Yes. Use the C# plugin SDK v1 and the included starter. Plugins can contribute filters, generators, and optional live layer effects.

### What format should I use to preserve layers?

Use OpenRaster (`.ora`). PNG is appropriate for flattened or single-layer export when transparency must be preserved.

### Does GMPDT support animation?

Yes. It provides automatic edit timelapse recording, a manual animation timeline, and animated GIF export.

### Why are preferences stored under PaintClone?

GMPDT retains the PaintClone root namespace and local-data folder for compatibility, even though the product and executable are named GMPDT.

### Where can I find the exact MCP arguments?

Run:

```powershell
.\GMPDT.Mcp.exe list
```

The embedded schema is authoritative for the installed build.

---

## Additional documentation

- [Editing and automation guide](PAINTCLONE-GUIDE.md)
- [Plugin SDK guide](PAINTCLONE-PLUGIN-SDK.md)
- [GitHub repository](https://github.com/lowonopsec/GMPDT-Open)
- [Releases](https://github.com/lowonopsec/GMPDT-Open/releases)
