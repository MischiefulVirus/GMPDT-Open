# GMPDT

GMPDT is a Windows raster graphics editor with a local [Model Context Protocol](https://modelcontextprotocol.io/) bridge. Paint by hand or let an MCP client create canvases, edit layers, run effects, inspect pixels, and export artwork through the same editor. The .NET plugin SDK lets developers add effects that appear in the editor and in MCP.

[![Windows verification](https://github.com/MischiefulVirus/GMPDT-Open/actions/workflows/windows-ci.yml/badge.svg)](https://github.com/MischiefulVirus/GMPDT-Open/actions/workflows/windows-ci.yml)
[![Windows release](https://github.com/MischiefulVirus/GMPDT-Open/actions/workflows/windows-release.yml/badge.svg)](https://github.com/MischiefulVirus/GMPDT-Open/actions/workflows/windows-release.yml)

- Paint with customizable brushes, editable text and shapes, selections, blend modes, and layered OpenRaster projects.
- Use Direct3D 11 acceleration for supported effects and gradient previews, with CPU fallbacks. Try procedural filters, glitch effects, dithering, and the Denpa collection.
- Use 53 MCP tools for editing, inspection, export, and palette management. Build custom filters or generators with the plugin SDK.
- [Read the editor guide](docs/PAINTCLONE-GUIDE.md) or browse the [full feature reference](docs/REFERENCE.md).

## Linux build

The `linux-port` branch contains a native Linux editor (Avalonia + SkiaSharp, no Wine or GDI+). It
builds from the same engine sources and includes a headless UI test suite and MCP automation over a
Unix domain socket. See [Linux port notes](docs/LINUX-PORT.md) for architecture, verified features,
build commands and current limitations.

## Install on Windows

Install Microsoft's [Windows x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) version 10.0.15 or later. Download **GMPDT-win-x64.zip** from [GitHub Releases](https://github.com/MischiefulVirus/GMPDT-Open/releases) and extract it. Run `GMPDT.exe`. The ZIP includes `GMPDT.Mcp.exe` and a plugin starter. The standalone `GMPDT.exe` asset runs the editor. See each release's checksums and matching source archive.

The Windows release supports OpenRaster, PNG, JPEG, BMP, GIF, and TIFF. Local development builds can use the extended codec profile. See [build and codec options](docs/BUILD.md).

## Connect an MCP client

1. Start GMPDT and enable **Automation → Enable local MCP control**.
2. Configure your client to launch the absolute path to `GMPDT.Mcp.exe` as a local stdio server.
3. Call `get_state` before editing. Start with a scratch image and export to an explicit local path.

For Qoder IDE, open **Settings → MCP → My Servers → Add** and use the following configuration. Open a project and use Agent mode. [Qoder MCP documentation](https://docs.qoder.com/user-guide/chat/model-context-protocol)

```json
{
  "mcpServers": {
    "gmpdt": {
      "command": "C:\\Tools\\GMPDT\\GMPDT.Mcp.exe",
      "args": []
    }
  }
}
```

Try asking an agent to create a scratch canvas, draw a gradient on a new layer, show a preview, and export a PNG to a path you specify. Or ask it to list Denpa effects, apply one to a duplicate layer, and sample the result. [Connection details and tool reference](docs/MCP.md)

## Build and contribute

On Windows with the .NET 10 SDK and PowerShell 7, run:

```powershell
dotnet restore PaintClone.csproj --locked-mode
dotnet restore Mcp/PaintClone.Mcp.csproj --locked-mode
dotnet build PaintClone.csproj -c Release --no-restore
dotnet build Mcp/PaintClone.Mcp.csproj -c Release --no-restore
pwsh ./tests/McpSmoke.ps1
```

See the [build and release guide](docs/BUILD.md), [plugin SDK guide](docs/PAINTCLONE-PLUGIN-SDK.md), [contribution guide](CONTRIBUTING.md), and [roadmap](ROADMAP.md).

## Project history

Development began privately in November 2026. The private development repository's first commit, on November 29, 2026, was a consolidated import of an existing 62-file, 18,002-line codebase that already included the editor, the Direct3D 11 acceleration paths, the local MCP bridge, and the .NET plugin SDK and starter. The private repository went on to record 27 commits and 22 published Windows build releases between November 29 and December 6, 2026, covering the PaintClone-to-GMPDT rename, the Denpa effect collection, palette and brush systems, live text and blend-mode work, large-canvas performance, and release preparation.

This public repository opened on December 6, 2026 as a reviewed source snapshot rather than an import of the private commit history. Some historical commits and build artifacts contained material whose redistribution terms were not documented, so the snapshot retains the first-party source and properly licensed components only. Public development continues here; the historical development archive is not part of this distribution. See [Project history](docs/HISTORY.md) for the detailed timeline and [provenance and licensing](docs/LICENSING.md) for component boundaries.

## License

GMPDT's first-party editor source is **GPL-3.0-or-later**. The standalone MCP bridge, plugin SDK, and starter code are **MIT**. See [provenance and licensing](docs/LICENSING.md), the [GPL text](LICENSE), and the [MIT text](Mcp/LICENSE).
