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
import sys
import tarfile
import tempfile
import time
import zipfile
import zlib

# Keep the exact package checkout free of generated scripts/__pycache__ files.
sys.dont_write_bytecode = True
from packaged_updater_smoke import smoke_detached_update

ROOT = Path(__file__).resolve().parents[1]
INVENTORY = "PACKAGE-FILES.txt"
UPDATER = "GMPDT.UpdateHelper"


def call_bridge(bridge, pid, tool, args=None, optional=False, timeout=15, expected_error=None):
    try:
        result = subprocess.run(
            [bridge, "--pid", str(pid), "call", tool, json.dumps(args or {})],
            encoding="utf-8", errors="replace", capture_output=True, timeout=timeout,
        )
    except subprocess.TimeoutExpired:
        if optional:
            return None  # The pipe may exist before startup finishes on the UI thread.
        raise
    if expected_error is not None:
        if result.returncode:
            try:
                reply = json.loads(result.stdout)
            except json.JSONDecodeError:
                reply = {}
            if reply.get("ok") is False and expected_error in reply.get("error", ""):
                return reply["error"]
        raise RuntimeError(f"{tool} did not reject the precision target: {result.stderr.strip()} {result.stdout[:600]}")
    if optional and result.returncode:
        return None
    if result.returncode:
        raise RuntimeError(f"{tool} failed: {result.stderr.strip()} {result.stdout[:600]}")
    reply = json.loads(result.stdout)
    if not reply.get("ok"):
        raise RuntimeError(f"{tool} did not succeed")
    return reply["value"]


def wait_for_precision(bridge, editor, expected, deadline_seconds=40):
    deadline = time.monotonic() + deadline_seconds
    last_state = None
    while (remaining := deadline - time.monotonic()) > 0:
        if editor.poll() is not None:
            raise RuntimeError(f"The packaged editor exited during startup (code {editor.returncode})")
        state = call_bridge(bridge, editor.pid, "get_state", optional=True, timeout=min(3, remaining))
        if state is not None:
            last_state = state
            actual = state.get("activePrecision")
            if actual is not None:
                if any(actual.get(key) != value for key, value in expected.items()):
                    raise RuntimeError(f"Packaged editor returned unexpected precision state: {actual}")
                tabs = state.get("tabs")
                if ("layers" not in state or state["layers"] is not None or not isinstance(tabs, list)
                        or len(tabs) > 1 or any(tab.get("active") or tab.get("path") for tab in tabs)):
                    raise RuntimeError("Precision startup left an active raster or opened a rounded raster copy")
                return
        remaining = deadline - time.monotonic()
        if remaining > 0:
            time.sleep(min(.25, remaining))
    hint = "no MCP response" if last_state is None else "MCP responded but no precision tab became active"
    raise RuntimeError(f"The packaged editor did not expose the masked 16-bit project: {hint}")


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


def verify_anime_brushes(brushes, rid):
    collections = {"Anime / VN: " + name for name in (
        "Inking", "Cels", "Eyes & Hair", "Rendering", "Backgrounds", "Accents",
    )}
    anime = [brush for brush in brushes if (brush.get("collection") or "").startswith("Anime / VN: ")]
    # The bridge preserves the inferred C# Name field and explicit lowercase collection/useCase.
    names = [brush.get("Name") for brush in anime]
    if (len(anime) != 42 or not all(names) or len({name.casefold() for name in names}) != 42
            or {brush["collection"] for brush in anime} != collections
            or any(sum(brush["collection"] == group for brush in anime) != 7 for group in collections)
            or any(not brush.get("useCase") or brush.get("custom") for brush in anime)):
        raise RuntimeError("The packaged editor did not expose all 42 built-in Anime / VN brushes")
    print(f"{rid}: verified all 42 Anime / VN brushes in the extracted editor", flush=True)


