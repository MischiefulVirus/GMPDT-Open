<h1 align="center">GMPDT</h1>

<p align="center"><strong>Draw, layer, and glitch.</strong><br>
A desktop raster editor for Windows and Linux.</p>

<p align="center">
  <a href="https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/GMPDT-v2.1.1-win-x64-setup.exe">Download for Windows</a> ·
  <a href="https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/GMPDT-v2.1.1-linux-x64-with-runtime.tar.gz">Download for Linux</a> ·
  <a href="#downloads">Setup</a> ·
  <a href="docs/user-guide/README.md">Illustrated guide</a> ·
  <a href="https://gmpdt-exchange.mhwebremaster.workers.dev/">Plugin &amp; Codec Exchange</a>
</p>

<p align="center">
  <a href="https://github.com/lowonopsec/GMPDT-Open/actions/workflows/avalonia-cross-platform.yml"><img src="https://github.com/lowonopsec/GMPDT-Open/actions/workflows/avalonia-cross-platform.yml/badge.svg" alt="Windows and Linux checks"></a>
</p>

<p align="center">
  <a href="docs/user-guide/README.md"><img src="docs/readme/editor-workspace.png" width="1120" alt="GMPDT editing a layered night landscape, with brush presets on the left and layers and colors on the right"></a>
</p>

<p align="center"><em>Try the artwork in the screenshot: <a href="docs/user-guide/examples/afterimage-starter.ora">Afterimage starter project</a>.</em></p>

## See it in action

| Brush Lab | Find Effects |
| :--- | :--- |
| <a href="docs/user-guide/images/brush-lab.png"><img src="docs/user-guide/images/brush-lab.png" width="400" alt="Brush Lab showing pressure-sensitive ink samples and a test pad"></a> | <a href="docs/user-guide/images/find-effects-glitch.png"><img src="docs/user-guide/images/find-effects-glitch.png" width="400" alt="Effects browser with glitch categories, matching effects, and a Preview button"></a> |
| Shape a brush with pressure curves, textures, and layered strokes. Try it on a test pad before painting. [Brush guide](docs/user-guide/brushes-and-inking.md) | Search glitch, dithering, and other effects. Preview changes on the canvas before applying them. [Effect reference](docs/REFERENCE.md) |

