# GMPDT

GMPDT is a raster graphics editor for Windows and Linux. Both platforms use the
same Avalonia editor, canvas, effects, and document engine. Work by hand or use
the local [Model Context Protocol](https://modelcontextprotocol.io/) bridge to
create canvases, edit layers, run effects, inspect pixels, and export artwork.

[![Unified Windows and Linux checks](https://github.com/lowonopsec/GMPDT-Open/actions/workflows/avalonia-cross-platform.yml/badge.svg)](https://github.com/lowonopsec/GMPDT-Open/actions/workflows/avalonia-cross-platform.yml)

- Paint with customizable brushes, editable text and shapes, selections, blend modes, and OpenRaster layers.
- Use procedural filters, glitch effects, dithering, timeline animation, and 53 local MCP commands.
- Build custom effects with the .NET plugin SDK. See the [editor guide](docs/PAINTCLONE-GUIDE.md) and [feature reference](docs/REFERENCE.md).

## Downloads

Choose the Windows or Linux x64 archive from an [official unified release](https://github.com/lowonopsec/GMPDT-Open/releases)
when available. Until then, Windows and Linux release candidates are available through
the [unified workflow](https://github.com/lowonopsec/GMPDT-Open/actions/workflows/avalonia-cross-platform.yml).
Install the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for your platform and
fully extract the archive. Launch `GMPDT.exe` on Windows or `./GMPDT` on Linux.
The same archive contains the bridge in `mcp/`. See [packaging and supported formats](docs/AVALONIA-PACKAGING.md).

The original Windows-only WinForms editor is preserved as [legacy source](https://github.com/lowonopsec/GMPDT-Open/tree/legacy-winforms)
and [legacy downloads](https://github.com/lowonopsec/GMPDT-Open/releases/tag/build-6a6e8a2d6cba796b1b03de12ba4a1b535f9f2cde).
Those are separate from the unified application and the original source remains in this repository.

## Connect an MCP client

1. Start GMPDT and enable **Automation → Enable local MCP control**.
2. Configure your client to launch the packaged bridge (`mcp/GMPDT.Mcp.exe` on Windows or `mcp/GMPDT.Mcp` on Linux) by absolute path. Pass the editor's explicit PID with `--pid`.
3. Call `get_state` before editing. Start with a scratch image and export to an explicit local path.

For Qoder IDE, open **Settings → MCP → My Servers → Add** and use the following configuration. Open a project and use Agent mode. [Qoder MCP documentation](https://docs.qoder.com/user-guide/chat/model-context-protocol)

```json
{
  "mcpServers": {
    "gmpdt": {
      "command": "C:\\Tools\\GMPDT\\mcp\\GMPDT.Mcp.exe",
      "args": ["--pid", "12345"]
    }
  }
}
```

Replace `12345` with the editor's process ID. Try asking an agent to create a scratch canvas, draw a gradient on a new layer, show a preview, and export a PNG to a path you specify. Or ask it to list Denpa effects, apply one to a duplicate layer, and sample the result. [Connection details and tool reference](docs/MCP.md)

## Build and contribute

With the .NET 10 SDK installed, from the repository root:

```sh
dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release
dotnet build src/Gmpdt.Desktop/Gmpdt.Desktop.csproj -c Release
```

See [packaging](docs/AVALONIA-PACKAGING.md), [contributing](CONTRIBUTING.md), and
[building the legacy version](docs/BUILD.md).

## Project history

Development began privately in November 2026. The private development repository's first commit, on November 29, 2026, was a consolidated import of an existing 62-file, 18,002-line codebase that already included the editor, the Direct3D 11 acceleration paths, the local MCP bridge, and the .NET plugin SDK and starter. The private repository went on to record 27 commits and 22 published Windows build releases between November 29 and December 6, 2026, covering the PaintClone-to-GMPDT rename, the Denpa effect collection, palette and brush systems, live text and blend-mode work, large-canvas performance, and release preparation.

This public repository opened on December 6, 2026 as a reviewed source snapshot rather than an import of the private commit history. Some historical commits and build artifacts contained material whose redistribution terms were not documented, so the snapshot retains the first-party source and properly licensed components only. Public development continues here; the historical development archive is not part of this distribution. See [Project history](docs/HISTORY.md) for the detailed timeline and [provenance and licensing](docs/LICENSING.md) for component boundaries.

## License

GMPDT's first-party editor source is **GPL-3.0-or-later**. The standalone MCP bridge, plugin SDK, and starter code are **MIT**. See [provenance and licensing](docs/LICENSING.md), the [GPL text](LICENSE), and the [MIT text](Mcp/LICENSE).