def smoke(staging, rid, sha):
    windows = rid == "win-x64"
    app = staging / ("GMPDT.exe" if windows else "GMPDT")
    bridge = staging / "mcp" / ("GMPDT.Mcp.exe" if windows else "GMPDT.Mcp")
    updater = staging / "updater" / (UPDATER + (".exe" if windows else ""))
    with tempfile.TemporaryDirectory(prefix="gmpdt-release-smoke-") as scratch:
        base = Path(scratch)
        settings = base / "settings"
        settings.mkdir()
        data = base / "data"
        data.mkdir()
        env = dict(os.environ, XDG_CONFIG_HOME=str(settings), XDG_DATA_HOME=str(data),
                   XDG_STATE_HOME=str(data), LOCALAPPDATA=str(settings), APPDATA=str(settings))
        env.pop("GMPDT_BACKEND", None)
        env["GMPDT_DISABLE_UPDATE_CHECKS"] = "1"  # Package smoke never depends on GitHub.
        def run_helper(*arguments):
            return subprocess.run([updater, *arguments], cwd=base, env=env,
                                  encoding="utf-8", errors="replace", capture_output=True, timeout=20)

        for arguments in (("--self-test-install",), ("--verify-install", staging, sha, rid)):
            helper = run_helper(*arguments)
            if helper.returncode:
                raise RuntimeError(f"Packaged update helper {arguments[0]} failed: "
                                   f"{helper.stderr.strip()} {helper.stdout[:600]}")

        # Preserve a user's files by refusing to replace an install tree that
        # contains anything outside the extracted package's exact inventory.
        foreign_file = staging / "My document.ora"
        foreign_file.write_bytes(b"update smoke fixture")
        try:
            helper = run_helper("--verify-install", staging, sha, rid)
            if helper.returncode != 10:
                raise RuntimeError("Packaged updater did not reject an unowned file in the install directory")
        finally:
            foreign_file.unlink()
        smoke_detached_update(staging, rid, sha, env, call_bridge)
        fixture = base / "Precision smoke.gmp16"
        expected_precision = precision_fixture(fixture)
        with (base / "editor.log").open("w+b") as log:
            editor = subprocess.Popen([app, "--enable-mcp", str(fixture)], cwd=staging, env=env,
                                      stdout=log, stderr=subprocess.STDOUT)
            try:
                wait_for_precision(bridge, editor, expected_precision)
                call_bridge(bridge, editor.pid, "sample_pixel", {"x": 0, "y": 0},
                            expected_error="uses 16-bit precision")
                call_bridge(bridge, editor.pid, "new_image",
                            {"width": 32, "height": 24, "transparent": True, "name": "release-smoke"})
                verify_anime_brushes(call_bridge(bridge, editor.pid, "list_brushes"), rid)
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


def check_windows_gui_launcher(path):
    with path.open("rb") as app:
        if app.read(2) != b"MZ":
            raise RuntimeError("Windows launcher is not a PE executable")
        app.seek(0x3C)
        pe_offset, = struct.unpack("<I", app.read(4))
        app.seek(pe_offset)
        if app.read(4) != b"PE\0\0":
            raise RuntimeError("Windows launcher PE header is invalid")
        app.seek(pe_offset + 24 + 68)
        subsystem, = struct.unpack("<H", app.read(2))
        if subsystem != 2:  # IMAGE_SUBSYSTEM_WINDOWS_GUI
            raise RuntimeError("Windows editor apphost opens an unwanted console window")


def check_framework_dependent(staging, stem):
    config = json.loads((staging / f"{stem}.runtimeconfig.json").read_text())["runtimeOptions"]
    if config.get("includedFrameworks") or not (config.get("framework") or config.get("frameworks")):
        raise RuntimeError(f"{stem} does not declare a separately installed .NET runtime")
    deps = json.loads((staging / f"{stem}.deps.json").read_text())["libraries"]
    if any("magick" in name.lower() for name in deps):
        raise RuntimeError(f"{stem} depends on Magick.NET in the portable distribution profile")


