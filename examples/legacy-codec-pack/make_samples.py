"""Verify reference images or files exported by GMPDT, pixel-for-pixel.
Requires Python 3 and the ImageMagick 7 "magick" command; not part of the installed pack.
"""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import tempfile
import zlib


HERE = Path(__file__).resolve().parent
SAMPLES = HERE / "samples"
FORMATS = {"sgi": "sgi", "sun": "ras", "xwd": "xwd", "wbmp": "wbmp",
           "dcx": "dcx", "avs": "avs", "mtv": "mtv", "hrz": "hrz"}
COLORS = ((192, 32, 48), (32, 160, 80), (48, 64, 192), (240, 208, 56))
MONO = ((0, 0, 0), (255, 255, 255), (255, 255, 255), (0, 0, 0))
# Inputs chosen to survive an 8-bit premultiplied working surface exactly.
# The first two become gray 127 and 128 on white: a useful WBMP threshold test.
ALPHA = ((127, 127, 127, 255), (0, 0, 0, 127), (255, 0, 0, 128), (0, 0, 0, 0))


def quadrants(w, h, colors):
    half = w // 2
    top = bytes(colors[0]) * half + bytes(colors[1]) * (w - half)
    bottom = bytes(colors[2]) * half + bytes(colors[3]) * (w - half)
    return top * (h // 2) + bottom * (h - h // 2)


def chunk(kind, data):
    return (struct.pack(">I", len(data)) + kind + data
            + struct.pack(">I", zlib.crc32(kind + data) & 0xffffffff))


def png(w, h, pixels, *, channels=3):
    stride = w * channels
    rows = b"".join(b"\x00" + pixels[i:i + stride] for i in range(0, len(pixels), stride))
    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6 if channels == 4 else 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))


def magick(*args):
    return subprocess.run(["magick", *map(str, args)], check=True,
                          stdout=subprocess.PIPE).stdout


def encode_simple(codec, w, h, raw):
    """Four tiny reference encodings independent from the reader used by GMPDT."""
    if codec == "avs":
        pixels = b"".join(b"\xff" + raw[i:i + 3] for i in range(0, len(raw), 3))
        return struct.pack(">II", w, h) + pixels
    if codec == "mtv":
        return f"{w} {h}\n".encode("ascii") + raw
    if codec == "hrz":
        return bytes(c >> 2 for c in raw)
    if codec == "wbmp":
        # Type 0, unspecialized header, single-byte W/H in this example.
        bitmap = bytearray()
        for y in range(h):
            for group in range(0, w, 8):
                value = 0
                for bit in range(min(8, w - group)):
                    if raw[3 * (w * y + group + bit)] == 255:
                        value |= 0x80 >> bit
                bitmap.append(value)
        return bytes([0, 0, w, h]) + bitmap
    return None


def check(condition, message):
    if not condition:
        raise ValueError(message)


def expect_pixels(actual, expected, w, channels, label):
    check(len(actual) == len(expected), f"{label}: unexpected decoded byte length")
    if actual != expected:
        n = next(i for i in range(len(actual)) if actual[i] != expected[i]) // channels
        off = n * channels
        raise ValueError(f"{label} at ({n % w}, {n // w}): expected "
                         f"{tuple(expected[off:off+channels])}, got {tuple(actual[off:off+channels])}")


def verify_file(path, codec, w, h, pages, pillow, rgba=False):
    # Select the intended format explicitly; HRZ, in particular, is headerless.
    qualified = f"{codec.upper()}:{path.resolve()}"
    info = magick("identify", "-format", "%w %h %n\\n", qualified)
    check(info.decode().splitlines() == [f"{w} {h} {len(pages)}"] * len(pages),
          f"Unexpected geometry/page count in {path.name}: {info!r}")
    mode, channels = ("RGBA", 4) if rgba else ("RGB", 3)
    alpha = "on" if rgba else "off"
    for n, page in enumerate(pages):
        actual = magick(f"{qualified}[{n}]", "-alpha", alpha, "-depth", 8, f"{mode}:-")
        expect_pixels(actual, page, w, channels, f"ImageMagick: {path.name}, page {n}")
    if pillow and codec in {"sgi", "sun", "dcx"}:
        from PIL import Image
        with Image.open(path) as other:
            check(other.size == (w, h) and getattr(other, "n_frames", 1) == len(pages),
                  f"Pillow geometry/page count mismatch in {path.name}")
            for n, page in enumerate(pages):
                other.seek(n)
                expect_pixels(other.convert(mode).tobytes(), page, w, channels,
                              f"Pillow: {path.name}, page {n}")


