#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Compile the GMPDT image workers from pinned source using Zig 0.15.2."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
from pathlib import Path
import re
import shutil
import subprocess
import tarfile
from urllib.request import urlopen
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
WORKER = ROOT / "src" / "native-codecs"
HEIF_PACKAGE = "photosauce.nativecodecs.libheif.1.23.5-preview1.nupkg"
SOURCES = {
    "bpg.tar.gz": ("https://bellard.org/bpg/libbpg-0.9.8.tar.gz",
                   "c0788e23bdf1a7d36cb4424ccb2fae4c7789ac94949563c4ad0e2569d3bf0095"),
    "flif.tar.gz": ("https://codeload.github.com/FLIF-hub/FLIF/tar.gz/770442c5a8cb5185aec4d31d5eef7430327b4c0e",
                    "968cc64489a904ee215c95d8ecfb6020755fb710426f4d7a8d1a7d890fde0029"),
    "fuif.tar.gz": ("https://codeload.github.com/cloudinary/fuif/tar.gz/49ff10b50431ddbcaa70308e779c21ad0ea3a6f4",
                    "0b94bcd6b2abcd1560a292db27774266c2b06f09f101813ab9261c890aea4cf5"),
    "openjpeg.tar.gz": ("https://codeload.github.com/uclouvain/openjpeg/tar.gz/6c4a29b00211eb0430fa0e5e890f1ce5c80f409f",
                        "c2bb373d68286ef475713f251504f59be6e44980dc5c56314bd4a7681fc69fce"),
    "libheif.tar.gz": ("https://codeload.github.com/strukturag/libheif/tar.gz/413e2a87e6a70b3eccc3a3adc5801179dd2d9e00",
                       "ef8e86a4e5670b7338a58b17553e306b8be88e506587b265dfdfe44495896999"),
    HEIF_PACKAGE: ("https://api.nuget.org/v3-flatcontainer/photosauce.nativecodecs.libheif/1.23.5-preview1/" + HEIF_PACKAGE,
                   "4a37165c54541142016d042f753e7385b00e0f9871558497f75a46a6075936cc"),
}
BPG = """libbpg.c libavcodec/hevc_cabac.c libavcodec/hevc_filter.c libavcodec/hevc.c
libavcodec/hevcpred.c libavcodec/hevc_refs.c libavcodec/hevcdsp.c libavcodec/hevc_mvs.c
libavcodec/hevc_ps.c libavcodec/hevc_sei.c libavcodec/utils.c libavcodec/cabac.c
libavcodec/golomb.c libavcodec/videodsp.c libavutil/mem.c libavutil/buffer.c
libavutil/log2_tab.c libavutil/frame.c libavutil/pixdesc.c libavutil/md5.c""".split()
FLIF = """maniac/chance.cpp maniac/symbol.cpp image/crc32k.cpp image/image.cpp
image/image-png.cpp image/image-pnm.cpp image/image-pam.cpp image/image-rggb.cpp
image/image-metadata.cpp image/color_range.cpp transform/factory.cpp common.cpp flif-enc.cpp
flif-dec.cpp io.cpp ../extern/lodepng.cpp library/flif-interface.cpp""".split()
OPENJPEG = """thread bio cio dwt event ht_dec image invert j2k jp2 mct mqc openjpeg opj_clock
pi t1 t2 tcd tgt function_list opj_malloc sparse_array""".split()


def verified_archive(cache, name):
    url, expected = SOURCES[name]
    path = cache / name
    if not path.exists():
        temporary = path.with_suffix(".download")
        with urlopen(url, timeout=120) as response, temporary.open("wb") as output:
            shutil.copyfileobj(response, output)
        temporary.replace(path)
    with path.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != expected:
            raise ValueError(f"Unexpected SHA-256 for {path}")
    return path


def extract(archive, dest):
    with tarfile.open(archive, "r:gz") as file:
        root = file.next().name.rstrip("/").split("/")[0]
        file.extractall(dest, filter="data")
    return dest / root