def inventory_entries(staging):
    """Enumerate the portable package without allowing links or ambiguous paths."""
    seen = set()
    files = []
    for path in staging.rglob("*"):
        parts = path.relative_to(staging).parts
        relative = "/".join(parts)
        key = relative.casefold()
        if (key in seen or len(relative) > 512 or len(seen) >= 8192
                or any(invalid_component(part) for part in parts)
                or path.is_symlink() or path.is_junction()):
            raise RuntimeError(f"Ambiguous or unsafe package path: {relative!r}")
        seen.add(key)
        if path.is_file():
            files.append(relative)
        elif not path.is_dir():
            raise RuntimeError(f"Unsupported package entry: {relative!r}")
    if len(files) > 4096:
        raise RuntimeError("Package inventory exceeds its supported file count")
    return sorted(files)


def invalid_component(part):
    # Use the same filename rules on both platforms so that verification and
    # installation agree even when a package is assembled on another OS.
    stem = part.split(".", 1)[0].upper()
    return (not part or part in (".", "..") or len(part) > 255 or part.endswith((".", " "))
            or any(ord(c) < 32 or 127 <= ord(c) <= 159 or c in '<>:"\\|?*' for c in part)
            or stem in ("CON", "PRN", "AUX", "NUL")
            or (len(stem) == 4 and stem[:3] in ("COM", "LPT") and stem[3] in "123456789"))


def create_inventory(staging):
    if (staging / INVENTORY).exists():
        raise RuntimeError("Editor output already contains a package inventory")
    entries = sorted([*inventory_entries(staging), INVENTORY])
    for path in sorted(staging.rglob("*"), key=lambda x: len(x.parts), reverse=True):
        if path.is_dir() and not any(path.iterdir()):
            path.rmdir()
    (staging / INVENTORY).write_text("".join(entry + "\n" for entry in entries),
                                    encoding="utf-8", newline="\n")


def validate_inventory(payload):
    actual = (payload / INVENTORY).read_bytes()
    expected = "".join(entry + "\n" for entry in inventory_entries(payload)).encode("utf-8")
    if actual != expected:
        raise RuntimeError("Extracted package paths differ from the packaged inventory")


