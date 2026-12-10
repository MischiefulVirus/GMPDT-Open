# GMPDT Codec SDK — building third-party image codecs

GMPDT’s base application contains only standard image support (PNG, JPEG,
BMP, GIF, WebP, and — in non-portable builds via ImageMagick — TIFF and a few
more). Every other format is supplied by an installable **codec package**:
a `.gmpdtcodecs` ZIP archive containing a managed plugin built against this
SDK, its dependencies, optional platform-native binaries, and license texts.
You can create an entirely new codec without modifying or rebuilding GMPDT.

## The plugin surface (`src/Gmpdt.CodecSdk`)

A package’s entry assembly contains one public class implementing
`Gmpdt.Codecs.ICodecPlugin` (parameterless constructor):

```csharp
public sealed class MyCodecPlugin : ICodecPlugin
{
    public void Initialize(PluginContext context) { /* native dirs, config */ }
    public IReadOnlyList<IImageCodec> Codecs { get; } = new IImageCodec[] { new MyCodec() };
}
```

Each `IImageCodec` provides:

| Member | Meaning |
| --- | --- |
| `Id` | Stable unique ID. Official codecs use reserved bare IDs (`qoi`); third-party codecs use `<publisherId>.<name>` (e.g. `example.xyz`) — see “Codec IDs” below. |
| `DisplayName` | Name shown in open/export dialogs. |
| `Extensions` / `ExportExtensions` | Dot-prefixed lowercase extensions opened / offered for export. |
| `CanDecode` / `CanEncode` | Capabilities. Import-only codecs set `CanEncode = false`. |
| `Alpha` | `Preserve`, or `CompositeOnWhite` (host composites onto white before `Encode`). |
| `ConversionNote` | Export confirmation text (lossy conversions, mattes, …). |
| `ValidateSize(w, h, limits)` | Optional preflight (default: no-op); throw `InvalidDataException` for unsupported sizes. |
| `Decode(data, limits) → CodecImage` | Decode one complete file. |
| `Encode(image, limits) → byte[]` | Encode one flattened image. |

Images cross the boundary as `CodecImage { Width, Height, Rgba }` — tight
RGBA32, row-major. `CodecLimits` (32 MiB input, 16,384 px/side,
16,777,216 px) is enforced by both host and plugin; treat all input bytes
as hostile and bound every allocation.

`PluginContext` tells the plugin where it was installed
(`PluginDirectory`), the host RID (`win-x64` / `linux-x64`), and its
writable sandbox scratch directory (`SandboxDirectory` — the only place
plugins should write). `NativeDirectory` is `runtimes/<rid>/native/`
inside the package. Plugins always run **out-of-process** in the
`GMPDT.CodecWorker` host (see [CODEC-IPC.md](CODEC-IPC.md)); package
preview and descriptor validation also happen there, never in GMPDT.

## Codec IDs, namespaces and priority

- **Official** codecs keep their historical bare IDs (`qoi`, `sgi`, …).
  These are a reserved set: only packages with `publisherId: "gmpdt"`
  may claim them, and on the Exchange only through the administrator
  publishing route.
- **Third-party** codecs must use `<publisherId>.<local>` IDs. The
  namespace must equal the package manifest’s `publisherId`, so one
  publisher cannot impersonate another or the official set
  (`gmpdt.*` / `official.*` namespaces are reserved).
- Two codecs may claim the same file extension. Import resolution picks
  the highest manifest `priority` (integer −100…100, default 0; ties
  break by package name, then codec ID), and
  `CodecPluginRegistry.CodecsForExtension` exposes the full ordered
  list. Export is always explicit — the export dialog lists every
  codec, so users choose there directly.
- The Exchange applies the same rules dynamically: there is no
  hardcoded allowlist to extend when you invent a new format.

**SDK versioning.** `CodecSdk.ApiVersion` is `"1.0"`. Packages declare
`codecApi` in their manifest; the host accepts a package only when the
major version matches. Minor additions never break existing plugins.
Do **not** ship your own copy of `GMPDT.CodecSdk.dll` — the host provides
the single shared copy (the package builder strips it).

## Package format (`.gmpdtcodecs`, schemaVersion 2)

A ZIP archive (the `.gmpdtcodecs` extension is retained) containing:

```
manifest.json                      package metadata (see below)
<entryAssembly>.dll                your plugin
<dependency>.dll …                 managed dependencies it needs
runtimes/win-x64/native/…          Windows native binaries (optional)
runtimes/linux-x64/native/…        Linux native binaries (optional)
LICENSE.txt, licenses/…            license texts
```

`manifest.json` fields (unknown fields are rejected):

```json
{
  "schemaVersion": 2,
  "id": "gmpdt-modern-image-formats",
  "name": "Modern Image Formats",
  "version": "1.0.0",
  "publisher": "GMPDT Project",
  "publisherId": "gmpdt",
  "license": "GPL-3.0-or-later",
  "codecApi": "1.0",
  "minGmpdtVersion": "2.0.0",
  "entryAssembly": "Gmpdt.ModernCodecs.dll",
  "codecs": [
    { "id": "qoi", "displayName": "Quite OK Image", "extensions": [".qoi"],
      "exportExtensions": [".qoi"], "canDecode": true, "canEncode": true,
      "alpha": "preserve", "conversionNote": "8-bit RGB + alpha; transparency is preserved." }
  ],
  "files": [
    { "path": "Gmpdt.ModernCodecs.dll", "sha256": "<hex>" }
  ]
}
```

