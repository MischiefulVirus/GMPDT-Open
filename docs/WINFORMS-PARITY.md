# WinForms parity ledger

Reference: the original `PaintClone.csproj` editor on this branch, not the current Avalonia build.
Baseline reviewed: `c3273b6`. This is a source inventory and test backlog, not a claim that all
behaviors were exercised. The default workspace should retain the WinForms controls, order and
behavior; optional Studio layouts may add flexibility without replacing that default.

**Status:** **Present** = corresponding implementation, not necessarily verified end to end;
**Partial** = known behavior or UI difference; **Missing** = no desktop equivalent found;
**Open** = no sufficient equivalence evidence. Linux-only conveniences are not substitutes for
a missing original feature. Record exact test evidence before changing a row to verified.

**Later user-approved extension:** dropping a public HTTP(S) raster URL can download it through the
Destination chooser. This is not a WinForms requirement; local and embedded-pixel offers still
take precedence. The ledger below retains its original baseline for comparison.

## Verified updates since the original inventory

- **MCP bridge:** end-to-end tests run the production stdio bridge against a disposable Avalonia
  editor by explicit PID. They cover opt-in/off, unreachable PID, canonical schemas, scratch ORA,
  PNG previews, pixel sampling, painting, undo/redo, draft selection/text and representative
  editor, palette, gradient, effect and layer operations. Handler tests independently exercise
  additional commands for advanced layers, shape drafts, exports and libraries.
- **MCP scope:** all 53 commands route. Brushes use the editor raster for the active preset,
  hardness and spacing; tab switches commit pending drafts as in WinForms; plugin rescans use
  the existing trusted loader, with executable loading disabled during automated tests. Full
  option-by-option output comparisons against WinForms, native integration, and a bridge
  execution test for every canonical command remain open. No claim of complete parity.

