#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Add a private official .NET runtime around an unchanged, already-verified portable archive."""
import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import subprocess
import sys
import tarfile
import tempfile
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, build_opener
import zipfile

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parents[1]
BOOT = ROOT / "packaging/bootstrap"
META = "https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json"
ALLOWED = {"dotnetcli.blob.core.windows.net", "builds.dotnet.microsoft.com", "download.visualstudio.microsoft.com",
           "dotnetcli.azureedge.net", "ci.dot.net"}
RIDS = {"win-x64": ".zip", "linux-x64": ".tar.gz"}
MINIMUM = (10, 0, 15)


def safe_url(url):
    parsed = urlsplit(url)
    if (parsed.scheme != "https" or parsed.hostname not in ALLOWED or
        parsed.username or parsed.password or parsed.port not in (None, 443) or parsed.fragment):
        raise ValueError("Runtime download is not on an approved Microsoft HTTPS host")
    return url


class MicrosoftRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return super().redirect_request(req, fp, code, msg, headers, safe_url(newurl))


def version_tuple(value):
    if not isinstance(value, str) or not re.fullmatch(r"10\.0\.\d+", value):
        raise ValueError("Expected a stable .NET 10.0 runtime")
    return tuple(map(int, value.split(".")))


def select_runtime(metadata, rid, version=None):
    version = version or metadata["latest-runtime"]
    if metadata.get("channel-version") != "10.0" or version_tuple(version) < MINIMUM:
        raise ValueError("Runtime is older than the editor's minimum")
    tail = "dotnet-runtime-" + rid + RIDS[rid]
    matches = [f for rel in metadata["releases"] for runtime in [rel.get("runtime", {})]
               if runtime.get("version") == version for f in runtime["files"]
               if f.get("rid") == rid and f.get("name") == tail]
    if len(matches) != 1:
        raise ValueError("No unique official runtime archive: " + tail + " " + version)
    record = matches[0]
    digest = record["hash"].lower()
    if not re.fullmatch("[0-9a-f]{128}", digest):
        raise ValueError("Missing official runtime SHA-512")
    return version, safe_url(record["url"]), digest


def checked_download(response, destination, expected):
    digest = hashlib.sha512()
    count = 0
    # Open before cleanup so a pre-existing file is never removed on error.
    output = destination.open("xb")
    try:
        with output:
            while piece := response.read(1024 * 1024):
                count += len(piece)
                if count > 192 * 1024 * 1024:
                    raise ValueError("Unexpected runtime download size")
                digest.update(piece)
                output.write(piece)
        if not count or digest.hexdigest() != expected:
            raise ValueError("Official .NET runtime SHA-512 did not match")
    except Exception:
        destination.unlink(missing_ok=True)
        raise


