#!/usr/bin/env python3
"""Build installable .gmpdtcodecs codec packages (schemaVersion 2).

Each package is a ZIP archive containing:
  manifest.json          - package metadata + codec descriptors + SHA-256 of every payload file
  <plugin>.dll           - the managed codec plugin (entry assembly)
  <dependency>.dll       - managed dependencies the plugin needs at runtime
  runtimes/<rid>/native/ - platform-native binaries (Modern package only)
  LICENSE.txt, licenses/ - license texts

The GMPDT.CodecSdk.dll is deliberately NOT included: the host provides the
single shared SDK copy. See docs/CODEC-SDK.md for the package format.

Usage:
  python scripts/build-codec-packages.py --dotnet <path-to-dotnet> \
      --out dist/packages --native-win <dir> --native-linux <dir>
"""
import argparse
import hashlib
import json
import pathlib
import subprocess
import sys
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
API = "1.0"

def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()

def codec(cid, name, exts, can_decode=True, can_encode=True, alpha="preserve", note="", export=None, priority=0):
    entry = {
        "id": cid, "displayName": name, "extensions": exts,
        "exportExtensions": export if export is not None else (exts if can_encode else []),
        "canDecode": can_decode, "canEncode": can_encode, "alpha": alpha,
        "conversionNote": note,
    }
    if priority:
        entry["priority"] = priority
    return entry

LEGACY_CODECS = [
    codec("sgi", "SGI image", [".sgi", ".rgb", ".rgba", ".bw"], alpha="preserve",
          note="8-bit RGB + alpha; transparency is preserved.", export=[".sgi"]),
    codec("sun", "Sun raster", [".ras", ".sun"], alpha="compositeOnWhite",
          note="24-bit RGB. Transparency is composited onto white."),
    codec("xwd", "X Window Dump", [".xwd"], alpha="compositeOnWhite",
          note="24-bit RGB. Transparency is composited onto white."),
    codec("wbmp", "Wireless bitmap (type 0)", [".wbmp"], alpha="compositeOnWhite",
          note="Type 0 monochrome: white matte, then a fixed Rec. 709 luminance threshold (128), no dithering."),
    codec("dcx", "DCX fax (first page)", [".dcx"], alpha="compositeOnWhite",
          note="One 24-bit RGB page. Transparency is composited onto white."),
    codec("avs", "AVS X image", [".avs"], alpha="preserve",
          note="8-bit RGB + alpha; transparency is preserved."),
    codec("mtv", "MTV ray-tracer image", [".mtv"], alpha="compositeOnWhite",
          note="24-bit RGB. Transparency is composited onto white."),
    codec("hrz", "HRZ slow-scan television image", [".hrz"], alpha="compositeOnWhite",
          note="256 \u00d7 240 only, 6 bits per RGB channel. Transparency is composited onto white; no resizing."),
]

_PRESERVE = "8-bit RGB + alpha; transparency is preserved."
_RGB_WHITE = "Lossless 8-bit RGB. Transparency is composited onto white."
MODERN_CODECS = [
    codec("qoi", "Quite OK Image", [".qoi"], note=_PRESERVE),
    codec("qoy", "Quite OK YCbCr420A", [".qoy"],
          note="8-bit YCbCr 4:2:0 with alpha. Converting RGB and sharing chroma between pixels can change colors."),
    codec("jls", "JPEG-LS", [".jls"], alpha="compositeOnWhite", note=_RGB_WHITE),
    codec("jxl", "JPEG XL", [".jxl"], alpha="compositeOnWhite", note=_RGB_WHITE),
    codec("jxr", "JPEG XR", [".jxr"], note=_PRESERVE),
    codec("jp2", "JPEG 2000 (JP2 container)", [".jp2"], alpha="compositeOnWhite", note=_RGB_WHITE),
    codec("j2k", "JPEG 2000 (raw codestream)", [".j2k"], alpha="compositeOnWhite", note=_RGB_WHITE),
    codec("bpg", "Better Portable Graphics (first frame)", [".bpg"], can_encode=False),
    codec("flif", "Free Lossless Image Format (still)", [".flif"], note=_PRESERVE),
    codec("fuif", "Free Universal Image Format (still)", [".fuif", ".fui"], note=_PRESERVE),
    codec("jph", "High-Throughput JPEG 2000", [".jph"], can_encode=False),
    codec("heic", "HEIC (primary image)", [".heic"], can_encode=False),
    codec("avif", "AVIF (primary image)", [".avif"], can_encode=False),
]