| Frame animation | Settings and themes |
| :--- | :--- |
| <a href="docs/user-guide/images/animation-timeline.png"><img src="docs/user-guide/images/animation-timeline.png" width="400" alt="Timeline showing five frames of a bouncing ball with adjustable frame durations"></a> | <a href="docs/readme/settings.png"><img src="docs/readme/settings.png" width="400" alt="Settings window with categories for appearance, pen pressure, graphics, updates, recovery, plugins, and automation"></a> |
| Work frame by frame with onion skinning and per-frame timing, then export GIF, APNG, MP4, or WebM. Video uses optional FFmpeg. [Animation guide](docs/user-guide/animation-comics-print.md) | Pick a theme, edit shortcuts, or change your pen and update preferences in one place. [Settings guide](docs/user-guide/README.md#change-app-settings) |

| Comic and print tools | 16-bit editing |
| :--- | :--- |
| <a href="docs/user-guide/images/comic-cover-guides.png"><img src="docs/user-guide/images/comic-cover-guides.png" width="400" alt="Comic cover spread with trim, spine, and bleed guides"></a> | <a href="docs/user-guide/images/precision-workspace.png"><img src="docs/user-guide/images/precision-workspace.png" width="400" alt="16-bit document tab with layers, precision controls, and a sunset illustration"></a> |
| Lay out panels and cover spreads with print guides, then prepare CMYK exports. [Print workflows](docs/ILLUSTRATION-WORKFLOWS.md) | Paint and adjust layered 16-bit images in a dedicated tab without reducing the stored samples to 8-bit. [High bit depth guide](docs/HIGH-BIT-DEPTH.md) |

[Full feature reference](docs/REFERENCE.md) · [FireAlpaca workflow comparison](docs/FIREALPACA-PARITY.md)

## Editing workflows

- **Photo editing:** Curves, Levels, hue and saturation, adjustable White Balance,
  masks, Clone Stamp and sampled healing. [Retouching guide](docs/user-guide/photo-retouch.md)
- **Photoshop files:** Open and export supported layered 8-bit RGB PSDs.
  Keep an ORA master for GMPDT-specific layer features.
  [PSD compatibility limits](docs/LAYERED-PSD.md)
- **Drawing and comics:** Pen pressure, editable comic panels, screentones,
  perspective and symmetry guides, and gap closing for fills.
  [Brush and tablet guide](docs/user-guide/brushes-and-inking.md) ·
  [Comics and printing](docs/user-guide/animation-comics-print.md)
- **Color and print:** Native 16-bit editing for supported formats, plus
  ICC-based CMYK soft proof and print export where Little CMS 2 is available.
  [16-bit formats](docs/HIGH-BIT-DEPTH.md) · [Print profiles](docs/PRINT-PROFILES.md)

Eligible effects can use Vulkan on both Windows and Linux and fall back to
the CPU when unavailable. That is separate from how the app draws its
interface. See [graphics setup and diagnostics](docs/UI-RENDERER.md).

## Plugins and codecs

Browse [GMPDT Exchange](https://gmpdt-exchange.mhwebremaster.workers.dev/) for open-source add-ons, including the official **Legacy Codec Pack** and **Modern Codec Pack**. Codec packs add image formats for opening and exporting; see each pack’s listing for supported formats and installation instructions.

## Downloads

[GMPDT 2.1.1 release](https://github.com/lowonopsec/GMPDT-Open/releases/tag/v2.1.1) ·
[SHA-256 checksums](https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/SHA256SUMS.txt)

### Linux (x86_64)

Download [GMPDT for Linux with .NET included](https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/GMPDT-v2.1.1-linux-x64-with-runtime.tar.gz).
Extract it into a new folder and run the top-level launcher:

```sh
tar -xzf GMPDT-v2.1.1-linux-x64-with-runtime.tar.gz
cd GMPDT
./GMPDT
```

No separate .NET installation is needed. You still need a glibc-based Linux
desktop with its usual graphics and font libraries. From a Wayland session,
run `env GMPDT_BACKEND=wayland ./GMPDT` to opt into native Wayland.
To start with local MCP enabled, run `./GMPDT --enable-mcp`.

### Windows (x64)

Download the [GMPDT installer for Windows](https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/GMPDT-v2.1.1-win-x64-setup.exe),
run it, then open **GMPDT** from Start. No admin rights or separate .NET setup
are required. To skip the installer, [download the portable ZIP with .NET
included](https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/GMPDT-v2.1.1-win-x64-with-runtime.zip),
extract all files to a new folder, and run the top-level `GMPDT.exe`.
The installer adds GMPDT to **Open with** for its built-in image formats
and GMPDT projects. To make it your default, select the optional default-app
checkbox on the last setup screen and choose the formats in Windows Settings.
Skipping this leaves your existing defaults alone. Formats that require a
separately installed codec pack are not registered by Setup.

See the [Windows code signing policy](docs/WINDOWS-SIGNING.md).

### Smaller downloads if .NET is already installed

Choose the [Windows ZIP](https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/GMPDT-v2.1.1-win-x64.zip)
or [Linux tarball](https://github.com/lowonopsec/GMPDT-Open/releases/download/v2.1.1/GMPDT-v2.1.1-linux-x64.tar.gz).
These require [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
10.0.15 or newer, not the SDK. If you installed .NET in `~/.dotnet` on Linux,
launch from the extracted folder with `env DOTNET_ROOT="$HOME/.dotnet" ./GMPDT`.
Add `GMPDT_BACKEND=wayland` to the same command if you want native Wayland.

See [packaging and formats](docs/AVALONIA-PACKAGING.md) and the
[runtime-included layout and MCP setup](docs/OFFLINE-DISTRIBUTION.md).
For a newer build, open the [latest release](https://github.com/lowonopsec/GMPDT-Open/releases/latest)
and use its Windows Setup or Linux download with .NET included when available.
The links above remain available for 2.1.1. Future builds have one release
with the version in its title and both manual downloads and updater packages.

### Updates

Open **Settings → Updates** to check manually or turn off **Check for Updates at Startup**.
**Help → Check for Updates…** opens the same page in builds with Settings.
The startup check does not download or install an update. When one is available,
choose **Download Update**, then **Restart and Install** when the download has
been verified. Save open work before restarting. The updater downloads only the
official portable package for your platform and checks its SHA-256 checksum.
For a runtime-included install, this updates the editor but not its private
.NET runtime. To refresh that runtime, use a newly released runtime-included
package. [Runtime update details](docs/OFFLINE-DISTRIBUTION.md#runtime-included-downloads)

**Updating from 2.1.1:** If the app does not offer the first newer release,
download it from the latest release page and install it manually into a fresh
location. The updater deliberately does not install builds whose Git history
does not descend from the installed build. Normal updates can resume from the
new manual install.

If your build does not have the updater yet, or its installation folder is
protected or contains extra files, download the package you prefer above and
use a new folder. Keep artwork outside the app folder; your normal
user settings and projects outside that folder are not replaced by an update.

See [launch and update troubleshooting](docs/LAUNCH-AND-UPDATES.md) if Windows opens a terminal, startup checking is silent, or Linux cannot find .NET.

The original Windows-only WinForms editor is preserved as [legacy source](https://github.com/lowonopsec/GMPDT-Open/tree/legacy-winforms)
and [legacy downloads](https://github.com/lowonopsec/GMPDT-Open/releases/tag/build-6a6e8a2d6cba796b1b03de12ba4a1b535f9f2cde).
Those are separate from the unified application and the original source remains in this repository.

## Connect an MCP client

1. Start GMPDT and enable **Settings → Automation → Enable local MCP control**.
2. For the smaller downloads, use the full path of `mcp/GMPDT.Mcp.exe` (Windows) or `mcp/GMPDT.Mcp` (Linux). For runtime-included installs, use the [bundled .NET launcher and bridge path](docs/OFFLINE-DISTRIBUTION.md#runtime-included-downloads). Pass the editor's explicit PID with `--pid`.
3. Call `get_state` before editing. Start with a scratch image and export to an explicit local path.

For Qoder IDE, open **Settings → MCP → My Servers → Add**. This example uses the smaller Windows ZIP. If you installed the runtime-included edition, use its launcher and DLL paths from step 2 instead. Open a project and use Agent mode. [Qoder MCP documentation](https://docs.qoder.com/user-guide/chat/model-context-protocol)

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
