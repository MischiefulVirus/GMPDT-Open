# Windows build and release

Use Windows x64, PowerShell 7, Git, and the .NET SDK specified by [global.json](../global.json). NuGet lock files pin the managed dependency graph. Restore and build the editor and bridge as shown in the [README](../README.md). Verify the binaries with `pwsh ./tests/McpSmoke.ps1`. Tests use a separate editor process and a temporary PNG.

From a clean commit, run `pwsh ./Build-Release.ps1`. CI runs the same script on Windows. It publishes single-file win-x64 executables that use the installed .NET 10 Desktop Runtime (10.0.15 or later), checks the packaged bridge against the packaged editor, and produces these files in `dist/`:

- `GMPDT.exe` for the standalone editor.
- `GMPDT-win-x64.zip` with the editor, bridge, plugin starter, documentation, and notices.
- `GMPDT-source.zip` with the exact tracked project source and build scripts for this binary revision.
- `SHA256SUMS.txt`, `LICENSE`, and the separate `GMPDT-notices.zip` notice bundle.

Check downloads with `Get-FileHash -Algorithm SHA256 <file>`. The build identifies the source commit and package graph. Toolchain servicing, environment differences and archive timestamps can affect byte-for-byte output.

Release automation creates a draft for each build. Before publishing a draft, verify that the corresponding source ZIP and notices are available alongside the binaries.

## Codec profiles

The release script sets `EnableMagickCodecs=false` and uses the installed Windows Desktop Runtime. It checks the resolved packages against `packages.lock.json`, and tests the resulting EXE and bridge. The release supports OpenRaster and Windows' PNG, JPEG, BMP, GIF, and TIFF codecs.

Use `-p:EnableMagickCodecs=true` on both restore and build to select the extended codec set, including WebP, ICO, AVIF, and DDS. This private development configuration uses `packages.magick.lock.json`. Its pinned native build is affected by upstream advisories. Use it only with trusted inputs, and use the default profile for release packaging.
