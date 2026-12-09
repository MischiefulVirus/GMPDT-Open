#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Assemble and optionally smoke-test one exact GMPDT release candidate; never publish."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tarfile
import tempfile
import time
import zipfile
import zlib

ROOT = Path(__file__).resolve().parents[1]


def call_bridge(bridge, pid, tool, args=None, optional=False):
    result = subprocess.run(
        [bridge, "--pid", str(pid), "call", tool, json.dumps(args or {})],
        text=True, capture_output=True, timeout=15,
    )
    if optional and result.returncode:
        return None
    if result.returncode:
        raise RuntimeError(f"{tool} failed: {result.stderr.strip()} {result.stdout[:600]}")
    reply = json.loads(result.stdout)
    if not reply.get("ok"):
        raise RuntimeError(f"{tool} did not succeed")
    return reply["value"]


def precision_fixture(path):
    """Write a tiny authored .gmp16 v2 file with exact, asymmetric 16-bit values."""
    width, height = 4, 3

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))

    def png(color_type, pixel_samples):
        header = struct.pack(">IIBBBBB", width, height, 16, color_type, 0, 0, 0)
        samples = b"".join(struct.pack(">H", value) for value in pixel_samples)
        scanlines = (b"\0" + samples * width) * height
        return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(scanlines)) + chunk(b"IEND", b"")

    manifest = {"Version": 2, "Layers": [{"Name": "Precision mask", "Visible": True,
                "Opacity": 65535, "HasMask": True}]}
    with zipfile.ZipFile(path, "w") as project:
        project.writestr("gmpdt-precision.json", json.dumps(manifest))
        project.writestr("layer-0.png", png(6, (0x1235, 0x6789, 0xABCD, 0xFFFF)))
        project.writestr("mask-0.png", png(0, (0x2345,)))
    return {"bitDepth": 16, "width": width, "height": height, "layerCount": 1, "enabledMaskCount": 1}


def smoke(staging, rid):
    windows = rid == "win-x64"
    app = staging / ("GMPDT.exe" if windows else "GMPDT")
    bridge = staging / "mcp" / ("GMPDT.Mcp.exe" if windows else "GMPDT.Mcp")
    with tempfile.TemporaryDirectory(prefix="gmpdt-release-smoke-") as scratch:
        base = Path(scratch)
        settings = base / "settings"
        settings.mkdir()
        data = base / "data"
        data.mkdir()
        env = dict(os.environ, XDG_CONFIG_HOME=str(settings), XDG_DATA_HOME=str(data),
                   LOCALAPPDATA=str(settings), APPDATA=str(settings))
        env.pop("GMPDT_BACKEND", None)
        fixture = base / "Precision smoke.gmp16"
        expected_precision = precision_fixture(fixture)
        with (base / "editor.log").open("w+b") as log:
            editor = subprocess.Popen([app, "--enable-mcp", str(fixture)], cwd=staging, env=env,
                                      stdout=log, stderr=subprocess.STDOUT)
            try:
                for attempt in range(20):
                    if editor.poll() is not None:
                        break
                    state = call_bridge(bridge, editor.pid, "get_state", optional=True)
                    if state and state.get("activePrecision") is not None:
                        actual_precision = state["activePrecision"]
                        if any(actual_precision.get(key) != value for key, value in expected_precision.items()):
                            raise RuntimeError(f"Packaged editor returned unexpected precision state: {actual_precision}")
                        break
                    time.sleep(.25)
                else:
                    raise RuntimeError("The packaged editor never exposed the expected active masked 16-bit project over MCP")
                if editor.poll() is not None:
                    raise RuntimeError("The packaged editor exited before startup")
                call_bridge(bridge, editor.pid, "new_image",
                            {"width": 32, "height": 24, "transparent": True, "name": "release-smoke"})
                call_bridge(bridge, editor.pid, "paint_stroke",
                            {"points": [{"x": 10, "y": 10}], "size": 8, "hardness": 100,
                             "color": "#FF0000", "antialias": False})
                pixel = call_bridge(bridge, editor.pid, "sample_pixel", {"x": 10, "y": 10})
                if pixel["color"] != "#FFFF0000":
                    raise RuntimeError(f"Packaged editor returned unexpected pixel: {pixel}")
                for suffix, signature in [("ora", b"PK"), ("png", b"\x89PNG"), ("gif", b"GIF")]:
                    out = base / f"candidate.{suffix}"
                    call_bridge(bridge, editor.pid, "save_as", {"path": str(out)})
                    with out.open("rb") as exported:
                        if exported.read(len(signature)) != signature:
                            raise RuntimeError(f"Invalid {suffix} output")
                call_bridge(bridge, editor.pid, "open_image", {"path": str(base / "candidate.ora")})
                preview = call_bridge(bridge, editor.pid, "get_preview", {"maxSize": 64})
                if preview.get("mimeType") != "image/png" or not preview.get("data"):
                    raise RuntimeError("Missing PNG preview")
            except Exception:
                log.seek(0)
                print(log.read(6000).decode("utf-8", errors="replace"))
                raise
            finally:
                if editor.poll() is None:
                    editor.terminate()
                    try:
                        editor.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        editor.kill()
                        editor.wait(timeout=5)


