# Modern Image Formats

> **Superseded:** codecs are no longer compiled into GMPDT. Install the
> `gmpdt-modern-image-formats.gmpdtcodecs` package built by
> `scripts/build-codec-packages.py` (see `docs/CODEC-SDK.md`); the table
> below still describes each format’s import/export behavior.

Use a unified GMPDT build containing these codecs. Drag `modern-image-formats.gmpdtcodecs` onto the editor, review the list, and confirm. You can also install it in **Settings → Plugins → Image Codec Packs**. Then use **File → Open** and **File → Export**.

| Format | Open | Export |
| --- | --- | --- |
| QOI (`.qoi`) | RGB or RGBA | Lossless 8-bit RGB/RGBA |
| QOY (`.qoy`) | YCbCr 4:2:0 with optional alpha | 8-bit YCbCr 4:2:0 with optional alpha. The RGB conversion and shared chroma can change colors. |
| JPEG-LS (`.jls`) | Grayscale or RGB at 2–16 bits per sample | Lossless 8-bit RGB |
| JPEG XL (`.jxl`) | Supported integer grayscale and RGB still images | Lossless 8-bit RGB |
| JPEG XR (`.jxr`) | Supported integer grayscale, RGB and RGBA layouts | 8-bit RGB/RGBA |
| JPEG 2000 (`.jp2`, `.j2k`) | Grayscale or RGB with full-resolution components at up to 16 bits per sample | Lossless 8-bit RGB in a JP2 container or raw codestream |
| BPG (`.bpg`) | First image frame with optional alpha | Import only |
| FLIF (`.flif`) | Still image | Lossless 8-bit RGBA |
| FUIF (`.fuif`, `.fui`) | Grayscale, gray-alpha, RGB or RGBA still image | Lossless 8-bit RGBA |
| HTJ2K (`.jph`) | Full-resolution grayscale or RGB components, up to 16 bits | Import only |
| HEIC and AVIF (`.heic`, `.avif`) | Primary still image with optional alpha | Import only |

The editor opens these as flattened 8-bit images. JPEG XL support is limited to the bundled decoder's still-image profiles. Alpha-bearing JPEG XL, HDR editing, and lossless reconstruction of an original JPEG stream are outside this pack. JPEG XR floating-point profiles are also outside this pack. Export composites onto white when the writer cannot preserve alpha. Keep an OpenRaster copy for layers and editability.

The codec pack uses the same input limits as GMPDT's legacy pack: 32 MiB, up to 16,384 pixels per side and 16,777,216 pixels total. Exports must use a separate path from the imported original. If your developer build already supplies one of these formats, GMPDT continues to use its existing codec.

The small `samples/reference.*` fixtures were generated independently with FFmpeg from an original 16 × 12 RGB ramp. The tests check each decoded pixel against the ramp.

The six additional formats require a GMPDT build that includes its native image workers. Build the workers with Python 3.12 or later and Zig 0.15.2 using `scripts/build-native-image-codecs.py`. Pass its output directory as `GmpdtNativeCodecAssets` when building or publishing the desktop project. The manifest names the codecs, and GMPDT supplies the workers. The packaged license directory lists the pinned upstream source archives and license terms.
