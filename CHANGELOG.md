# Changelog

## Unified Windows and Linux release — 2026-12-08

[Release and downloads](https://github.com/lowonopsec/GMPDT-Open/releases/tag/unified-9b40302)

- One Avalonia editor for Windows x64 and Linux x64, packaged with the local MCP bridge, source, and checksums.
- Restored the familiar tool rail, effect icons, editable drafts, Studio workflows, and support for all 53 MCP commands.
- Preserved the original Windows version under `legacy-winforms`. The portable unified builds omit standard TIFF import and Save As; standalone CMYK TIFF export remains available.

## Original Windows launch — 2026-12-06

- Removed the embedded Help art and replaced fifteen built-in palettes with newly selected colors. Added notices for five retained MIT-licensed palettes.
- Windows releases use the installed .NET 10 Desktop Runtime and include single-file editor and MCP executables.
- Default Windows builds now use built-in Windows image codecs. The extended codec option remains available for private development. The publication audit records unresolved source and historical release rights.
- Added component licenses, contributor documentation, MCP setup and schema reference.
- Added Windows automation smoke tests and source-matched release packaging.

## Recent development builds

- New Image preserves entered dimensions when Windows rejects a canvas allocation.
- Large-canvas preview draws at viewport resolution and retries if a bitmap is temporarily locked.
- Normal raster edits update the affected compositing region and large undo history is bounded.
- Ctrl+V routes clipboard text to live text inputs. Denpa includes generators that work on transparent layers.

See [build releases](https://github.com/lowonopsec/GMPDT-Open/releases) for commit-specific history.
