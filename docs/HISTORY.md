# Project history

GMPDT is a Windows raster graphics editor with a local Model Context Protocol (MCP) bridge and a .NET plugin SDK. This document records the project's development from private work through the public open-source release, and explains why the public repository begins with a source snapshot instead of the original commit history.

## At a glance

| Measure | Value |
| --- | --- |
| Development started | November 2026 (private) |
| First commit in the private repository | 2026-11-29 |
| Last commit before publication | 2026-12-06 |
| Private commits on `main` | 27 |
| Merge commits | 0 |
| Published private build releases | 22 |
| Private build tags (`build-<commit>`) | 22 |
| Public repository opened | 2026-12-06 |
| Public commits at opening | 2 |
| Public Windows releases at opening | 2 |
| MCP tools at public release | 53 |
| Editor license | GPL-3.0-or-later |
| MCP bridge, plugin SDK, starter license | MIT |

Dates are author-local (UTC-06:00). Private counts were verified on 2026-12-06 against the private repository's `main` branch and its GitHub release metadata. Public counts come from the GMPDT-Open repository.

## Private development, November-December 2026

Development began privately in November 2026. The private repository was initialized on 2026-11-29 with a consolidated import of the existing editor, not with a new-project scaffold. Its first commit contains 62 files and 18,002 inserted lines, including the editor UI, Direct3D 11 effect and gradient paths, the MCP bridge, and the plugin SDK and starter. Because the repository started from that import, work completed before 2026-11-29 has no commit-level record.

| Date | Commits | Published builds | Focus |
| --- | --- | --- | --- |
| 2026-11-29 | 9 | 8 | Initial import, GMPDT rename, Denpa effects, palettes, build automation |
| 2026-12-03 | 6 | 6 | Denpa fixes, Wired Skyline, font and blend previews, Glyph Mosaic, formats, live text |
| 2026-12-05 | 8 | 8 | Brushes, resampling, seasonal themes, transparency, clipboard, large-canvas performance |
| 2026-12-06 | 4 | - | Licensing, provenance, MCP verification, public launch preparation |
| **Total** | **27** | **22** | All phases |

### 2026-11-29: initial import and first build series

- The editor is imported under its PaintClone working name and renamed to GMPDT the same day.
- Build automation begins publishing Windows executables on main updates. The first two releases carry the PaintClone name; the rest of the day's releases carry GMPDT.
- The editor gains distinct icons and adjustable sidebars, along with experimental glitch effects.
- Twenty-six deterministic Denpa effects are added, each with a distinct icon.
- A professional palette library and chooser is added, and the README is expanded with feature and automation documentation.
- Nine commits produce eight published builds.

### 2026-12-03: effect fidelity, formats, and live text

- Denpa color reconstruction is fixed and large image resizes are accelerated.
- The Wired Skyline procedural power-line effect and the Glyph Mosaic effect are added.
- The font picker gains typeface previews, and layer blend modes gain live previews.
- Raster format support is expanded, live text rendering is aligned with committed pixels, and text drafts touching the canvas edge are handled.
- Six commits produce six published builds.

### 2026-12-05: brushes, transparency, and large-canvas performance

- Digital brushes are refreshed, image resampling and seasonal themes are added, and Denpa effects and render generators are reworked to operate on transparent layers.
- Ctrl+V routes clipboard text to focused inputs, and paste works directly in live text and edit controls.
- Large raster canvases are optimized: previews sample at viewport resolution, redraws defer when a bitmap is locked, allocation failures preserve entered dimensions, compositing is region-scoped, and undo history is bounded.
- Eight commits produce eight published builds, closing the private build series.

### 2026-12-06: licensing, provenance, and launch preparation

- Windows automation smoke tests wait for editor automation startup, and packaging notices read exact NuGet runtime versions.
- GPL-3.0-or-later and MIT licensing, third-party notices, issue and pull-request templates, CI workflows, MCP schema documentation, and smoke tests are prepared for publication.
- A provenance audit removes the embedded Help art, replaces fifteen palette selections that had undocumented redistribution terms, retains five MIT-licensed palettes with notices, and moves the extended Magick.NET codec set to an opt-in development profile. The release profile uses Windows image codecs.
- Four commits complete the private development line; the public repository opens the same day.

## Milestones by subsystem

### Editor

The editor was already substantial at the initial import: layered OpenRaster projects, customizable brushes, editable text and shapes, selections, blend modes, timelapse capture, and automation. Development continued with experimental glitch effects, the Denpa collection, the Wired Skyline and Glyph Mosaic generators, the palette library and chooser, typeface and blend-mode previews, expanded raster format support, and large-canvas performance work.

### GPU acceleration

Direct3D 11 paths for supported effects and gradient previews, with CPU fallbacks, were present at the initial import (`GpuEffects.cs`, `GpuGradient.cs`, and `EffectShaders.hlsl`) and remained part of the editor through the public release.

### MCP integration

The local stdio JSON-RPC 2.0 bridge was present at the initial import. It forwards requests over a same-user Windows named pipe to a running editor. Release preparation added MCP verification, schema documentation, and smoke tests. The public release exposes 53 tools for editing, inspection, export, and palette management.

### Plugin SDK

The .NET plugin SDK and starter were present at the initial import. Plugins add effects that appear in both the editor and MCP. The SDK and starter are MIT-licensed and distributed as independent projects; the editor remains GPL-3.0-or-later.

### Public release preparation

The launch work established the component licensing split, the provenance record, and the release profile. The Windows package uses the installed .NET 10 Desktop Runtime and Windows image codecs, ships single-file editor and MCP executables with a source-matched archive and notices, and is verified by Windows CI. See [provenance and licensing](LICENSING.md) and [build and release](BUILD.md) for the current rules.

## Public release, 2026-12-06

GMPDT-Open was created as a new repository with two commits: the reviewed source snapshot and a CI adjustment that verifies framework-dependent output after runner restore. Two commit-tagged Windows x64 releases were published at launch, built from the snapshot. The repository includes Windows verification and release workflows, contributor documentation, MCP setup and schema references, and the GPL/MIT license split. Public development continues from this snapshot.

## Why the public history begins with a snapshot

The public repository intentionally does not import the private commit history. Some historical commits and Windows release archives contained material whose redistribution terms were not documented, including third-party Help art and palette data. Rewriting that history or republishing those binaries would carry the same ambiguity, so the public repository starts from reviewed source with documented licensing. The private development archive and its historical builds are retained but are not part of this distribution. See [provenance and licensing](LICENSING.md) for the component record.

## Verification notes

- Private commit count: 27 on `main`, distributed as 9 commits on 2026-11-29, 6 on 2026-12-03, 8 on 2026-12-05, and 4 on 2026-12-06.
- Private tags: 22, all named `build-<commit>`.
- Private releases: 22 published, non-draft GitHub releases between 2026-11-29 and 2026-12-05 (author-local dates).
- Public repository at opening: 2 commits and 2 published Windows releases on 2026-12-06.
- MCP tool count: 53 entries in `Mcp/tools.json`.