def checksum(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--rid", required=True, choices=["win-x64", "linux-x64"])
    for label in ("editor", "bridge", "updater", "notices", "output"):
        ap.add_argument("--" + label, required=True, type=Path)
    ap.add_argument("--run-editor", action="store_true",
                    help="Only on dedicated hosted CI, inside Xvfb on Linux")
    args = ap.parse_args()
    if args.run_editor and os.environ.get("GITHUB_ACTIONS") != "true":
        raise RuntimeError("Native package smoke runs only on the dedicated GitHub Actions runner")
    sha = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    if args.run_editor:
        if os.environ.get("GITHUB_SHA") != sha:
            raise RuntimeError("Checked-out commit does not match the Actions candidate SHA")
        expected_os = "Windows" if args.rid == "win-x64" else "Linux"
        if os.environ.get("RUNNER_OS") != expected_os:
            raise RuntimeError(f"Cannot smoke-test a {args.rid} package on this Actions runner")
    if subprocess.check_output(["git", "status", "--porcelain", "--untracked-files=no"],
                               cwd=ROOT, text=True).strip():
        raise RuntimeError("Release candidates require a clean tracked source tree")
    # SDK default source discovery can compile an untracked .cs or .axaml file
    # that git archive will omit. The exact workflow only creates lockfiles and
    # the two test result sets before assembly.
    unexpected = subprocess.check_output(
        ["git", "ls-files", "--others", "--exclude-standard", "-z", "--", ".",
         ":(exclude,glob)**/packages.candidate.lock.json",
         ":(exclude,glob)artifacts/test-results/*.trx",
         ":(exclude,glob)artifacts/portable-test-results/*.trx"], cwd=ROOT)
    if unexpected:
        first = unexpected.split(b"\0", 1)[0].decode("utf-8", errors="replace")
        raise RuntimeError(f"Release candidate checkout contains an unexpected untracked file: {first}")
    if not args.notices.is_dir() or not any(p.is_file() for p in args.notices.rglob("*")):
        raise RuntimeError("Distribution-specific dependency notices are missing")
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    if any(output.iterdir()):
        raise RuntimeError("Release candidate output directory must be empty")
    stem = "GMPDT-" + args.rid
    with tempfile.TemporaryDirectory(prefix="gmpdt-candidate-") as tmp:
        staging = Path(tmp) / "GMPDT"
        shutil.copytree(args.editor, staging, symlinks=True)
        shutil.copytree(args.bridge, staging / "mcp", symlinks=True)
        shutil.copytree(args.updater, staging / "updater", symlinks=True)
        check_framework_dependent(staging, "GMPDT.Linux")
        check_framework_dependent(staging / "mcp", "GMPDT.Mcp")
        check_framework_dependent(staging / "updater", UPDATER)
        if any("magick" in p.name.lower() for p in staging.rglob("*") if p.is_file()):
            raise RuntimeError("Unexpected Magick file in portable payload")
        windows = args.rid == "win-x64"
        extension = ".exe" if windows else ""
        launcher = staging / ("GMPDT" + extension)
        (staging / ("GMPDT.Linux" + extension)).rename(launcher)
        if not windows:
            launcher.chmod(0o755)
            (staging / "mcp/GMPDT.Mcp").chmod(0o755)
            (staging / "updater" / UPDATER).chmod(0o755)
            for name in ("gmpdt-image-codecs", "gmpdt-fuif-codec"):
                image_worker = staging / "native-codecs" / name
                if image_worker.is_file():
                    image_worker.chmod(0o755)
        for rel in ("LICENSE", "docs/MCP.md", "docs/LICENSING.md", "docs/AVALONIA-PACKAGING.md", "docs/THEME-NOTICES.md"):
            shutil.copy2(ROOT / rel, staging)
        shutil.copytree(args.notices, staging / "third-party-notices", symlinks=True)
        shutil.copy2(ROOT / "Mcp/LICENSE", staging / "MCP-LICENSE.txt")
        shutil.copy2(ROOT / "PluginSdk/LICENSE", staging / "PLUGIN-SDK-LICENSE.txt")
        build_info = f"Commit: {sha}\nRuntime: {args.rid}\nConfiguration: framework-dependent unified distribution\n"
        (staging / "BUILD-INFO.txt").write_text(build_info, encoding="utf-8")
        create_inventory(staging)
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
        packaged_bridge = payload / "mcp" / ("GMPDT.Mcp" + extension)
        packaged_updater = payload / "updater" / (UPDATER + extension)
        if not all(path.is_file() for path in (
            payload / launcher.name, packaged_bridge, payload / "mcp/GMPDT.Mcp.dll",
            payload / "BUILD-INFO.txt", payload / INVENTORY, packaged_updater,
            payload / "updater" / (UPDATER + ".dll"),
            payload / "updater" / (UPDATER + ".deps.json"),
            payload / "updater" / (UPDATER + ".runtimeconfig.json"),
        )):
            raise RuntimeError("Extracted archive is missing the editor, bridge, updater, inventory or build provenance")
        if (payload / "BUILD-INFO.txt").read_text(encoding="utf-8") != build_info:
            raise RuntimeError("Extracted archive build provenance differs from the checked out commit/RID")
        validate_inventory(payload)
        if windows:
            check_windows_gui_launcher(payload / launcher.name)
        if not windows and not all(host.stat().st_mode & 0o111 for host in (
                payload / launcher.name, packaged_bridge, packaged_updater)):
            raise RuntimeError("An extracted Linux apphost is not executable")
        if args.run_editor:
            smoke(payload, args.rid, sha)
        source = output / "GMPDT-source.zip"
        subprocess.run(["git", "archive", "--format=zip", "--prefix=GMPDT-source/",
                        "--output", str(source), sha], cwd=ROOT, check=True)
        (output / (stem + "-SHA256SUMS.txt")).write_text(
            "".join(f"{checksum(p)}  {p.name}\n" for p in [archive, source]), encoding="ascii")


if __name__ == "__main__":
    main()
