# Unified GMPDT release candidate

The same Avalonia project (`src/Gmpdt.Desktop/Gmpdt.Desktop.csproj`) builds for Windows x64
and Linux x64. Install the **.NET 10 Runtime (10.0.15 or later)** for your platform. The packages do not require
the Windows Desktop Runtime or the .NET SDK. Fully extract the archive before launching.

- **Windows:** run `GMPDT.exe`; the MCP bridge is in `mcp/GMPDT.Mcp.exe`.
- **Linux:** run `./GMPDT`; the MCP bridge is in `mcp/GMPDT.Mcp`. The default backend is
  selected by Avalonia. Opt into native Wayland with `GMPDT_BACKEND=wayland ./GMPDT` inside
  an active Wayland session. If the runtime was installed in `~/.dotnet` instead of system-wide,
  use `DOTNET_ROOT="$HOME/.dotnet" ./GMPDT`. Linux needs standard native display, graphics and font libraries.

The published launchers use the same managed DLL, whose internal name is currently
`GMPDT.Linux.dll` on both platforms. Leave the bundled files alongside the launchers.

## Candidate gate and handoff

The **Unified GMPDT Windows and Linux** workflow produces two independently tested packages
from the same commit, with build provenance, dependency notices, a matching source archive,
and SHA-256 checksums. There is no automatic upload to a public GitHub Release. For a public
release, review both successful jobs and compare the two embedded commit identifiers,
assemble one set of downloads from those outputs, verify checksums, then create and review
the release draft. Never change a checksum without rebuilding the relevant package.

The in-app updater expects stable releases in the official repository using
`unified-<short commit>`, with the tag pointing to the exact commit recorded in
`BUILD-INFO.txt`. Keep `GMPDT-win-x64.zip`, `GMPDT-linux-x64.tar.gz`, and
`SHA256SUMS.txt` under their standard names; checksums must match the uploaded
archives. Publish a newer stable release rather than reusing an existing tag.

The packages use a portable profile built with `-p:EnableMagickCodecs=false`, not a modified
developer publish with files removed. PNG, JPEG, BMP, WebP, GIF and OpenRaster workflows use
built-in codecs; some operations are import-only. The standalone CMYK TIFF export is
independent. General TIFF and optional developer-format imports are not part of this
distribution. A green package smoke verifies the extracted editor and actual MCP bridge on
both hosted platforms, not full native dialog, clipboard, drag-and-drop or visual parity.

WinForms reference: [legacy source](https://github.com/lowonopsec/GMPDT-Open/tree/legacy-winforms)
and [legacy Windows downloads](https://github.com/lowonopsec/GMPDT-Open/releases/tag/build-6a6e8a2d6cba796b1b03de12ba4a1b535f9f2cde).
Existing releases and history are retained; the legacy Windows-only workflow no longer
drafts releases on a push to main.

See also [MCP setup](MCP.md), [licensing](LICENSING.md), and the [parity ledger](WINFORMS-PARITY.md).