| Surface | Evidence on Avalonia | Still open |
|---|---|---|
| View and workspace | Ctrl+B fits; Ctrl+0 returns to actual size; Ctrl+` toggles a canvas-only grid visible from 800%; F6 toggles Tools and inspector without changing the document. Checked via headless keyboard and rendered pixels. | Native keyboard layouts, theme, rulers. |
| Reference image | Shared raster decoder; modeless owned aspect-fit window; replacement on success only; close clears image; history untouched. Headless lifecycle test. | Native picker and compositor-specific focus/topmost behavior. |
| Image sizing | Original aspect lock and resampling; canvas-size anchor options; Cancel preserves pixels and history; accepted anchor and nearest-neighbor output tested. WinForms does not preview these canvas changes. | Native dialog appearance and platform-specific keyboard behavior. |
| Layers | Raster Import From File starts floating placement at (0,0) and follows the original size prompt; accepts or cancels independently of drop. Both flip commands affect only the active layer. Headless menu, input, pixels, history and undo coverage. | Native file picker; advanced layer commands and warps. |
| Pencil and Paintbrush | Aliased one-pixel Pencil uses the secondary swatch on right-click and no brush-width spacing. Paintbrush uses the preset stabilization when Smooth stroke is on, then the raw release point. Headless raster regression tests. | Matched Windows-versus-Avalonia brush render comparison; complete brush/tip, eraser, and dynamics parity. |

- **Left-side additions:** Pick Layer and Eraser Bucket have working original icons and headless canvas
  coverage for layer visibility/clipping, selection coverage, alpha lock and undo. Native desktop
  behavior and the rest of the original toolbar remain part of the final audit.

- **Toolbox coverage:** the Avalonia rail now follows the WinForms 31-button order, with the
  original five common shape tools on the rail and all 32 shapes in the preset menu. Included
  implementations cover Recolor, Smudge Brush, Blur Brush, Liquify Push, Lasso Fill/Eraser,
  Selection Brush, Ruler Anchor, Clone Stamp, and Text. Their ongoing verification includes
  pointer/shortcut paths, changed and canceled strokes, live text and shape previews, masking,
  alpha, editable text reopening, and one-step undo. Exact raster parity, vector-layer editing,
  and native UI/focus/text-input behavior are still separate checks.
- **Selection and effects commands:** Illustration selection includes Color Range, Expand/Contract,
  and Fill/Erase Enclosed Areas. Repeat Last Effect reuses the accepted values (not canceled previews);
  preview and default values that reference a color swatch use the current swatch. Random Effect,
  Meme Maker, Paste Alpha, and Apply Mask follow their WinForms flows; the confirmation dialogs
  do not preview the canvas. The WinForms Shift+click/Shift+Enter quick-menu interaction remains open.
- **Illustration layers:** adjustment layers, editable layer effects, clipping, alpha lock, and
  rasterizing use the shared engine. Changes apply on confirmation and are undoable; the layer
  effect and adjustment dialogs intentionally do not preview the canvas, matching WinForms.

- **Canvas and layer additions:** Mesh Warp and Perspective Warp use the shared original
  geometry/rasterization source. Editable vector layers open existing shape metadata, preview
  without changing committed pixels, and commit as one undo step. Folder operations, raw layer
  PNG export, and selection-aware screentone are available from Illustration layers.
- **Studio and theme:** Local Artwork Gallery browses a chosen folder; Comic Page creation,
  manuscript guides, and ordered comic PNG export are available. Theme changes preview the main
  window, panels and canvas surround, with Cancel restoring prior colors and Apply persisting.
  Exact icon recoloring, native picker behavior, and operating system-specific typography still
  require the side-by-side pass.
- **Unified builds:** the same Avalonia project is built and tested by Windows/Linux CI. WinForms
  remains the reference; the cross-platform workflow does not publish a release. See
  [Avalonia packaging](AVALONIA-PACKAGING.md) for test build limits.

- **Studio motion and output:** Animation Timeline supports capture, timing, reordering,
  playback and GIF import/export; Timelapse records document edits and exports GIFs.
  Paper Preview is screen-only, QR placement uses the normal draft lifecycle, and
  CMYK export writes the flattened canvas to TIFF. Development builds use the same
  portable PNG QR generator as the reference; release previews may omit native GIF codecs.
- **Brushes and plugins:** Custom brush presets and tips can be imported, edited,
  persisted and exported. Manage Plugins lists local packages and stages enabled
  changes; install explicitly picks a folder and asks for consent before executing
  third-party code. Automatic plugin-folder drops and startup override switches are
  still separate items. Native pickers and real plugin binaries need a side-by-side audit.

## Required handoff for each row

Before implementation: record the Windows source and entry points; list the menu/toolbar
labels, icon mapping, shortcuts, default values, pointer/keyboard rules, pending vs. committed
state, selection/layer behavior and error/cancel paths. Then assign the bounded change with an
acceptance test for each applicable rule. A successful transfer, visible button, or shared engine
method alone is not behavioral parity. For GUI/platform differences use the actual target platform
or say exactly what was not tested.

## P0 accepted Windows flows: clipboard and drop

References: `App.cs` (`GrabSel`, `Copy`, `Paste`, startup/drop handlers),
`WorkspaceUi.cs` (`Cut`, paste dispatch, draft keys),
`CanvasEditUi.cs` (`PlaceBitmap`, `DropImages`, preview and manipulation),
`CanvasEdits.cs` (`ImageCanvasEdit`), `WindowsImageClipboard.cs`, `ImageResampling.cs`.

| Windows operation | Exact reference behavior and acceptance | Baseline |
|---|---|---|
| Copy / Copy Merged | Ctrl+C samples active layer, Ctrl+Shift+C samples composite. Crop to selection bounds and multiply alpha by coverage; no selection means whole image. Publish native bitmap and lossless PNG. No document or history change. | Partial: active layer and PNG exchange; no merged command |
| Cut | Ctrl+X copies active-layer pixels first. Erase only if clipboard write succeeds, using partial selection coverage; absent selection erases the whole active layer. One undo. | Partial: premature erase and requires selection |
| Paste | Ctrl+V starts active-layer placement at the clamped top-left of the visible image, at native size. Existing draft finishes first. No dirty/history/layer change before Finish. An active text input receives text paste instead. | Partial: baseline immediately commits to a centered new layer |
| Paste Into New Layer | Ctrl+Shift+V starts the same floating draft targeting a new layer created only at Finish. | Missing |
| Paste Into New Image | Ctrl+Alt+V opens a new tab named Pasted Image immediately at clipboard dimensions. No active document also uses a new tab. | Missing |
| Placement manipulation | Drag inside bounds to move; handles resize, crossing anchor flips; Shift retains aspect. Arrow nudges by 1 image pixel, Ctrl+arrow by 10. Outside clicks do not stamp or draw; pointer release ends manipulation only. | Missing |
| Placement controls | Finish/Enter commits one Place operation; Cancel/Escape leaves prior raster/layers/history unchanged. Picker uses Bicubic, Bilinear, Nearest neighbor. | Missing |
| Placement bounds and layer rules | Oversized input prompts Resize canvas / Keep size / Cancel. Expand resets origin and grows to placed bounds on commit, not before. Active-layer placement obeys the selection mask unless expanding; new-layer placement is not clipped. Commit preserves layer alpha behavior. | Missing |
| Local image drop | Drag starts without decoding. On release use the image-space pointer or (0,0) outside. With active document show New layer / Active layer / New image tab per input; standard image defaults New layer, ORA defaults New image tab. Cancel stops remaining files. No current doc opens tabs directly. | Partial: only new tabs; real Hyprland release still reported broken |
| ORA layer placement | Open intact layers in a new tab; if choosing layer destination, place the composite in the same pending edit as Paste. | Missing |
| Drop errors and other formats | Give a clear failure for unusable supplied files; retain the current document. Platform-only browser links aren't equivalent to uploaded pixels and must end cleanly without fetching. Original plugin-folder drop is a separate workflow, not image import. | Open: file manager/app payloads and source recovery on user's Hyprland; plugin folders missing |

## Live previews and confirmation flows

References: `App.cs` (`RunEffect`, `GradTool`, `LayerProps`, resize/canvas dialogs),
`WorkspaceUi.cs`, `CanvasEditUi.cs`, `CanvasEdits.cs`, `ThemeSettings.cs`,
`StudioProjects.cs`, `FontPreviewPicker.cs`. Check what Windows actually previews; a dialog
with OK is not by itself an instruction to invent a preview.

| Original surface | What changes before confirmation | Cancel/commit rule and Avalonia status |
|---|---|---|
| Regular parameterized Effects / Adjustments | Current defaults render to the main canvas on open, then live after ~33 ms debounce. Stale/cancelled renders must not replace current. OK enabled only after latest successful render. Selection and alpha lock respected. | Cancel restores pre-dialog image/history; OK one commit of previewed result. Main-canvas preview missing at baseline. Parameterless ordinary effects, Repeat, and quick defaults do not require confirmation. |
| Gradient | Dragged colors/handles, families, swapped colors, AA, Shift direction snapping, live composite and viewport changes. | Existing Avalonia overlay is partial; test exact Windows position, compositing, and finish/cancel. |
| Floating image (Paste, drop layer, Import From File, QR) | Native-size movable image; bounds and handles; resampling; clipping/composite; expanded canvas bounds can be previewed. | Finish once/Cancel unchanged. Baseline missing. The oversized-image decision only chooses the pending draft policy; it doesn't resize immediately. |
| Shapes and editable vectors | Current raster/vector draft, stroke/fill, handles/rotation or curve controls as applicable. | Do not touch layers/history before confirmation. Some Avalonia shapes preview; full shape list, editable vectors, and behavioral comparisons open. |
| Move Selection / Move Selected Pixels | Transform ants and, for pixels, the source removal/duplicated raster and transformed result; these are distinct previews. | Cancel returns original selection/source; Finish selection-only or pixel-edit history as appropriate. Missing. |
| Perspective Warp / Mesh Warp | Active-layer raster displacement and visible control points as the user drags. | Commit once; cancel restores original. Missing. |
| Text | Live canvas text, font look, caret, positioning and formatting; font picker displays samples. | Escape cancels and Enter commits; editable layers must remain editable and allow reopening. Missing. |
| Layer Properties (F4) | WinForms previews **blend changes** live on the composited canvas and layer row. Name, visibility, opacity are assigned at OK in this dialog. | Cancel restores original blend; OK commits full properties once. Avalonia has inline properties, not this dialog/contract. |
| Theme | Valid changes to each color or chosen preset restyle the owner, icons and dialog immediately. Invalid input prevents Apply/Export. | Cancel restores prior theme; Apply persists. Missing. |
| Animation Timeline | Selected frame or playback renders in its preview panel; timing edits affect playback. | Compare frame order, timing, canvas/export separately. Missing. |
| Brush collections, blend picker, palette and color editing | Swatch/previews are control-specific (brush stroke samples, blend mode icons, palette color chips); distinguish these from canvas previews. | Compare the original controls per panel. Built-in brush samples and palette swatches exist; full dialogs and formats remain partial. |
| New, Resize, Canvas Size, Save/Close, ruler setup and documented special-effect dialogs | No automatic canvas preview in the reviewed WinForms implementations; Resize updates the other dimension live when aspect lock is on. | Preserve original controls, result, and cancellation; do not call every confirmation a live raster preview. Check each special handler before assigning it. |

## Main menu and shell inventory

Reference for direct menus: `App.cs:1089–1150`; also check menus reconstructed dynamically in
`WorkspaceUi.cs`, `IllustrationUi.cs`, `StudioProjects.cs`, `PluginUi.cs` and
`EditTimelapse.cs`. Each semicolon-delimited item is a separate acceptance case.

| Area | Present / partial | Missing or still to compare |
|---|---|---|
| File | New; Open; Save; Save As; Close; Exit; startup file arguments; open as tabs; dirty close prompts | Windows dialog defaults and labels; exact codecs, filters, quality and metadata handling; multi-file order; Alt+F4; clipboard/drop workflows above |
| Edit | Undo; Redo; Erase Selection; Fill Selection; Select All; Deselect; Invert | Clipboard flows above; Color Range; Expand/Contract Selection; Fill/Erase Enclosed Areas; Selection Brush menu; command focus and modifier equivalence |
| View | Zoom In/Out; Best Fit; Actual Size; fit/zoom slider | Best Fit Ctrl+B and Actual Size Ctrl+0 differ; Pixel Grid Ctrl+` ; Show Workspace Panels F6; original theme editor/selector; Open Reference Image; drawing rulers and anchor commands |
| Image | Crop to Selection toolbar; Resize; Canvas Size; flips; rotations; Flatten | Crop menu and shortcut; WinForms shortcuts, aspect lock, anchor and resampling dialogs; selection preservation/round trip per transform |
| Layers | Add; Delete; Duplicate; Reorder; Merge Down; visibility/opacity/blend inline | Import From File; layer flips; F4 modal Layer Properties; explicit Windows shortcuts; Mesh Warp; Perspective Warp; illustration layer workflow below |
| Effects/Adjustments | Same built-in registry and category hierarchy; native-style modal parameters wired | Actual rendered effect parity per entry; repeat/repeat Ctrl+F, persistent last values, live preview, defaults via Shift+click/Enter, special dialogs, quick effect menu, plugin menu and adjustment shortcuts |
| Studio | Linux layout profiles and panel visibility are additional capabilities | Windows Animation Timeline; Local Artwork Gallery; Create Comic Page; Export Open Tabs as Comic Pages; Manuscript Guides; Paper Preview; Place QR Code; Export CMYK TIFF; Timelapse Record/Export |
| Automation | Existing Avalonia Unix-socket subset and MCP bridge | Windows UI Enable local MCP control; command-by-command behavior, error and permission defaults; compare `Automation.cs`, `StudioAutomation.cs`, `WorkflowAutomation.cs` with Avalonia dispatcher |
| Help | About | Original F1 shortcut, text and window behavior |
| Main window and panels | File/edit toolbar; tabs/overflow; two-column tools; Brushes / History / Layers / Colors panels; splitter and status bar | Right-click tab/actions, dirty and tab-preview details; dropdown/focus context; panel toggles/widths; exact tool and button order, tooltip/shortcut hints, enabled states, selected history layer icons and cursor/status presentation |

