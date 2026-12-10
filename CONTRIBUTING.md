# Contributing to GMPDT

Build the editor and bridge using the [Windows build guide](docs/BUILD.md). Use a disposable document when testing MCP changes. Run `pwsh ./tests/McpSmoke.ps1` after rebuilding both executables.

For editor changes, include the exact clicks or MCP calls needed to reproduce the problem, the canvas size, and what happened before and after the fix. For renderer changes, verify a small transparent canvas as well as the reported size or effect. For MCP changes, update the schema in `Mcp/tools.json`, its tool reference and the smoke test together where relevant.

## Fast, focused editor tests

From the repo root with the .NET SDK version in `global.json` and PowerShell 7:

```powershell
./scripts/test-focused.ps1 -List
./scripts/test-focused.ps1 -Area brushes -Plan
./scripts/test-focused.ps1 -Area brushes
./scripts/test-focused.ps1 -Area selections,layers
./scripts/test-focused.ps1 -Class LayerVisibilityEyeTests -NoBuild
```

For a small fix, run the relevant test class. For changes that cross tools, run
the related areas together. The default still builds your current edits; use
`-NoBuild` only when the Release test binaries are already current and you want
to rerun them. A missing class or empty selection fails instead of silently
passing. Add new tests to the relevant area in the script if they should be
part of that quick check.

Use `./scripts/test-focused.ps1 -Area all` for the full development test suite.
GitHub Actions still runs the full development coverage on Windows and Linux;
portable codec, GPU and package checks remain separate candidate gates.

Keep pull requests focused. If you add code, images, brushes, palettes, icons, or dependencies, identify their source and applicable license. By submitting a contribution, you confirm you have the right to contribute it under the license for the affected component. Report vulnerabilities via [SECURITY.md](SECURITY.md).

Community participation follows the [code of conduct](CODE_OF_CONDUCT.md).
