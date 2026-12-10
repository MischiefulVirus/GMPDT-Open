# Image codec packages

Optional image formats are supplied by installable **codec packages**
(`.gmpdtcodecs` ZIP archives containing actual codec implementations,
their dependencies and platform-native binaries — see
[CODEC-SDK.md](CODEC-SDK.md) for the package format and the plugin API).
The base GMPDT application ships only standard formats (PNG, JPEG, BMP,
GIF, WebP across all builds; TIFF and a few more where enabled).

## Install, update, remove

1. Get a package from the GMPDT Exchange or a publisher’s release
   (for example `gmpdt-modern-image-formats.gmpdtcodecs`).
2. Drag it onto the editor, or use
   **Settings → Plugins → Image Codec Packs… → Install Pack…**.
   Review the publisher, license and codec list, then confirm.
   Only install packages from publishers you trust — packages contain
   executable codec code.
3. Use **File → Open** for imports and **File → Export…** for flattened
   copies. Export never overwrites the imported original; regular Save
   stays reserved for editable standard-format projects.
4. To update, install a newer version of the same package. To remove,
   use the same settings panel’s **Remove** button; the codec is
   unloaded immediately (already-open images are unaffected).

Old manifest-only `.gmpdtcodecs` files (plain JSON selecting codecs that
older builds compiled in) are rejected by current GMPDT.

## Packages shipped by this project

Built by `scripts/build-codec-packages.py` from `plugins/`:

| Package | Codecs |
| --- | --- |
| **Legacy Image Formats** (`gmpdt-legacy-image-formats`) | SGI (`.sgi/.rgb/.rgba/.bw`, exports `.sgi`), Sun Raster (`.ras/.sun`), XWD (`.xwd`), WBMP (`.wbmp`, 1-bit), DCX (`.dcx`, first page), AVS (`.avs`), MTV (`.mtv`), HRZ (`.hrz`, export requires 256×240) — pure managed, no native deps. |
| **Modern Image Formats** (`gmpdt-modern-image-formats`) | QOI, QOY, JPEG-LS, JPEG XL, JPEG XR, JPEG 2000 (`.jp2/.j2k`), BPG, FLIF, FUIF, HTJ2K (`.jph`), HEIC, AVIF. Managed codecs plus native workers under `runtimes/win-x64/native/` and `runtimes/linux-x64/native/`. |
| **Sample Grayscale** (`sample-xyz-codec`) | The example third-party plugin from `plugins/Gmpdt.SampleCodecs` (`.xyz`). |

Import/export behavior per format (alpha handling, import-only formats,
conversion notes) is declared by each codec and shown in the export
confirmation dialog. All codecs share GMPDT’s input bounds: 32 MiB per
file, at most 16,384 pixels per side and 16,777,216 pixels total.

## For codec authors

See [CODEC-SDK.md](CODEC-SDK.md): implement `ICodecPlugin`/`IImageCodec`
from `src/Gmpdt.CodecSdk`, publish the assembly with its dependencies,
optionally add `runtimes/<rid>/native/` binaries, generate a
`manifest.json` (schemaVersion 2) whose descriptors exactly match your
codecs and whose `files` list pins every payload file by SHA-256, then
zip it as `<id>.gmpdtcodecs`. No GMPDT rebuild is required — install the
package and the format appears in Open/Export.

## Distribution and the Exchange

The GMPDT Exchange lists codec packages with their source repository,
license and source commit. Executable packages are accepted **only**
through the administrator publishing CLI (never anonymous uploads), are
validated as archives (entry safety, manifest schema, per-file hashes,
codec-ID allowlist) and malware-scanned in quarantine before listing.
See `work/exchange-update/README.md` in the development tree.