### Tools and options

Reference: `App.cs` `BuildTools`, `KeyMap`, `BuildUI`, `SetTool`, canvas and tools;
`PaintingTools.cs`, `StrokeRulers.cs`, `BrushStroke.cs`, `ToolOptions.cs`, `CanvasEdits.cs`.
For each tool compare left/right/middle button action, key cycling, tool-specific controls,
preview/finish/cancel, active layer, masks, alpha and one-step undo.

| Feature | Baseline |
|---|---|
| Rectangle Select; Ellipse Select; Lasso Select; Magic Wand | Present; compare modifier order, right-click, tolerance, contiguous/global, sampling, selection modes, transformed selections, and ant boundaries |
| Move Selected Pixels | Missing; compare move/duplicate via Ctrl, source removal, resize/flip, pending and undo |
| Move Selection | Missing; transformation must edit selection only, not dirty pixels |
| Zoom; Pan; Space drag; middle drag | Present; compare buttons, focus transfer/cancellation, bounds clamping and view history on both systems |
| Paint Bucket | Present; compare tolerance, contiguous/global, right color, opacity, selection coverage, and selected layer |
| Gradient | Partial; compare all families, shift snapping, handles, reverse colors, preview/commit, clipping and coverage |
| Paintbrush; Eraser; Pencil | Partial; brush-size/AA/opacity exist; compare every compositing mode, tip dynamics, stabilization, width curve, hardness, spacing and selection/layer behavior |
| Recolor; Pick Layer | Missing |
| Color Picker | Present; compare sample active/composite, right secondary sample, sampled alpha and shortcuts |
| Smudge Brush; Blur Brush; Liquify Push | Missing; Strength % and source sampling need original behavior |
| Lasso Fill; Lasso Eraser; Eraser Bucket; Selection Brush | Missing; compare fill region, modifiers, opacity and undo separately |
| Ruler Anchor | Missing; see ruler suite below |
| Clone Stamp | Missing; compare sampling-origin gesture, right/left roles and stroke clipping |
| Text | Missing; text draft, font picker/preview, alignment, opacity, outlines, letter/line spacing, vertical text, editability, IME, multiline and cancel |
| Line / Curve; Rectangle; Rounded Rectangle; Ellipse | Partial; compare presets, line controls/handles, resize, fill/stroke, width/AA, editable vector storage and reopening |
| Freeform Shape; Triangle; Diamond; Pentagon; Hexagon; Star; Octagon; Arrow; Cross | Missing |
| Trapezoid; Parallelogram; Right Triangle; Heptagon; Three-point Star; Four-point Star; Six-point Star | Missing |
| Notched Arrow; Pentagon Arrow; Chevron Arrow; Rectangular Callout; Rounded Callout; Ellipse Callout; Cloud Callout | Missing |
| Lightning Bolt; Check Mark; Multiply; Gear; Heart | Missing |