SAMPLE_CODECS = [
    codec("example.xyz", "Sample Grayscale (XYZ)", [".xyz"], alpha="compositeOnWhite",
          note="8-bit grayscale. Color and transparency are converted to gray on white."),
]

def build_project(dotnet, project):
    # Publish (not build) so NuGet dependency assemblies are copied alongside
    # the plugin assembly; a plain library build does not copy them.
    out = ROOT / "dist" / "plugin-publish" / project.parent.name
    cmd = [dotnet, "publish", str(project), "-c", "Release", "--nologo", "-v", "q",
           "-o", str(out)]
    result = subprocess.run(cmd, capture_output=True, text=True)
    if result.returncode != 0:
        print(result.stdout[-3000:], result.stderr[-3000:])
        raise SystemExit(f"publish failed: {project}")
    return out

def collect_managed(publish_dir, entry_dll):
    out = publish_dir
    files = {}
    for p in sorted(out.glob("*.dll")):
        if p.name == "GMPDT.CodecSdk.dll":
            continue  # host-provided shared SDK
        files[p.name] = p.read_bytes()
    if entry_dll not in files:
        raise SystemExit(f"entry assembly {entry_dll} not produced by {project_dir}")
    return files

def write_package(out_dir, package_id, name, version, publisher, license_id, entry_dll, codecs, files,
                  publisher_id="", min_gmpdt_version=""):
    manifest_files = [{"path": path, "sha256": sha256(data)}
                      for path, data in sorted(files.items())]
    manifest = {
        "schemaVersion": 2, "id": package_id, "name": name, "version": version,
        "publisher": publisher, "license": license_id, "codecApi": API,
        "entryAssembly": entry_dll, "codecs": codecs, "files": manifest_files,
    }
    if publisher_id:
        manifest["publisherId"] = publisher_id
    if min_gmpdt_version:
        manifest["minGmpdtVersion"] = min_gmpdt_version
    manifest_bytes = json.dumps(manifest, indent=2, ensure_ascii=False).encode() + b"\n"
    out_path = out_dir / f"{package_id}.gmpdtcodecs"
    with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        info = zipfile.ZipInfo("manifest.json", date_time=(1980, 1, 1, 0, 0, 0))
        z.writestr(info, manifest_bytes)
        for path, data in sorted(files.items()):
            info = zipfile.ZipInfo(path, date_time=(1980, 1, 1, 0, 0, 0))
            z.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED)
    digest = sha256(out_path.read_bytes())
    print(f"{out_path.name}: {out_path.stat().st_size} bytes sha256={digest}")
    return out_path