def run(command):
    result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if result.returncode:
        raise RuntimeError(f"{' '.join(str(x) for x in command)}\n{result.stdout}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--zig", type=Path, required=True)
    parser.add_argument("--cache", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--rid", choices=["win-x64", "linux-x64"], required=True)
    parser.add_argument("--jobs", type=int, default=4)
    args = parser.parse_args()
    args.cache = args.cache.resolve()
    args.output = args.output.resolve()
    windows = args.rid == "win-x64"
    target = "x86_64-windows-gnu" if windows else "x86_64-linux-gnu.2.28"
    suffix = ".exe" if windows else ""
    zig = args.zig.resolve()
    if subprocess.check_output([zig, "version"], text=True).strip() != "0.15.2":
        raise ValueError("Use Zig 0.15.2")
    args.cache.mkdir(parents=True, exist_ok=True)
    args.output.mkdir(parents=True, exist_ok=True)
    scratch = args.cache / f"object-{args.rid}"
    scratch.mkdir(exist_ok=True)
    vendor = scratch / "sources"
    vendor.mkdir(exist_ok=True)

    def vendor_source(name):
        return extract(verified_archive(args.cache, name + ".tar.gz"), vendor)

    bpg, flif, fuif, opj, heif = map(vendor_source, ("bpg", "flif", "fuif", "openjpeg", "libheif"))
    flif_src = flif / "src"
    jp2 = opj / "src" / "lib" / "openjp2"
    cfg = scratch / "include"
    cfg.mkdir(exist_ok=True)
    shutil.copyfile(bpg / "libbpg.h", cfg / "libbpg.h")
    (cfg / "opj_config.h").write_text(
        "#define OPJ_VERSION_MAJOR 2\n#define OPJ_VERSION_MINOR 5\n#define OPJ_VERSION_BUILD 4\n", encoding="ascii")
    (cfg / "opj_config_private.h").write_text(
        '#define OPJ_PACKAGE_VERSION "2.5.4"\n#define OPJ_HAVE_MALLOC_H 1\n'
        + ("#define OPJ_HAVE__ALIGNED_MALLOC 1\n" if windows else
           "#define OPJ_HAVE_POSIX_MEMALIGN 1\n#define _POSIX_C_SOURCE 200112L\n#define OPJ_HAVE_FSEEKO 1\n"),
        encoding="ascii",
    )
    heif_cfg = cfg / "libheif"
    heif_cfg.mkdir(exist_ok=True)
    (heif_cfg / "heif_version.h").write_text(
        '#define LIBHEIF_NUMERIC_VERSION ((1<<24)|(23<<16)|(5<<8))\n#define LIBHEIF_VERSION "1.23.5"\n',
        encoding="ascii",
    )
    flags = ["-target", target, "-O2", "-DNDEBUG", "-Wno-deprecated-declarations", "-I", str(cfg)]
    bpg_flags = ["-I", str(bpg), "-DHAVE_AV_CONFIG_H", "-std=gnu99", "-DUSE_VAR_BIT_DEPTH", "-DUSE_PRED",
                 "-D_GNU_SOURCE=1", "-D_POSIX_C_SOURCE=200112", "-Wno-implicit-function-declaration"]
    flif_flags = ["-I", str(flif_src), "-I", str(flif / "extern"), "-DFLIF_USE_STB_IMAGE",
                  "-DLODEPNG_NO_COMPILE_PNG", "-DLODEPNG_NO_COMPILE_DISK", "-std=gnu++17"]
    jp2_flags = ["-I", str(jp2), "-DOPJ_STATIC", "-std=gnu99"]
    native_flags = ["-I", str(flif_src / "library"), "-I", str(jp2),
                    "-I", str(heif / "libheif" / "api"), "-DOPJ_STATIC", "-std=gnu++17"]
    fuif_flags = ["-iquote", str(fuif), "-std=gnu++17", "-DGMPDT_FUIF"]
    native_commands = [(bpg / n, bpg_flags) for n in BPG] + [(flif_src / n, flif_flags) for n in FLIF]
    native_commands += [(jp2 / (n + ".c"), jp2_flags) for n in OPENJPEG]
    native_commands += [(WORKER / n, native_flags) for n in ("main.cpp", "raster.cpp", "heif.cpp")]
    fuif_commands = [(WORKER / n, fuif_flags) for n in ("main.cpp", "fuif.cpp")]
    fuif_commands += [(fuif / n, fuif_flags) for n in ("image/image.cpp", "transform/transform.cpp", "io.cpp")]
    fuif_commands += [(n, fuif_flags) for d in ("maniac", "encoding") for n in sorted((fuif / d).glob("*.cpp"))]

    def compile_one(entry):
        index, (path, extras) = entry
        out = scratch / f"{index}.o"
        if not out.exists() or out.stat().st_mtime < path.stat().st_mtime:
            command = [zig, "cc" if path.suffix == ".c" else "c++", *flags, *extras, "-c", path, "-o", out]
            run(command)
        return out

    with ThreadPoolExecutor(max_workers=args.jobs) as pool:
        objects = list(pool.map(compile_one, enumerate(native_commands + fuif_commands)))
    cut = len(native_commands)
    run([zig, "c++", "-target", target, *objects[:cut], "-o", args.output / ("gmpdt-image-codecs" + suffix)])
    run([zig, "c++", "-target", target, *objects[cut:], "-o", args.output / ("gmpdt-fuif-codec" + suffix)])

    native = "heif.dll" if windows else "libheif.so"
    with ZipFile(verified_archive(args.cache, HEIF_PACKAGE)) as archive:
        (args.output / native).write_bytes(archive.read(f"runtimes/{args.rid}/native/{native}"))
        notices = args.output / "licenses"
        notices.mkdir(exist_ok=True)
        for name in ("license", "third-party-notices"):
            (notices / f"PhotoSauce-libheif-{name}.txt").write_bytes(archive.read(name))
    for vendor, prefix in ((bpg, "libbpg"), (flif, "FLIF"), (fuif, "FUIF"), (opj, "OpenJPEG"), (heif, "libheif")):
        for path in sorted(vendor.iterdir()):
            if path.is_file() and re.match(r"^(copying|license)([._ -]|$)", path.name, re.I):
                shutil.copyfile(path, notices / (prefix + "-" + path.name + ".txt"))
    manifest = [f"{name}  {digest}  {url}" for name, (url, digest) in SOURCES.items()]
    (notices / "SOURCE-ARCHIVES.txt").write_text("\n".join(manifest) + "\n", encoding="ascii")
    print(f"Built the native codec workers for {args.rid} in {args.output}")


if __name__ == "__main__":
    main()