Rules the host enforces at install time (see `CodecPackageIO` in
`src/Gmpdt.Core/CodecPlugins.cs`):

- Entry names are relative `/`-separated paths; traversal (`..`),
  absolute paths, backslashes, duplicates (case-insensitive) and symlinks
  are rejected. ≤512 entries, ≤64 MiB per file, ≤256 MiB total uncompressed,
  ≤128 MiB compressed.
- Every payload file (everything except `manifest.json`) must be listed in
  `files` with a SHA-256 that matches its bytes, and vice versa. Allowed
  extensions: `.dll .so .dylib .exe .json .txt .md .pdb .xml`, plus
  extensionless binaries **only** under `runtimes/<rid>/native/`.
- The manifest’s codec descriptors must exactly match the codecs the
  assembly exposes (IDs, names, extensions, capabilities, alpha handling,
  conversion notes). A lying or stale manifest fails to load.
- Codec IDs must not collide with another installed package.
- Installation is staged + hash-verified, load-tested, then atomically
  committed. A package that fails to load is rolled back and nothing is
  registered. A broken plugin never breaks the host: it is isolated and
  reported in Settings → Plugins → Image Codec Packs.

## Install, update, remove, compatibility

- **Install:** Settings → Plugins → Image Codec Packs → Install Pack…, or
  drag the `.gmpdtcodecs` package onto the editor. The confirmation dialog
  shows name, version, publisher, license and codec list first.
- **Update:** install a newer `version` of the same package `id`; the old
  version is replaced atomically. Same-version reinstalls and downgrades
  are rejected.
- **Remove:** Settings → Plugins → Image Codec Packs → Remove. The plugin’s
  collectible load context is unloaded and its directory deleted; already
  open images are unaffected.
- **Compatibility:** host checks `codecApi` major version, exact descriptor
  match, and RID-native availability. Native workers run out-of-process
  (bounded stdin/stdout protocol, 30 s deadline) where applicable; a
  missing native binary makes only that codec unavailable.

Old manifest-only `.gmpdtcodecs` files (JSON selecting codecs compiled into
older GMPDT builds) are **rejected**: the base application no longer
contains optional codecs to enable.

## Building a package

Reference implementation: `scripts/build-codec-packages.py` builds
`plugins/Gmpdt.LegacyCodecs`, `plugins/Gmpdt.ModernCodecs` and the sample
plugin in `plugins/Gmpdt.SampleCodecs`, and emits deterministic packages
with manifest file hashes. Copy that script’s layout for your own codec:

1. Create a class-library project targeting `net10.0`, referencing
   `src/Gmpdt.CodecSdk/Gmpdt.CodecSdk.csproj` (or the published SDK NuGet
   when available), implementing `ICodecPlugin`.
2. `dotnet publish` it so dependency assemblies sit beside your DLL.
3. Place native binaries under `runtimes/win-x64/native/` and/or
   `runtimes/linux-x64/native/`; include license texts.
4. Generate `manifest.json` (descriptors must mirror your `IImageCodec`
   implementations exactly) with SHA-256 for every payload file, and zip
   everything as `<your-id>.gmpdtcodecs` with `/` entry separators.

The sample plugin (`plugins/Gmpdt.SampleCodecs`, codec `xyz`) is a complete
worked example: a tiny grayscale format, packaged and installed in tests
with no GMPDT rebuild.

## Security model

Packages are executable code. GMPDT shows publisher/license/codec list for
consent, validates archive safety and hashes, runs every codec in a
separate worker process with OS resource limits (Job Object +
low-integrity token on Windows, prlimit on Linux where available), and
isolates crashes/hangs — but this is process isolation, not a complete
sandbox (see [CODEC-IPC.md](CODEC-IPC.md) for the exact per-platform
guarantees), so **only install packages from publishers you trust**.
The GMPDT Exchange accepts executable packages only through the
administrator CLI (never anonymous browser uploads), requires scanner
quarantine before listing, and pins the exact bytes by hash. See
`work/exchange-update/README.md` in the development tree for the
Exchange-side controls (not yet deployed).

## Migrating from manifest-only packs (schemaVersion 1)

GMPDT 1.x installed JSON manifests that enabled codecs compiled into the
app. Those codecs no longer ship in the base application, so 2.0 rejects
manifest-only files. GMPDT detects leftovers in
`%LocalAppData%\GMPDT\ImageCodecPacks\`, lists them in the codec-pack
manager, and offers migration: pick the replacement v2 package (nothing
downloads automatically), confirm its publisher/license/codecs, and the
old manifest is deleted only after the replacement installs and covers
every codec it enabled. Failed migrations keep the old file untouched.
Packages declare `minGmpdtVersion`; older hosts refuse newer packages
with a specific “requires GMPDT X or later” error.