### Panels, dialogs and supporting workflows

| Surface / Windows source | Original commands and behavior to verify | Baseline gap |
|---|---|---|
| Brushes / `BrushBrowser.cs`, `BrushPresets.cs`, `BrushStroke.cs` | Digital illustration; Other brushes; Custom; presets and swatches; search local folder; import tip/preset; edit dynamics; export preset; brush tip/stroke behavior | Built-in groups present; custom library, editor, file workflows and full renderer behavior missing |
| Colors / `ColorPanel.cs`, `PaletteLibrary.cs` | Primary/secondary; swap; color wheel; RGBA and hex; opacity; default/professional/imported palettes; page; import/append/export; startup palette; add/replace/rename/remove; reset | Presets, import/append/export and paging present; compare per-command availability, opacity/RGBA and startup/editing controls |
| Layers / `IllustrationUi.cs` | Add/Edit Adjustment Layer; Edit Text/Vector Layer; Set/Remove Editable Effect; Clip to Below; Alpha Lock; create/offset/ungroup/move/show folder; Rasterize; Export Active/All Layers; Add Screentone; Pick Layer | Engine data not a UI implementation; commands missing |
| Rulers / `StrokeRulers.cs` | Configure ruler; set/move anchor; clear; all ruler modes and stroke snapping/projection, guides | Missing |
| Reference, artwork / `LocalCollectionUi.cs`, `StudioProjects.cs` | Open/close reference; browse local artwork; correct image scaling/placement and persistence | Missing |
| Timeline and timelapse / `StudioProjects.cs`, `EditTimelapse.cs`, `GifTimeline.cs` | Animation frames, timing, preview/playback, import/export, record edit snapshots and export timelapse | Shared pieces only; full UI and workflow missing |
| Comic, QR, CMYK / `StudioProjects.cs`, `CmykTiff.cs` | Page setup and guides, paper toggle, multipage export, preview/placement of QR, CMYK export settings | Missing |
| Third-party extensions / `PluginUi.cs`, `PluginHost.cs` | Discover, enable/disable, error reporting, per-plugin category and effect icons, manage dialog and intentional folder import | Host source linked; UI/activation not equivalent |
| Theme and drawing / `ThemeSettings.cs`, `WorkspaceUi.cs`, `EditorIcons*.cs` | Default Black, theme presets/custom colors/startup, repaint icons, symbol/alias mapping by effect and category, blend icons | Theme editing missing; original symbol mappings tracked separately from effect execution |
| Native platform | Native file selection, text input, drag/drop, clipboard and input focus; external data and clipboard busy, cancel and fallback behavior | OS integrations present in part; verify actual user platform separately from headless and virtual X11 |

