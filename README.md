<h1 align="center">GMPDT</h1>

<p align="center"><strong>Draw, layer, and glitch.</strong><br>
A desktop raster editor for Windows and Linux.</p>

<p align="center">
  <a href="https://github.com/lowonopsec/GMPDT-Open/releases/latest/download/GMPDT-win-x64.zip">Download for Windows</a> ·
  <a href="https://github.com/lowonopsec/GMPDT-Open/releases/latest/download/GMPDT-linux-x64.tar.gz">Download for Linux</a> ·
  <a href="#downloads">Setup</a> ·
  <a href="docs/user-guide/README.md">Illustrated guide</a>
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

## Downloads

[Latest release](https://github.com/lowonopsec/GMPDT-Open/releases/latest) ·
[SHA-256 checksums](https://github.com/lowonopsec/GMPDT-Open/releases/latest/download/SHA256SUMS.txt)

### Linux (x86_64)

1. Install the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) **10.0.15 or later**.
   You don't need the SDK. Run `dotnet --list-runtimes` to check for `Microsoft.NETCore.App 10.0.x`.
2. Download [`GMPDT-linux-x64.tar.gz`](https://github.com/lowonopsec/GMPDT-Open/releases/latest/download/GMPDT-linux-x64.tar.gz),
   then extract and launch it from the folder where you saved the download:

   ```sh
   tar -xzf GMPDT-linux-x64.tar.gz
   cd GMPDT
   ./GMPDT
   ```

   Or run these commands in a new folder to download and launch directly:

   ```sh
   curl -fLO https://github.com/lowonopsec/GMPDT-Open/releases/latest/download/GMPDT-linux-x64.tar.gz
   tar -xzf GMPDT-linux-x64.tar.gz
   cd GMPDT
   ./GMPDT
   ```

3. If you installed .NET under `~/.dotnet` and the launcher can't find it, use
   `env DOTNET_ROOT="$HOME/.dotnet" ./GMPDT` from the extracted folder.

The default launcher chooses the normal desktop backend. To opt into native Wayland from
a Wayland session, run `env GMPDT_BACKEND=wayland ./GMPDT`. If you also installed .NET
in your home directory (for example, on CachyOS), set both in the same command:

```sh
env DOTNET_ROOT="$HOME/.dotnet" GMPDT_BACKEND=wayland ./GMPDT
```

To start with local MCP enabled, run `./GMPDT --enable-mcp`.

### Windows (x64)

Install the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
10.0.15 or later, fully extract [`GMPDT-win-x64.zip`](https://github.com/lowonopsec/GMPDT-Open/releases/latest/download/GMPDT-win-x64.zip),
and run `GMPDT.exe`.

Both archives bundle the MCP bridge in `mcp/`. See
[supported formats and packaging](docs/AVALONIA-PACKAGING.md) and the
[Windows code signing policy](docs/WINDOWS-SIGNING.md). Runtime-included test builds and setup are described in [offline distribution](docs/OFFLINE-DISTRIBUTION.md).

### Updates

Open **Settings → Updates** to check manually or turn off **Check for Updates at Startup**.
**Help → Check for Updates…** opens the same page in builds with Settings.
The startup check does not download or install an update. When one is available,
choose **Download Update**, then **Restart and Install** when the download has
been verified. Save open work before restarting. The updater downloads only the
official portable package for your platform and checks its SHA-256 checksum.

If your build does not have the updater yet, or its installation folder is
protected or contains extra files, download the portable archive above and
extract it into a new folder. Keep artwork outside the app folder; your normal
user settings and projects outside that folder are not replaced by an update.

See [launch and update troubleshooting](docs/LAUNCH-AND-UPDATES.md) if Windows opens a terminal, startup checking is silent, or Linux cannot find .NET.

The original Windows-only WinForms editor is preserved as [legacy source](https://github.com/lowonopsec/GMPDT-Open/tree/legacy-winforms)
and [legacy downloads](https://github.com/lowonopsec/GMPDT-Open/releases/tag/build-6a6e8a2d6cba796b1b03de12ba4a1b535f9f2cde).
Those are separate from the unified application and the original source remains in this repository.

## Connect an MCP client

1. Start GMPDT and enable **Settings → Automation → Enable local MCP control**.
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