def verify_exports(directory, pillow, alpha=False):
    for codec, extension in FORMATS.items():
        w, h = (256, 240) if codec == "hrz" else (8, 6)
        if alpha:
            path = directory / f"alpha.{extension}"
            # Reference conversion independent of the editor. White-matted,
            # rounded to the nearest 8-bit value for formats without alpha.
            colors = []
            for pixel in ALPHA:
                if codec in {"sgi", "avs"}:
                    colors.append(pixel)
                    continue
                a = pixel[3]
                rgb = tuple((c * a + 255 * (255-a) + 127) // 255 for c in pixel[:3])
                if codec == "wbmp":
                    y = 2126 * rgb[0] + 7152 * rgb[1] + 722 * rgb[2]
                    rgb = (255 if y >= 128 * 10000 else 0,) * 3
                if codec == "hrz":
                    rgb = tuple((c >> 2) << 2 for c in rgb)
                colors.append((*rgb, 255))
            page = quadrants(w, h, colors)
        else:
            path = directory / f"quadrants.{extension}"
            page = quadrants(w, h, MONO if codec == "wbmp" else COLORS)
        check(path.is_file(), f"Expected an exported file at {path}")
        verify_file(path, codec, w, h, [page], pillow, rgba=alpha)
    print(f"Verified all 8 single-image exports in {directory} (exact {'RGBA' if alpha else 'RGB'}).")


def main():
    opts = argparse.ArgumentParser(description=__doc__)
    modes = opts.add_mutually_exclusive_group()
    modes.add_argument("--write", action="store_true",
                       help="regenerate the committed input samples before verifying them")
    modes.add_argument("--verify-exports", type=Path, metavar="DIR",
                       help="verify separately exported quadrants.* (DCX must now have one page)")
    modes.add_argument("--make-alpha-inputs", type=Path, metavar="DIR",
                       help="write two transparent PNG sources to an empty/new directory")
    modes.add_argument("--verify-alpha-exports", type=Path, metavar="DIR",
                       help="verify exported alpha.* from the transparent PNG sources")
    opts.add_argument("--check-pillow", action="store_true",
                      help="also cross-check SGI, Sun Raster and both DCX pages with Pillow")
    options = opts.parse_args()
    if options.verify_exports is not None or options.verify_alpha_exports is not None:
        verify_exports(options.verify_alpha_exports or options.verify_exports,
                       options.check_pillow, options.verify_alpha_exports is not None)
        return
    if options.make_alpha_inputs is not None:
        dest = options.make_alpha_inputs
        dest.mkdir(parents=True, exist_ok=True)
        paths = [(dest / f"alpha-{w}x{h}.png", w, h) for w, h in ((8, 6), (256, 240))]
        check(not any(path.exists() for path, _, _ in paths), "Alpha PNG source already exists")
        for path, w, h in paths:
            path.write_bytes(png(w, h, quadrants(w, h, ALPHA), channels=4))
        print(f"Created the 8x6 and 256x240 alpha test PNG sources in {dest}.")
        return
    write = options.write
    if write:
        SAMPLES.mkdir(exist_ok=True)
    # Apple, moss, blueberry, and maize, in reading order. Channel values are
    # multiples of four so the six-bit HRZ samples are exactly representable.
    with tempfile.TemporaryDirectory() as temp:
        temp = Path(temp)
        expected = {}
        for codec, extension in FORMATS.items():
            w, h = (256, 240) if codec == "hrz" else (8, 6)
            colors = MONO if codec == "wbmp" else COLORS
            raw = quadrants(w, h, colors)
            pages = [raw, bytes(255 - c for c in raw)] if codec == "dcx" else [raw]
            output = SAMPLES / f"quadrants.{extension}"
            qualified = f"{codec.upper()}:{output}"
            if write:
                encoded = encode_simple(codec, w, h, raw)
                if encoded is not None:
                    output.write_bytes(encoded)
                else:
                    paths = []
                    for n, page in enumerate(pages):
                        path = temp / f"{codec}-{n}.ppm"
                        path.write_bytes(f"P6\n{w} {h}\n255\n".encode("ascii") + page)
                        paths.append(path)
                    magick(*paths, "-depth", 8, "-strip", "-compress",
                           "RLE" if codec == "dcx" else "none", qualified)
            verify_file(output, codec, w, h, pages, options.check_pillow)
            expected[output.name] = {
                "codec": codec, "width": w, "height": h, "pages": len(pages),
                "firstPageQuadrantsRGB": colors,
                "firstPageRGB8SHA256": hashlib.sha256(raw).hexdigest(),
            }
        raw = quadrants(8, 6, COLORS)
        ref = SAMPLES / "reference.png"
        ref_mono = SAMPLES / "reference-mono.png"
        if write:
            ref.write_bytes(png(8, 6, raw))
            ref_mono.write_bytes(png(8, 6, quadrants(8, 6, MONO)))
        check(magick(ref, "-depth", 8, "RGB:-") == raw, "Color reference changed")
        check(magick(ref_mono, "-depth", 8, "RGB:-") == quadrants(8, 6, MONO),
              "Monochrome reference changed")
        metadata = json.dumps(expected, indent=2) + "\n"
        metadata_file = SAMPLES / "expected.json"
        if write:
            metadata_file.write_text(metadata, encoding="utf-8")
        check(metadata_file.read_text(encoding="utf-8") == metadata, "Expected data changed")
    print("Verified all 8 formats, both DCX pages, and both PNG references (exact RGB).")


if __name__ == "__main__":
    main()
