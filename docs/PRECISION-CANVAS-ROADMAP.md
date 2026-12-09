# Main-canvas 16-bit migration

The [precision workspace](HIGH-BIT-DEPTH.md) edits actual 16-bit samples. It
does not make the main editor, its filters, or plug-ins 16-bit. This roadmap
keeps the two claims separate. Do not make 16-bit mode a label over a regular
8-bit document or silently round pixels for an unsupported operation.

Completed foundation: the precision workspace uses sparse, immutable 16-bit
tiles, bounded undo/redo, and a display-only projection. Stills and .gmp16
projects opened with the main **File → Open** are handed to that workspace
without reducing their depth. Native precision tabs share the main tab bar,
save/export commands, and Undo/Redo. Precision masks use their own exact
coverage and round-trip as editable layers in .gmp16. The ordinary canvas and its full tool
and filter catalog still use 8-bit documents.

| Stage | Work | Evidence required |
| --- | --- | --- |
| Backing pixels and history | Introduce an opt-in, tiled RGBA16 working raster. Keep the 8-bit default unchanged. Snapshot immutable tiles by revision instead of freezing a second canvas. Key compositor caches to precision revisions. | Adjacent sample codes such as 0x1234 and 0x1235, translucent alpha, and hidden RGB survive editing, undo/redo, and reload. Measure memory across multiple undo steps. |
| Canvas and compositor | Render a display-only preview off the 16-bit raster. Port layer opacity, visibility, compositing, masks and clipping without reading preview pixels back. Connect precision projects to normal tabs and the close/save/recovery flow. | On Windows and Linux, pan, zoom, toggle layers, ink through a mask, undo, save and reopen. Check exact sample values and that zoom does not change saved pixels. |
| Drawing and selection | Port brush pressure, dynamics, paint/erase, fills, transforms and selections to the 16-bit raster. State coverage precision and interpolation separately. | Test pressure, overlapping passes, feathered selection and rotation using independent alpha checks, plus real tablet/backend tests. Ensure legacy 8-bit brush fixtures still match. |
| Effects and color | Port one family at a time. Define tagged linear-light behavior and separate ICC-backed transforms from the current sRGB assumption. Disable unsupported commands explicitly. | Compare reference values for tone curves, blur edges, blend modes, soft proof and selections. Report which effects actually operate at 16-bit. |
| Interchange and extensions | Preserve precision project data and lossless export. The current 8-bit PSD path and ARGB32 plug-in ABI are not precision APIs. Provide explicit conversion or versioned precision APIs. | Independently decode outputs, keep unsupported files untouched, and verify older projects and plug-ins still behave on the ordinary canvas. |

Implementation seams: the bitmap in `src/Gmpdt.Drawing/Image.cs` is BGRA8888.
`Px`, `Layer`, `LState`, and `Document` in `Core.cs` assume that image/history
format. `BrushStroke.cs`, the raster effects and the ordinary view draw path
use 8-bit samples. `HighDepthPng` and `HighDepthProject` offer reference
16-bit operations and fixtures, not a main-editor backing-store replacement.

See the [FireAlpaca checklist](FIREALPACA-PARITY.md) for remaining verification.