def check_framework_dependent(staging, stem):
    config = json.loads((staging / f"{stem}.runtimeconfig.json").read_text())["runtimeOptions"]
    if config.get("includedFrameworks") or not (config.get("framework") or config.get("frameworks")):
        raise RuntimeError(f"{stem} does not declare a separately installed .NET runtime")
    deps = json.loads((staging / f"{stem}.deps.json").read_text())["libraries"]
    if any("magick" in name.lower() for name in deps):
        raise RuntimeError(f"{stem} depends on Magick.NET in the portable distribution profile")


def checksum(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--rid", required=True, choices=["win-x64", "linux-x64"])
    for label in ("editor", "bridge", "notices", "output"):
        ap.add_argument("--" + label, required=True, type=Path)
    ap.add_argument("--run-editor", action="store_true",
                    help="Only on dedicated hosted CI, inside Xvfb on Linux")
    args = ap.parse_args()
    if args.run_editor and os.environ.get("GITHUB_ACTIONS") != "true":
        raise RuntimeError("Native package smoke runs only on the dedicated GitHub Actions runner")
    sha = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    if subprocess.check_output(["git", "status", "--porcelain", "--untracked-files=no"],
                               cwd=ROOT, text=True).strip():
        raise RuntimeError("Release candidates require a clean tracked source tree")
    if not args.notices.is_dir() or not any(p.is_file() for p in args.notices.rglob("*")):
        raise RuntimeError("Distribution-specific dependency notices are missing")
    args.output.resolve().mkdir(parents=True, exist_ok=True)
    output = args.output.resolve()
    stem = "GMPDT-" + args.rid
    with tempfile.TemporaryDirectory(prefix="gmpdt-candidate-") as tmp:
        staging = Path(tmp) / "GMPDT"
        shutil.copytree(args.editor, staging)
        shutil.copytree(args.bridge, staging / "mcp")
        check_framework_dependent(staging, "GMPDT.Linux")
        check_framework_dependent(staging / "mcp", "GMPDT.Mcp")
        if any("magick" in p.name.lower() for p in staging.rglob("*") if p.is_file()):
            raise RuntimeError("Unexpected Magick file in portable payload")
        windows = args.rid == "win-x64"
        extension = ".exe" if windows else ""
        launcher = staging / ("GMPDT" + extension)
        (staging / ("GMPDT.Linux" + extension)).rename(launcher)
        if not windows:
            launcher.chmod(0o755)
            (staging / "mcp/GMPDT.Mcp").chmod(0o755)
        for rel in ("LICENSE", "docs/MCP.md", "docs/LICENSING.md", "docs/AVALONIA-PACKAGING.md"):
            shutil.copy2(ROOT / rel, staging)
        shutil.copytree(args.notices, staging / "third-party-notices")
        shutil.copy2(ROOT / "Mcp/LICENSE", staging / "MCP-LICENSE.txt")
        shutil.copy2(ROOT / "PluginSdk/LICENSE", staging / "PLUGIN-SDK-LICENSE.txt")
        (staging / "BUILD-INFO.txt").write_text(
            f"Commit: {sha}\nRuntime: {args.rid}\nConfiguration: framework-dependent unified distribution\n",
            encoding="utf-8",
        )
        if windows:
            archive = output / (stem + ".zip")
            with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as zipped:
                for file in sorted(staging.rglob("*")):
                    if file.is_file():
                        zipped.write(file, file.relative_to(staging.parent))
        else:
            archive = output / (stem + ".tar.gz")
            with tarfile.open(archive, "w:gz") as tar:
                tar.add(staging, arcname=staging.name)
        # Test the unpacked artifact rather than testing unarchived build output.
        unpacked = Path(tmp) / "extracted"
        shutil.unpack_archive(archive, unpacked)
        payload = unpacked / "GMPDT"
        assert (payload / launcher.name).is_file() and (payload / "mcp/GMPDT.Mcp.dll").is_file()
        if args.run_editor:
            smoke(payload, args.rid)
        source = output / "GMPDT-source.zip"
        subprocess.run(["git", "archive", "--format=zip", "--prefix=GMPDT-source/",
                        "--output", str(source), sha], cwd=ROOT, check=True)
        (output / (stem + "-SHA256SUMS.txt")).write_text(
            "".join(f"{checksum(p)}  {p.name}\n" for p in [archive, source]), encoding="ascii")


if __name__ == "__main__":
    main()