def unpack(archive, dest):
    dest.mkdir()
    if archive.name.endswith(".zip"):
        with zipfile.ZipFile(archive) as z:
            for item in z.infolist():
                name = PurePosixPath(item.filename)
                if (name.is_absolute() or ".." in name.parts or "\\" in item.filename or ":" in item.filename
                        or stat.S_ISLNK(item.external_attr >> 16)):
                    raise ValueError("Invalid ZIP member")
            z.extractall(dest)
    else:
        # Python's data filter rejects escaping paths and special device entries.
        with tarfile.open(archive, "r:gz") as t:
            t.extractall(dest, filter="data")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sha256(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def build(args):
    windows = args.rid == "win-x64"
    require(windows == (os.name == "nt"), "Build this distribution on its native OS")
    require(args.portable.name == "GMPDT-" + args.rid + RIDS[args.rid],
            "Expected the exact framework-dependent portable archive")
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    require(not any(output.iterdir()), "Offline output directory must be empty")
    opener = build_opener(MicrosoftRedirect())
    with opener.open(META, timeout=45) as response:
        raw = response.read(16 * 1024 * 1024 + 1)
        require(len(raw) <= 16 * 1024 * 1024, "Runtime metadata too large")
    version, url, digest = select_runtime(json.loads(raw), args.rid, args.runtime_version)
    with tempfile.TemporaryDirectory(prefix="gmpdt-offline-") as name:
        tmp = Path(name)
        extracted = tmp / "portable"
        unpack(args.portable, extracted)
        app = extracted / "GMPDT"
        marker = (app / "BUILD-INFO.txt").read_text(encoding="utf-8").splitlines()
        require(len(marker) == 3 and re.fullmatch(r"Commit: [0-9a-f]{40}", marker[0])
                and marker[1:] == ["Runtime: " + args.rid, "Configuration: framework-dependent unified distribution"],
                "Input does not have the expected portable provenance")
        sha = marker[0].split()[1]
        if os.environ.get("GITHUB_ACTIONS") == "true":
            require(sha == os.environ.get("GITHUB_SHA"), "Portable input has the wrong commit")
        require((app / "PACKAGE-FILES.txt").is_file(), "Missing portable updater inventory")
        stage = tmp / "bundle" / "GMPDT"
        stage.mkdir(parents=True)
        app.rename(stage / "app")  # The editor's update lease and replacement scope remain app/ only.
        source = tmp / ("official-dotnet-runtime" + RIDS[args.rid])
        with opener.open(url, timeout=120) as response:
            checked_download(response, source, digest)
        runtime = stage / "runtime"
        unpack(source, runtime)
        suffix = ".exe" if windows else ""
        require((runtime / ("dotnet" + suffix)).is_file() and
                (runtime / "shared/Microsoft.NETCore.App" / version / "System.Private.CoreLib.dll").is_file() and
                (runtime / "host/fxr" / version / ("hostfxr.dll" if windows else "libhostfxr.so")).is_file(),
                "Incomplete official runtime layout")
        notice_names = {p.name.lower() for p in runtime.iterdir() if p.is_file()}
        require("license.txt" in notice_names and "thirdpartynotices.txt" in notice_names, "Missing Microsoft notices")
        (stage / "RUNTIME-INFO.txt").write_text(
            f"Runtime: Microsoft.NETCore.App {version}\nRID: {args.rid}\nSource: {url}\nSHA512: {digest}\n"
            f"Editor commit: {sha}\nPortable input SHA256: {sha256(args.portable)}\n", encoding="utf-8")
        shutil.copyfile(BOOT / "USING-THE-BUNDLE.txt", stage / "START-HERE.txt")
        launcher = stage / ("GMPDT" + suffix)
        if windows:
            launcher_source = tmp / "OfflineLauncher.cs"
            shutil.copyfile(BOOT / "OfflineLauncher.cs.in", launcher_source)
            csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
            subprocess.run([csc, "/nologo", "/optimize+", "/target:winexe", "/platform:x64",
                            "/r:System.Windows.Forms.dll", "/win32icon:" + str(ROOT / "GMPDT.ico"),
                            "/out:" + str(launcher), launcher_source], check=True)
        else:
            shutil.copyfile(BOOT / "GMPDT.sh", launcher)
            launcher.chmod(0o755)
        archive = output / ("GMPDT-" + args.rid + "-with-runtime" + RIDS[args.rid])
        if windows:
            with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=5) as z:
                for file in sorted(stage.rglob("*")):
                    if file.is_file():
                        z.write(file, file.relative_to(stage.parent))
        else:
            with tarfile.open(archive, "w:gz", compresslevel=5) as t:
                t.add(stage, arcname="GMPDT")
        setup = None
        if windows and args.iscc:
            subprocess.run([args.iscc, "/Qp", "/DEdition=" + sha[:7] + "-dotnet-" + version,
                            "/DSourceDir=" + str(stage), "/DOutputDirPath=" + str(output),
                            "/DAppIcon=" + str(ROOT / "GMPDT.ico"), BOOT / "OfflineSetup.iss"], check=True)
            setup = output / "GMPDT-setup-win-x64.exe"
            require(setup.is_file(), "Missing offline installer")
        if args.smoke:
            require(os.environ.get("GITHUB_ACTIONS") == "true" and
                    os.environ.get("RUNNER_OS") == ("Windows" if windows else "Linux"),
                    "Only run GUI/installer smoke in a dedicated native CI runner")
            from smoke_offline_bundle import smoke_archive_and_installer
            smoke_archive_and_installer(archive, setup, version, tmp, unpack)
        sums = list(sorted(output.iterdir()))
        (output / ("SHA256SUMS-offline-" + args.rid + ".txt")).write_text(
            "".join(f"{sha256(file)}  {file.name}\n" for file in sums), encoding="utf-8")
        print(f"Built {archive.name}: {sha[:7]}, private .NET {version}, verified upstream SHA-512 {digest}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rid", choices=RIDS, required=True)
    parser.add_argument("--portable", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--runtime-version", help="Pin the exact 10.0 patch (default: latest stable in official metadata)")
    parser.add_argument("--iscc", type=Path, help="Native Inno Setup 6 compiler for per-user Windows setup")
    parser.add_argument("--smoke", action="store_true")
    build(parser.parse_args())