def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--dotnet", required=True)
    ap.add_argument("--out", default=str(ROOT / "dist" / "packages"))
    ap.add_argument("--native-win", help="directory with the Windows native workers (gmpdt-image-codecs.exe etc.)")
    ap.add_argument("--native-linux", help="directory with the Linux native workers")
    ap.add_argument("--skip-build", action="store_true")
    args = ap.parse_args()
    out_dir = pathlib.Path(args.out).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    root_license = (ROOT / "LICENSE").read_bytes()

    projects = {
        "legacy": ROOT / "plugins" / "Gmpdt.LegacyCodecs",
        "modern": ROOT / "plugins" / "Gmpdt.ModernCodecs",
        "sample": ROOT / "plugins" / "Gmpdt.SampleCodecs",
        "misbehaving": ROOT / "plugins" / "Gmpdt.MisbehavingCodecs",
    }
    published = {}
    if not args.skip_build:
        for key, proj in projects.items():
            published[key] = build_project(args.dotnet, proj / f"{proj.name}.csproj")
    else:
        for key, proj in projects.items():
            published[key] = ROOT / "dist" / "plugin-publish" / proj.name

    # Legacy package (pure managed, no exclusive dependencies).
    files = collect_managed(published["legacy"], "Gmpdt.LegacyCodecs.dll")
    files["LICENSE.txt"] = root_license
    write_package(out_dir, "gmpdt-legacy-image-formats", "Legacy Image Formats", "2.0.0",
                  "GMPDT Project", "GPL-3.0-or-later", "Gmpdt.LegacyCodecs.dll", LEGACY_CODECS, files,
                  publisher_id="gmpdt", min_gmpdt_version="2.0.0")

    # Modern package (managed + native workers per platform).
    files = collect_managed(published["modern"], "Gmpdt.ModernCodecs.dll")
    files["LICENSE.txt"] = root_license
    unified = ROOT / "licenses" / "unified"
    for lic in ("CharLS.Managed-0.9.0-LICENSE.md", "CoreJ2K-2.3.3.91-LICENSE.txt", "QOY-LICENSE.txt"):
        src = unified / lic
        if src.exists():
            files[f"licenses/{lic}"] = src.read_bytes()
    for lic in sorted((ROOT / "licenses" / "native").glob("*.txt")):
        files[f"licenses/native/{lic.name}"] = lic.read_bytes()
    for rid, native_dir in (("win-x64", args.native_win), ("linux-x64", args.native_linux)):
        if not native_dir:
            continue
        nd = pathlib.Path(native_dir)
        for p in sorted(nd.rglob("*")):
            if not p.is_file():
                continue
            rel = p.relative_to(nd).as_posix()
            if rel.endswith(".pdb"):
                continue
            if rel.startswith("licenses/"):
                files[f"licenses/native/{pathlib.Path(rel).name}"] = p.read_bytes()
            elif "/" not in rel:
                files[f"runtimes/{rid}/native/{rel}"] = p.read_bytes()
    write_package(out_dir, "gmpdt-modern-image-formats", "Modern Image Formats", "2.0.0",
                  "GMPDT Project", "GPL-3.0-or-later", "Gmpdt.ModernCodecs.dll", MODERN_CODECS, files,
                  publisher_id="gmpdt", min_gmpdt_version="2.0.0")

    # Sample third-party package.
    files = collect_managed(published["sample"], "Gmpdt.SampleCodecs.dll")
    files["LICENSE.txt"] = root_license
    write_package(out_dir, "sample-xyz-codec", "Sample Grayscale", "1.0.0",
                  "Example Author", "GPL-3.0-or-later", "Gmpdt.SampleCodecs.dll", SAMPLE_CODECS, files,
                  publisher_id="example", min_gmpdt_version="2.0.0")

    # Test-only misbehaving codecs (isolation tests; never ship publicly).
    misbehaving_codecs = [
        codec("test.ok", "Test OK", [".testok"], can_encode=False),
        codec("test.fs", "Test FS Escape", [".testfs"], can_encode=False),
        codec("test.net", "Test Network", [".testnet"], can_encode=False),
        codec("test.memhog", "Test Memory Hog", [".testmem"], can_encode=False),
        codec("test.loop", "Test Infinite Loop", [".testloop"], can_encode=False),
        codec("test.crash", "Test Crash", [".testcrash"], can_encode=False),
        codec("test.xyzcontender", "XYZ Contender (priority)", [".xyz"], can_encode=False, priority=10),
    ]
    files = collect_managed(published["misbehaving"], "Gmpdt.MisbehavingCodecs.dll")
    files["LICENSE.txt"] = root_license
    write_package(out_dir, "misbehaving-test-codecs", "Misbehaving Test Codecs", "1.0.0",
                  "GMPDT Tests", "GPL-3.0-or-later", "Gmpdt.MisbehavingCodecs.dll", misbehaving_codecs, files,
                  publisher_id="test", min_gmpdt_version="2.0.0")

if __name__ == "__main__":
    main()