## Final side-by-side release gate

Do not mark overall parity complete until there is a checked result for **every** original default
menu command, left-side tool and its options, dialog, and end-to-end workflow. The original
WinForms build is the reference; Linux usability changes and optional modular layouts are listed
separately. A working icon, source inspection, suite run, or startup screenshot is not alone a pass.

1. Build original WinForms on Windows and the Avalonia candidate on Linux from recorded revisions.
   Use the same fixtures, image dimensions, zoom, palette, device scale, tool settings, and input
   sequence for each comparison. Record OS, backend (native Wayland or X11), and versions.
2. Walk the toolbox in original order, including all shapes. For each tool check activation,
   shortcut, icons, options/defaults, supported pointer buttons/modifiers, preview, commit/cancel,
   actual output, selections and layers, and undo/redo. Hidden or placeholder actions are gaps.
3. Walk the same command inventory for workspace, menus, all effects, dialogs, editing, imports,
   export and round-trips. Exercise native file dialogs, clipboard, and drag sources on a real
   isolated desktop, not just a headless stand-in. Verify app state and exported pixels/metadata;
   use screenshots to capture layout or preview differences when relevant.
4. Record pass, intentional platform difference, regression, or not run per row with evidence.
   Fix regressions and rerun the changed case plus the surrounding workflow. Report any unverified
   rows or remaining differences explicitly; none silently count as parity.

## Recurring verification inventory

- For every built-in adjustment and effect, enumerate `Fx.Adjust` and `Fx.Effects` dynamically so
  additions are not missed. Check label, hierarchy, icon, defaults, configuration and cancel,
  live preview versus committed pixels, masks/undo and special handlers. The shared registry
  proves availability only, not identical dialog behavior or output. Preserve intentional icon
  aliases in the original artwork, rather than guessing icons from the category.
- Compare each advertised codec, Save As/Export/ORA behavior (including layered metadata) with a
  representative source and an independent readback; compare Windows-only features separately.
- For each automation command, compare discovery/schema, success/error conditions, user-facing
  outcome, layer/history changes, local path validation and server opt-in. MCP parity does not
  follow from matching tool names.
- Keep a screenshot pair for default workspace and relevant menu/dialog states; report visual,
  behavioral, and platform evidence separately. Do not mark the entire ledger verified from
  startup screenshots or passing a generic smoke suite.
