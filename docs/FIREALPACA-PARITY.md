# FireAlpaca feature parity checklist

**Baseline:** FireAlpaca Free **2.16.4** (official download history, 2026-11-16)
and FireAlpaca SE **3.0** (publisher's edition comparison). This tracks
GMPDT's released work and earlier branch checkpoints. Source and package tests do not
establish feature parity with either edition.
GMPDT uses original code, artwork and formats. Do not copy or redistribute
FireAlpaca brushes or templates. Being able to get a similar result is separate
from opening FireAlpaca's native documents or running its scripts.

**Status:** **Available** = a documented GMPDT workflow with source or test
evidence, not an exact behavior match. **Partial** = present with a known
difference or unverified platform/workflow. **Gap** = no matching workflow
verified. **Pending** = being developed, not credited until integrated and
tested. An available row can still have specific acceptance checks outstanding.

## Release and test checkpoints

| GMPDT snapshot | What the evidence covers |
| --- | --- |
| [`4e2e3d1` public unified Windows/Linux release](https://github.com/lowonopsec/GMPDT-Open/releases/tag/unified-4e2e3d1) | Shipped the illustration tools and faster effects. The [candidate checks](https://github.com/lowonopsec/GMPDT-Open/actions/runs/48241269693) passed on Windows and Linux, including extracted package smoke tests. Physical GPU checks were on Linux only; physical tablet parity remains unverified. See [latest downloads](https://github.com/lowonopsec/GMPDT-Open/releases/latest). |
| [`9b40302` earlier public unified release](https://github.com/lowonopsec/GMPDT-Open/releases/tag/unified-9b40302) | Historical release checkpoint; not the latest package. |
| [`4ef6508` branch candidate](https://github.com/lowonopsec/GMPDT-Open/actions/runs/48231654971) | Hosted Windows x64 and Linux x64 passed the development-codec and exact portable-profile tests, and smoke tests of the extracted application and MCP bridge packages. These are test artifacts, not a public release. |
| `b5a0e48` branch candidate | Local Linux headless run: 706 tests passed. This adds group clipping, gradients, viewport controls, brush presets, geometry, and selection-aware effects to the precision tab. No hosted result was recorded for this exact commit at this checkpoint. |
| Bucket, polygon, smudge and effect-preview checkpoint | 734 local Linux headless tests passed. Hosted Windows/Linux portable tests and package smoke run after branch publication. Earlier packages do not contain this work. |

## Brushes and input

| Reference workflow | GMPDT baseline and gaps | Acceptance in GMPDT |
| --- | --- | --- |
| Free/SE: pen, airbrush, outline nib, steadying, adjustable stroke ends, and live brush preview [1] [3] [4] | **Partial.** Brush Lab preview/test pad, flow, stabilization, pressure overrides, start/end taper and outlines. The follow-up adds pause-triggered ink pooling for dry round strokes. It does not work with wet carry, complex tips, or overlays. Hand-lettering postprocessing remains a separate gap. | Edit a preset; compare live preview and a canvas stroke using the same points. Check dots, short flicks, varying speed, endpoint taper, and an unmodified old preset. If claiming equivalent postprocessing, show dwell pooling and variable width with explicit settings. |
| Free/SE: graphics tablet pressure [4] [8] | **Partial.** Synthetic pen events exercised size/opacity, including in the precision tab. A physical tablet was not used. Native Wayland pressure, tilt and pen-button mapping are not established. | Verify a physical Windows tablet and at least one Linux tablet with backend recorded (X11/XWayland; native Wayland separately). Confirm light/hard pressure, a mouse at full output, and input recovery after undo and changing tools. |
| Free/SE: bitmap/tinted/colored tips, multiple materials, scatter, jitter and repeating pattern. SE: SVG path, stipple and textures [3] [5] | **Available/Partial.** Colored/tinted multi-tip stamps, seeded hue jitter, non-overlap stipple, imported paper textures and restricted single-path SVG with a raster fallback. Per-stroke vs per-dab randomization and a separate particle-size/strength response have not been matched feature by feature. | Draw repeated strokes with identical samples and seed; confirm stable pack round-trip, center spacing without mark overlap, vector tip at two sizes, and old presets still rendering as before. |
| Free/SE: Roller/Ribbon, including single-run and selectable material order [5] | **Available/Partial.** Arc-length ribbon supports repeating the first tip, cycling all tips, draw-once, and seeded ordering/hue. It remains a dedicated ribbon mode and ignores ordinary dab flow, scatter, angle, stipple, and pigment carry; stretch-mode parity is not established. | Draw short and long curves with distinct tiles. Verify fixed order, reproducible random order, a single-run mode and continuity after a bend. |
| Free/SE: watercolor mixing and complement, watercolor bitmap/scatter variants, mix-only and all-layers eraser. SE: richer watercolor [3] [5] | **Partial.** Wet carry independently controls pickup, replenishment, fresh paint load, and dilution. Zero fresh paint load provides a paintless mixing workflow. It samples base dabs on the current layer, not overlay/ribbon paths. All-layers eraser affects eligible visible unlocked raster layers in one action, not masks, live objects, adjustments, or hidden/locked layers. More advanced bleeding and reference brush tests remain open. | Cross a pair of colored swatches and continue onto transparent paper. Vary pickup alone, then replenishment alone. Verify persistence and preview, and that a mix-only stroke deposits no foreground pigment. For through-layer erasing, test locked/hidden layers and one-step undo. |
| SE: three simultaneously composited brush passes with clipping and masks; configurable brush responses [3] [8] | **Partial.** Up to three passes with independent overlay image/SVG tips, texture, spacing, blend, base clipping, and keep/cut masks for earlier passes. Pressure/speed response curves for size/opacity/spacing exist. This is not a nested preset stack; stipple aligns overlays to accepted base dabs, and only the base carries wet pigment. | Use three differently shaped/tinted passes with separate spacing/texture, then verify independent settings survive a pack round-trip, masked/clipped results differ intentionally, preview equals live output, and Ctrl+Z removes all passes. |
| Free/SE: local custom brush tools, authorable script brushes and brush catalog [5] [6] [9] | **Partial.** Groups, favorite sizes, local catalog search and preset exchange. Brush Lab edits bounded, deterministic formulas for size, opacity, spacing, angle and hue with validation and preview. Formulas don't support arbitrary drawing calls/Lua/BS/MDB; FireAlpaca's store and content are not bundled. | Author, preview and save a procedural preset; reload and reproduce a fixed-seed stroke in a fresh editor. Verify invalid expressions fail safely and data-only packs do not execute code. For catalog parity, test an original licensed catalog with category/search/install and offline failure behavior. |

GMPDT references: [Brush Lab](BRUSH-LAB.md), [brush roadmap](BRUSH-ROADMAP.md),
[advanced studio](STUDIO-ADVANCED.md), and [brush recipes](user-guide/brushes-and-inking.md).
Tests on this baseline include `BrushLabTests`, `AdvancedBrushEngineTests`,
`BrushCurveSvgTests` and `RibbonBrushTests`.

## Layers, selection, and guides

| Reference workflow | GMPDT baseline and gaps | Acceptance in GMPDT |
| --- | --- | --- |
| Free/SE: visibility, alpha protection, clipping, folders, blend modes, and active-layer solo [4] [7] [11] | **Available/Partial.** Common layer controls and solo view exist. The layer eye now has its own visibility action without changing the active row. Exact blend and nested-group equivalence has not been compared across the full catalogs. | Toggle the eye on a nonactive raster row and a folder, then with multiple rows selected. Check only the targeted visibility changes, selection stays put, the icon/preview refresh, and undo/redo and save/reopen work. Verify keyboard action where exposed. Compare clipping, alpha lock, and nested blend cases with reference fixtures. |
| Free/SE: compact single-color 1-bit and 8-bit ink layers, clipped mask and stencil layer types [7] | **Partial.** Packed 1-bit or 8-bit single-color coverage is stored in committed ink history and ORA. Live rendering/painting currently projects that coverage to a regular bitmap, so equivalent active memory savings are not claimed. Ordinary editable layer masks coexist with separate compact clipped Mask and Stencil rows. A Mask removes where painted; a Stencil keeps where painted. Tests cover paint, eye bypass, editable ORA, and a clear layered-PSD rejection. Native FireAlpaca file and pixel equivalence are not claimed. | Store 1-bit alpha as two values and 8-bit alpha in one channel, separately from the chosen layer color. Recolor without rewriting alpha; prove on-disk and in-memory representation, binary non-AA edges, editing history, clipping/stencil semantics, and round-trip. |
| SE: editable layer masks and Liquify [2] [7] [11] | **Available/Partial.** ORA supports editable raster masks in GMPDT. Liquify push, expand, contract and rotate exist. This does not establish mask semantics on every layer type or every SE Liquify option. | Mask without destroying source pixels, toggle/paint/reveal and reopen. Test each deformation with selection and alpha lock, then undo and compare source pixels. Test incompatible layer types explicitly. |
| Free/SE: reference sampling, wand/bucket gap behavior, lasso fill, selection pen, free and mesh transform [11] [12] | **Available/Partial.** Named active-layer/folder sampling, gap closing, lasso fill/erase, selection brush and common transforms exist. Mesh Warp offers independent 2–8 knot columns and rows and a [selection-only scope](MESH-WARP.md) that preserves unselected pixels and attached masks. Knot symmetry, selectable interpolation and FireAlpaca’s exact selected-area behavior are not established. | Sample a masked reference group without editing it. Verify fill through gaps at different widths, selection add/subtract, whole-layer and selected-only warps, undo, configurable mesh density, and interpolation with transparency. |
| Free/SE: parallel, circle, radial, perspective, curve/grid snap, reusable settings and brush symmetry [13] [16] | **Available/Partial.** GMPDT has straight/orthogonal guides, vanishing points, ruler-driven symmetry and Bézier snapping. The Bézier and single perspective box are tab-local. The separate Perspective Scene adds a shared camera for up to 16 independently transformed boxes and planes, with named presets and camera-only recall. It is wireframe-only, not editable mesh or native FireAlpaca format. The follow-up adds actual Tile and Half-drop rulers and a read-only repeat checker. Translated strokes clip at the canvas edge, and the image drag-in pattern layers described in 2.16.4 are distinct and not implemented by the checker. | Draw against each constrained guide; persist and reopen reusable curved/3D settings if claimed. Add two boxes and a plane with separate object transforms and recall a camera before counting 3D scene workflow. Check tile and half-drop spacing, a replica crossing a guide without jumping, and pixel continuity in the non-editing repeat preview. |

GMPDT references: [illustration workflows](ILLUSTRATION-WORKFLOWS.md),
[advanced studio](STUDIO-ADVANCED.md), and [layers guide](user-guide/layers-and-effects.md).
Related tests include `LayerToolsParityTests`, `LayerMaskTests`,
`LayerMultiSelectionTests`, and `AutomationLayerStudioParityTests`.

## Projects, effects, and precision

| Reference workflow | GMPDT baseline and gaps | Acceptance in GMPDT |
| --- | --- | --- |
| Free/SE: onion-skin animation and separate timelapse [8] [14] | **Available/Partial.** Editable cels in GMPDT projects, playback, tinted neighboring and first-frame ghosts, optional white removal, GIF/APNG interchange and separate timelapse. Exact luminance/opacity modes and keyboard behavior should be compared rather than inferred from playback. | Edit two layered cels, reopen, preview both neighbors and a held background, and independently decode exported GIF/APNG and timings. Verify whether each onion mode changes pixels without altering saved cel data. |
| Free/SE: comic frames/templates; SE: ordered multi-file projects [1] [2] [8] [11] [15] | **Partial.** Templates, ordered projects, cover spreads, numbered exports and DPI-tagged crops. Newly created rectangular panels can be resized, added and removed with geometry saved in ORA/comic projects. They are editable outlines, not live panel clipping masks; arbitrary linked files/variants and the publisher's templates are not matched. | Reorder and reopen a multi-page project, preserve page layers and cover dimensions, export and decode trim/bleed at correct DPI. Edit panel geometry after creation without altering the art. Separate verification is needed for actual clipped panels and independent linked page files/variants. |
| Free/SE: conventional filters and illustrative effects; SE: MFG authoring and filter variants [1] [10] | **Partial/Gap.** Existing effects cover many related workflows. Additions cover radial chromatic aberration, concentric blur, radial streak blur, spiral speed lines, and adjustable stair-edge anti-aliasing. Pixel-identical FireAlpaca MLAA is not claimed. Japanese pattern families, watercolor-specific output, sea-urchin lines, and exact per-filter controls still need their own checks. The original Custom Pixel Filter provides bounded local RGBA formulas with editable parameters and undo in the ordinary editor; it runs on the CPU, not MFG or a user-authored GPU backend. This does not cover the later precision-tab effect previews. | Inventory each advertised effect, compare masks/alpha/selection, parameters and output using reusable reference test images. Author one bounded user filter without building a platform binary, preview and undo it on both platforms, verify backend fallback and resource/error handling, and publish a safe original example. |
| Free/SE: color profiles, soft proof, PSD. SE: 16-bit/channel editing and gamma correction [2] [8] [15] | **Partial.** Native precision tabs store and edit real 16-bit samples for layers, paint/erase, masks, rectangular selections and a subset of adjustments. The branch candidates also test synthetic pen pressure, texture opacity, PNG export, and editable `.gmp16` files. The local `b5a0e48` checkpoint adds selection-aware effects, gradients, group clipping, and geometry that keeps masks aligned. The ordinary editor, most filters, and layered PSD interchange still use 8-bit data. Precision tabs support optional linear-light sRGB, not arbitrary ICC working spaces or full 16-bit filter coverage. CMYK soft proof and flattened ICC-tagged CMYK PSD require optional Little CMS; Windows native conversion needs independent evidence. | Create/open a layered 16-bit test gradient whose neighboring samples differ by one 16-bit code. Paint, blend, adjust, undo/redo, save/reopen and export; verify preserved precision through independent decode and known gamma-correct reference values. Exercise portable Windows and Linux profile handling explicitly. |
| SE: threaded editing, differential saves and background recovery [2] [8] | **Partial/Gap.** Differential recovery retains a complete ORA base and publishes a bounded changed-layer sidecar. A three-layer fixture verified less than half the full write for one changed layer and under 4 KiB for a metadata-only edit. Ordinary File → Save remains a full export and large-canvas interactivity benchmarks are still open. | Measure input latency, peak memory and save-time impact for a defined large multi-layer project. Demonstrate a bounded recovered version after interruption and that differential saving actually writes less than a full snapshot. |
| Free/SE: rearrange panels, palette/history, separate references and navigators; SE: dark UI [2] [4] [11] | **Available/Partial.** GMPDT has theme support, named workspace layouts, independent floating History/Layers/Colors, recent colors, reference board and a canvas viewer. Not all controls float/dock, and multiple reference file/session handling needs comparison. | Float/re-dock and restore layouts on Windows and Linux; display multiple reference images and pick color without editing the working canvas. Verify no data loss when changing document tabs or closing a reference. |

GMPDT references: [edit and effect reference](REFERENCE.md), [animation and print guide](user-guide/animation-comics-print.md),
[PSD support](LAYERED-PSD.md), [print profiles](PRINT-PROFILES.md),
[precision limits](HIGH-BIT-DEPTH.md), [motion filters](ILLUSTRATION-MOTION-FILTERS.md), [compact ink layers](MONOCHROME-INK.md),
and [recovery](RECOVERY.md).

## Merge gate

1. Resolve each functional **Gap/Pending** row and explicitly close each
   **Partial** discrepancy against its acceptance check. Marketing, license
   terms and someone else's artwork are not parity features; alternate formats
   and limits must be documented rather than presented as native compatibility.
2. Pin exact reference builds, GMPDT commit, OS/backend and original fixture for
   each check. Record side-by-side screenshots or short captures for UI
   workflows, and independent pixel/metadata checks for file formats and filters.
   Test tablet pressure with hardware in addition to automated input.
3. Pass the full headless suite, the exact portable-profile tests, and smoke
   tests of the unpacked Windows and Linux packages and their local MCP bridge
   on the **same** candidate commit. The hosted result for `4ef6508` and
   local result for `b5a0e48` cannot be combined to clear this gate for the
   later candidate; a passing package is not feature parity.
4. Refresh the illustrated user guide with tested menu paths and sample files.
   Keep `main` unchanged until the parity gate is met. Do not present this checklist
   or a successful branch package as a release.

[1]: https://firealpaca.com/en/
[2]: https://firealpaca.com/fase/faq/
[3]: https://firealpaca.com/fase/brush/
[4]: https://firealpaca.net/manual/window/about-windows/
[5]: https://firealpaca.net/manual/brush/brush-classification/
[6]: https://firealpaca.net/manual/menu/brush/
[7]: https://firealpaca.net/manual/layer/layer-types/
[8]: https://store.steampowered.com/app/458750/
[9]: https://firealpaca.com/material/
[10]: https://firealpaca.com/fase/filter/
[11]: https://firealpaca.net/manual/tool/tool-usage/
[12]: https://firealpaca.net/manual/menu/select/
[13]: https://firealpaca.net/manual/snap-symmetry/snap-usage/
[14]: https://firealpaca.net/manual/menu/animation/
[15]: https://www.firealpaca.com/en/download/
[16]: https://firealpaca.net/manual/snap-symmetry/symmetry-usage/
