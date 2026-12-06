# Contributing to GMPDT

Build the editor and bridge using the [Windows build guide](docs/BUILD.md). Use a disposable document when testing MCP changes. Run `pwsh ./tests/McpSmoke.ps1` after rebuilding both executables.

For editor changes, include the exact clicks or MCP calls needed to reproduce the problem, the canvas size, and what happened before and after the fix. For renderer changes, verify a small transparent canvas as well as the reported size or effect. For MCP changes, update the schema in `Mcp/tools.json`, its tool reference and the smoke test together where relevant.

Keep pull requests focused. If you add code, images, brushes, palettes, icons, or dependencies, identify their source and applicable license. By submitting a contribution, you confirm you have the right to contribute it under the license for the affected component. Report vulnerabilities via [SECURITY.md](SECURITY.md).

Community participation follows the [code of conduct](CODE_OF_CONDUCT.md).
