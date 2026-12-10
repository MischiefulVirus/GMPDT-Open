# Original GMPDT Linux port notes

> **Historical reference.** These notes describe the first Linux port at
> [its final pre-unification commit](https://github.com/lowonopsec/GMPDT-Open/tree/f42839bd81f08a548a79aca6796cc87793364c23).
> For current Windows and Linux downloads and launch instructions, use the
> [main README](../README.md) and the [public downloads](https://github.com/lowonopsec/GMPDT-Open/releases/latest).
> Current GMPDT local automation is off by default; see [MCP setup](MCP.md).

The original port added a native Linux desktop build of GMPDT. It does not use Wine, Proton, WinForms or
GDI+: the editor UI is Avalonia, rasterization is SkiaSharp, and only the Windows-specific shell
(rendering backend, dialogs, file pickers, clipboard, automation transport) was replaced. The image
engine—document/layer model, history, selections, blend modes, OpenRaster IO, effects and codecs—is
compiled from the original sources unchanged.

Status: builds, launches, and passes an automated UI/IO test suite on Arch/CachyOS with .NET 10.
The Windows build still compiles from the same tree (`PaintClone.csproj`).

## Architecture

```
src/Gmpdt.Drawing/     System.Drawing-compatible shim on SkiaSharp (namespace-preserving)
src/Gmpdt.Core/        Platform-independent engine, compiled from the repository sources in place
src/Gmpdt.Desktop/     Avalonia 12 application (GMPDT.Linux)
tests/Gmpdt.UiTests/   Avalonia.Headless tests that drive real pointer/keyboard input
Mcp/                   Unchanged MCP stdio bridge, now able to locate the Linux editor
```

- **Gmpdt.Drawing** implements the GDI+ subset the engine uses: `Bitmap`, `Graphics`, `Matrix`,
  `GraphicsPath`, pens/brushes (solid, hatch, linear/radial/texture gradients), fonts, `StringFormat`,
  regions, image codecs. Bitmaps are straight-alpha BGRA `SKBitmap`s with stride `width * 4`.
  `CompositingMode.SourceCopy` maps to `SKBlendMode.Src`, interpolation modes map to Skia sampling,
  and destination-point image draws use a three-point affine (`Matrix.TryAffine`).
- **Gmpdt.Core** links the original engine files (`Core.cs`, `LayerBlending.cs`, `SelectionMask.cs`,
  `ImageCodecs.cs`, `OraFile.cs`, the Denpa/glitch/studio effect files, palettes, timelapse, plugin
  host, …) via `Compile Include` links. Only one file is replaced: `GpuEffects.Linux.cs` stubs the
  Direct3D helpers so effects and gradients take their existing CPU fallback paths.
- **Gmpdt.Desktop** hosts a custom `DocumentView` control that composites the document into a
  `WriteableBitmap`, plus the tool/layer/effect UI, file dialogs over Avalonia `StorageProvider`,
  system image clipboard, and a Unix-domain-socket automation server using the same JSON protocol as the
  Windows named pipe.
- **Automation/MCP** runs automatically on Linux on `paintclone.editor.<pid>`. The unchanged
  `GMPDT.Mcp` client finds the running `GMPDT.Linux` process (or accepts `--pid`).

## Dependencies

| Component | Package |
| --- | --- |
| Runtime | .NET 10 (`net10.0`, SDK 10.0.404 tested) |
| UI | Avalonia 12.2.1, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter (MIT) |
| 2D rasterization | SkiaSharp 2.88.x via Avalonia and the shim (MIT) |
| Extra codecs | Magick.NET-Q8-AnyCPU 15.1.1 (Apache-2.0) |
| Plugin SDK | PaintClone.PluginSdk (`net8.0`, unchanged) |
| Tests | xunit, Avalonia.Headless.XUnit 11.3.23 |

The upstream GPL-3.0-or-later license and third-party notices are unchanged. The Windows build still
copies `Magick.NET-Notice.txt` when the extended codec profile is enabled.

## Build and run

```bash
# historical example, from the repository root at the commit linked above
dotnet build src/Gmpdt.Desktop/Gmpdt.Desktop.csproj -c Release
./src/Gmpdt.Desktop/bin/Release/net10.0/GMPDT.Linux

# build the MCP stdio bridge (framework-dependent)
dotnet build Mcp/PaintClone.Mcp.csproj -c Release

# run the automated UI tests (headless Skia; no display required)
dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release
```

Publish a folder you can copy elsewhere:

```bash
dotnet publish src/Gmpdt.Desktop/Gmpdt.Desktop.csproj -c Release -r linux-x64 --self-contained false
dotnet publish Mcp/PaintClone.Mcp.csproj -c Release -r linux-x64 --self-contained false
```

Start the editor with `--enable-mcp` or use **Automation → Enable local MCP control**.
Point the client at the published `GMPDT.Mcp` executable with `--pid <editor-pid>`
(stdio transport). See [the MCP guide](MCP.md#avalonia-windows-and-linux).

## What was verified

Automated tests (`tests/Gmpdt.UiTests`) exercise real input events in a headless window:

- Window creation, document fit/zoom layout, menu and layer panel construction.
- Brush strokes change pixels; undo restores them; redo reapplies them.
- Pencil single clicks, eraser strokes (erase to transparent), paint-bucket flood fill.
- Tool keyboard shortcuts (B/E/P/F), rectangle selection and Escape-deselect.
- Layer Add/Duplicate/Delete/Merge buttons.
- In-app copy/paste of a rectangular selection as a new `Pasted` layer.
- OpenRaster round trip preserving two layers and an exact pixel; PNG export/import round trip.

Additional manual/integration checks on the running window:

- App launches and renders on a Hyprland/Wayland session; menus, toolbar, canvas, layer panel,
  status bar and zoom indicator are visible and laid out correctly.
- MCP end-to-end over the Linux pipe: `get_state`, `get_preview`, `paint_stroke` (color verified by
  `sample_pixel`), `draw_gradient`, `apply_effect` (“Invert Colors”, sampled `#FF00FFFF`; “Drop
  Shadow”), `save_as` to ORA, `open_image` back, `save_as` to PNG, `new_image`, `add_layer`,
  `select_layer`, `set_layer` (opacity/blend), `select_rectangle` (dashed outline visible),
  `clear_selection`, `resize_canvas`, `history undo`.
- Effects/adjustment menus are populated from the engine: 214 effects were reported by
  `list_effects` in this build.
- Earlier headless engine smoke tests covered gradient/ellipse/text/path rendering, blur, blend and
  opacity compositing, resize/rotate/flip, and PNG/JPEG/GIF/BMP encode/decode.

## Parity checklist

See the [WinForms parity ledger](WINFORMS-PARITY.md) for the source-linked feature inventory,
known divergences, and required acceptance criteria before each new porting task.

The selection-edit reference is the WinForms Edit menu, `ToolKey`, `Deselect`, `PixelOp`, and
`Canvas.Ants` in [`App.cs`](../App.cs), plus `DrawSelectionOutline` in
[`CanvasEditUi.cs`](../CanvasEditUi.cs).

- [x] **Fill and erase pixels.** On Linux, the Edit menu exposes Erase Selection and Fill Selection
  (Backspace). Both menu actions and their shortcuts (Delete and Backspace) were exercised in
  `GMPDT.Linux` under X11. Pixel samples confirmed edits inside the selected region, preservation
  outside it, and undo/redo. Headless tests also verified partial mask coverage and whole-layer
  fill/erase when no selection is active.
- [x] **Selection history.** Headless tests verified rectangle selection, Select All (Ctrl+A),
  Invert Selection (Ctrl+I), and Deselect All (Ctrl+D) preserve a clean document's saved state.
  The tests also verified that undo restores the selection and that deselecting with no active
  selection leaves history unchanged. A pointer-drawn marquee and Ctrl+I were exercised in the
  running Linux app, with dirty state and history read back from the editor.
- [x] **Selection outlines.** Avalonia draws the shared `Document.Outline()` mask boundary with a
  one-pixel white stroke and a black 4-on/4-off dash that advances every 120 ms. The drag preview
  uses the marquee shape. Headless rendered frames verified the ellipse preview and committed
  contour, both boundaries after inversion, zoom alignment, and removal on deselect. The running
  Linux X11 editor also showed the drag preview, the ellipse boundary, advancing dashes, and the
  inner contour and canvas edge after Ctrl+I.
- [ ] **Selection tool behavior.** Compare marquee coverage, keyboard and pointer modifiers, and
  tool shortcuts with WinForms.
- [x] **Main workspace layout.** Compared against `MainForm.BuildUI` in [`App.cs`](../App.cs), the
  workspace controls in [`WorkspaceUi.cs`](../WorkspaceUi.cs), and the default Black palette in
  [`ThemeSettings.cs`](../ThemeSettings.cs). At 1390 × 880, Linux uses separate 33-unit action and
  tool options strips, a 100-unit two-column Tools panel, a 54-unit document strip, and the
  276-unit History/Layers/Colors sidebar with splitters. The status bar holds selection size,
  image size, pointer position, and zoom controls. The editor opens an 800 × 600 image at 100%
  when space permits. Toolbar and tool icons come from the WinForms artwork. The running Linux
  X11 build verified tool selection, palette-to-pencil pixel output, layer creation, history
  navigation, and zoom via the status button and slider.
- [x] **Paintbrush and eraser width and antialiasing.** The options strip follows `BuildUI` and
  `ToolKey` in [`App.cs`](../App.cs) and the width buttons in [`ToolOptions.cs`](../ToolOptions.cs).
  It offers a two-decimal width field (0.25–500, default 4), minus and plus buttons, an antialiasing
  toggle, and bracket shortcuts (1 pixel, or 5 with Ctrl). These controls appear for Paintbrush and
  Eraser. The headless tests and Linux X11 session verified width changes and antialiasing against
  painted pixels. Paintbrush now uses the portable preset rasterizer described below; Eraser and
  Pencil retain their previous renderers.
- [x] **Palette presets and exchange.** The Colors pane uses the WinForms Default, Professional,
  and Imported palettes and the shared import/export formats. Larger palettes are paged; swatches
  can set either color. Tests exercise preset choice, imported palette persistence, and export.
- [x] **Effects grouping.** Top-level categories sort as in WinForms; Glitch holds Compression,
  Pixel Data, Signal, and the other registered subgroups instead of displaying slash labels.
- [ ] **Remaining workspace differences.** The full tool grid, tool-specific controls, and theme
  controls remain open. Linux uses inline layer properties and its native window frame.
- [ ] **Remaining brush options.** Custom tips, dynamics, hardness, spacing, patterns,
  stabilization, brush blend modes, and selection clipping
  controls remain open. Linux keeps its existing opacity slider for Paintbrush, Pencil and Paint
  Bucket. The browser previews and Paintbrush both depend on the original `BrushStroke` renderer,
  which currently shares a source file with the WinForms tool adapter. The built-in preset data
  already compiles on Linux.
- [x] **Brushes pane, first functional subset.** While Paintbrush is selected, a 220-pixel pane
  sits below the document tabs and to the left of the viewport, as in WinForms. Round, Soft
  Airbrush, and Hard Overlay Glaze display actual previews from the portable stroke renderer.
  Headless tests verified pane visibility, name-based preset selection, default size, soft brush
  pixels, and undo. The next [Windows capture](https://github.com/lowonopsec/GMPDT-Open/actions/runs/48185398829)
  shows the pane and a 45% startup fit versus the reference's 44%. Preset opacity is applied in the
  renderer without resetting the user control. Digital illustration and Other brushes now show
  the shared built-in library. Imported tips, stabilization, live clipped brush preview, and
  dynamics UI remain open.
- [x] **Lasso and Magic Wand.** The Tools grid shows the original-style glyphs after Rectangle
  and Ellipse Select. S cycles all four. Freehand lasso uses a polygon preview; Magic Wand uses
  the shared flood selection with the default tolerance and active-layer sampling. Selection edits
  preserve the saved state and can be undone. Wand tolerance, sampling, and mode UI remain open.
- [x] **Studio workspace controls.** WinForms-style panel placement is the default. Studio can
  hide Tools or Inspector, select Wide Canvas, and restore the default arrangement. Headless
  tests verified real canvas width changes, restoring widths, and resetting the layout.
  Zoom and Pan appear after the selection tools. Zoom is anchored under the pointer (left/right
  click), and Pan supports drag without altering document content. Headless tests verified both
  toolbar options, shortcuts, and preserved history.
- [x] **Named Studio layouts.** Studio → Workspace Layouts → Save Layout stores panel visibility and
  widths explicitly, and the same submenu applies named layouts. A new window still starts with
  the familiar default. Tests exercised restart persistence, width bounds, missing/corrupt files,
  and restoring a saved layout in a fresh window. Individual panel docking and undocking remain open.
- [x] **Gradient tool.** The original Gradient icon appears after Paint Bucket in the Tools grid.
  The G shortcut and Linear, Reflected, Diamond and Radial options follow the WinForms tool.
  A drag starts a preview with adjustable endpoints. Shift snaps direction in 45° steps, and a
  right drag reverses the primary and secondary colors. Finish/Enter applies one history entry
  and Cancel/Escape clears the preview. The UI uses the existing `GradientPreview` and
  `GradientRaster` routines. Headless UI tests checked all four modes, selection clipping,
  color reversal, endpoint edits and undo. The running X11 editor verified linear and radial
  previews and commits, pixel readback, Escape, and undo.
- [ ] **Remaining gradient behavior.** Linux uses a bounded synchronous CPU preview. WinForms
  uses a larger asynchronous preview and can use Direct3D acceleration. The Linux MCP
  `draw_gradient` command remains linear-only. Windows runtime appearance and responsiveness
  still need comparison.
- [x] **Line and Bézier curve.** The original Line icon follows the painting tools, and O opens
  the first supported tool from the WinForms Shapes shortcut group. The options strip offers
  Straight and Bézier curve modes, width, antialiasing, and all five line styles. Shift snaps the
  initial drag in 45° steps. Endpoints and curve control points remain editable until Finish or
  Enter. Cancel or Escape discards the draft. Preview and commit respect the active selection,
  and the commit creates one Line history entry. The running X11 editor verified clipping, Shift
  snapping, both Bézier control handles, pixel readback, Cancel, and undo. Headless UI tests also
  checked visible dashed gaps. S cycles the available Rectangle and Ellipse selection tools.
- [x] **Rectangle, Rounded Rectangle, and Ellipse.** The original Tools icons follow Line, and O cycles the four
  supported tools. The shape selector and outline, fill, and filled-outline choices follow
  [`ToolOptions.cs`](../ToolOptions.cs) and [`CanvasEdits.cs`](../CanvasEdits.cs). Filled outlines
  use the secondary color inside and primary color on the stroke. Shift constrains the initial
  shape to a square or circle and preserves the aspect ratio during corner resizing. The preview
  and raster commit use the existing drawing and selection clipping paths. X11 checks verified
  clipped rectangle outline/fill pixels, ellipse resizing, two-color rendering, and undo of the
  ellipse while retaining the rectangle. Rounded Rectangle uses the WinForms fixed 20 px corner
  radius, capped at half the shorter side. WinForms exposes no radius control. The Linux X11
  check covered the O shortcut, live preview, two-color rendering, Enter to finish, and undo.
  Headless coverage also checked radius clamping and that Finish and Cancel fit the minimum
  840-unit window width.
- [ ] **Remaining shape behavior.** Freeform Shape, the extended presets, and
  editable vector shape layers remain open. Linux uses the drawing shim's flat caps for dashed
  strokes. Exact antialiasing and dash appearance still need a Windows runtime comparison.
- [x] **Document tabs.** The 54-unit strip now uses the WinForms thumbnail and tab sizes from
  [`WorkspaceUi.cs`](../WorkspaceUi.cs). New and Open add tabs, and each tab retains its own
  content, history, selection, zoom and pan. The tab strip supports clicks and Ctrl+Tab /
  Ctrl+Shift+Tab. Dirty tabs prompt for Save, Discard or Cancel. X11 checks exercised the native
  Open picker, New dialog, keyboard switching, independent pixels and history, all three dirty-tab
  choices, and PNG save readback. Headless tests also verified transparent New, viewport restoration,
  cancellation on window close, and the empty workspace after closing the last document.
- [x] **Document tab overflow.** A right-edge menu appears when complete tab pairs no longer fit.
  It lists the hidden documents with thumbnails. Linux keeps the active document in the visible
  strip when selected from the menu or cycled to by keyboard. Headless tests verified popup
  layout, refreshed entries after selection, and expansion on resize. The running X11 build
  verified repeated selection from the menu and resizing between 1390 × 880 and 840 × 620.
- [ ] **Remaining document behavior.** Linux opens files through the picker or automation.
  Startup file arguments now open supported files into separate tabs, verified with two paths
  containing spaces. Supported local file drops open in new image tabs; headless tests verify the
  registration, filtering, and new-tab behavior. Native desktop drag gestures and the WinForms
  New layer/Active layer placement dialog remain unverified or unported. Linux uses a separate Export command
  for flattened copies of multilayer files. Exact overflow ordering, tab rendering, and platform
  picker behavior still need comparison with WinForms.
- [ ] **Windows runtime comparison.** [Run 48182287467](https://github.com/lowonopsec/GMPDT-Open/actions/runs/48182287467)
  built and launched WinForms and Avalonia on the same Windows runner. Captures were inspected at
  1044 × 788 and 96 DPI. The then-missing Brushes pane, sparse Tools grid, and initial canvas zoom
  were visibly different. That baseline predates the new Brushes pane; matching the full UI and
  behavior still requires manual comparison.

## Windows visual-parity evidence

[`.github/workflows/windows-parity.yml`](../.github/workflows/windows-parity.yml) builds both
editors on `windows-latest` from the same commit and runs
[`tests/CaptureWindowsParity.ps1`](../tests/CaptureWindowsParity.ps1). The workflow triggers only on
pushes to `linux-port`, requests read-only repository access, and uploads its artifacts
unconditionally.

Evidence produced by the workflow. Run **48182287467** is verified to exist and produced the
artifacts described here; they are candidate visual evidence only, not a parity assertion. The
current Brushes milestone was not part of that run.

- `summary.json` records runtime launch separately from screenshot status for the WinForms
  (`GMPDT.exe`) and Avalonia (`GMPDT.Linux.exe`) editors: process id, window title, the DPI the API
  reports (left as `0` when unknown, never assumed to be 96), the requested outer size and whether
  `SetWindowPos` reported success, the actual outer and client sizes re-queried afterward, the
  capture method, and whether the image matches the window's actual outer size.
- Each editor is resized to a common outer size via `SetWindowPos` with no z-order change (it is not
  made topmost), and the size is measured again afterward rather than assumed.
- Only each editor's own HWND is captured, exclusively through `PrintWindow`; there is no
  `CopyFromScreen` fallback, so desktop contents cannot appear in the artifacts.
- At most one PNG per editor. A nonblank `PrintWindow` bitmap is labeled `candidate` (candidate
  evidence, not pixel-verified). A blank or failed capture writes no PNG and is recorded as `blank`
  or `failed` in both the summary and `capture.log`.
- Runtime launch status is independent of capture status: an editor that launches is recorded as
  `launched` even if its capture fails. Each started editor is shut down in its own `finally` block
  before the next one launches, keeping the runner clear of stray processes.
- The script does not compare pixels or apply a pass/fail baseline. These artifacts are inputs for a
  manual visual comparison and do not by themselves establish parity.

## Known limitations

- **CPU only.** The Direct3D 11 effect/gradient acceleration has no Linux counterpart; the stub
  makes all effects use their CPU fallbacks. Large radii/effects are slower than on Windows.
- **Painting tools.** Built-in brush collections and previews are present. Paintbrush defaults to
  smoothing with preset stabilization, and Pencil renders contiguous aliased one-pixel strokes
  using the secondary swatch on right-click. Custom tip workflows, complete brush dynamics, text
  and additional shapes remain in the parity backlog.
- **Workspace controls.** Use Ctrl+B for Best Fit, Ctrl+0 for Actual Size, Ctrl+` for Pixel Grid
  (visible at 800% or above), and F6 to hide or show the side panels. View can open a separate
  reference image. Resize has aspect lock and resampling controls; Canvas Size has nine
  anchors. Layers can import a raster as a floating placement and flip the active layer.
- **Selection tools.** Rectangle, Ellipse, Lasso and Magic Wand are available. Move Selected Pixels
  and Move Selection (`M`) show a floating transform with resize handles, Ctrl-copy for pixels,
  and explicit Finish/Cancel; selection-only transforms do not dirty image pixels.
  Feather and other extended selection operations are not fully ported.
- **Image clipboard and placement.** Copy and Cut publish the active layer or selected bounds;
  Copy Merged publishes the composite. Paste and Paste Into New Layer start an interactive
  placement; Paste Into New Image opens a tab. Placement supports movement, resizing, flipping,
  arrow nudges, sampling, Finish/Cancel, and oversized-image choices.
- **Drag and drop.** Local images and OpenRaster files go through the WinForms-style destination
  chooser. Public web links with a supported raster file name can also be dropped explicitly,
  including CDN links with resizing segments after the name. Link imports use the same chooser
  and don't send browser cookies or access private network addresses. Pages, unsupported file
  types, and images beyond the download limits are rejected. The format and destination flows are covered in
  headless tests. Local file drops were also confirmed on Hyprland using the opt-in native
  Wayland backend. XWayland can still fail to deliver an offered file list; run with
  `GMPDT_BACKEND=wayland` from a Wayland terminal to bypass that bridge. The normal launcher
  still chooses the standard Avalonia backend. To diagnose drop negotiation, set
  `GMPDT_DROP_TRACE=1`; the trace does not print file names, paths, or URI contents.
- **Layer Properties.** The original F4 dialog previews blend changes live, and only OK applies
  name, visibility, opacity and blend as one undoable operation.
- **Effect previews.** Parameterized built-in effects use a nonmutating on-canvas preview until
  confirmation. Special effects, repeat/defaults shortcuts, and all other confirmation surfaces
  remain separate parity work.
- **MCP coverage.** All 53 canonical commands are routed. Headless tests cover representative
  operations through the real bridge, including brush spacing and draft commit on tab switch.
  The plugin rescan test uses a temporary catalog with executable loading disabled; neither test
  coverage nor routing alone demonstrates complete WinForms parity. See the
  [parity ledger](WINFORMS-PARITY.md) and [MCP verification instructions](MCP.md).
- **No plugin manager UI.** The plugin host and SDK compile and remain part of the engine; there is
  no Linux UI for installing/toggling plugins, and plugin discovery was not exercised in this port.
- **Formats.** Skia handles PNG/JPEG/BMP/GIF; Magick.NET adds TIFF and others. TIFF and less common
  formats were not exercised on Linux. ORA is the only layered format.
- **Dialogs** are basic Avalonia equivalents (message, confirm, prompt, size, color). Effect
  parameters use simple sliders/combos/hex fields.
- **Printing, CMYK export, palette/brush library management, animation/timelapse manager, recent
  files** are absent from the Linux shell.

## Git policy

All work is confined to the `linux-port` branch. `main` is untouched, history is not rewritten, and
commits are incremental. Existing licensing and third-party notices are preserved.
