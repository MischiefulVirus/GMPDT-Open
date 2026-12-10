#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Validate a GMPDT portable archive against the in-app updater's rules.

Mirrors, independently of the C# implementation:
- UpdateFeed discovery (tag form is checked by --tag when given), and
- UpdateStaging.ValidatePayload: required editor/bridge/updater files,
  exact 3-line BUILD-INFO.txt, and PACKAGE-FILES.txt inventory equality;
plus archive safety basics (entry count/names) and optional SHA256SUMS
verification. Exits nonzero with a clear message on any failure, so CI
can gate publication on it. This script never publishes anything.
"""
import argparse
import hashlib
import io
import re
import sys
import tarfile
import zipfile

REQUIRED = [
    "GMPDT.Linux.dll", "GMPDT.Linux.deps.json", "GMPDT.Linux.runtimeconfig.json",
    "mcp/GMPDT.Mcp.dll", "PACKAGE-FILES.txt", "BUILD-INFO.txt",
    "updater/GMPDT.UpdateHelper.dll",
    "updater/GMPDT.UpdateHelper.deps.json", "updater/GMPDT.UpdateHelper.runtimeconfig.json",
]


def fail(message):
    raise SystemExit(f"validate-updater-package: {message}")


def read_payload(archive):
    """Return {relative_path: bytes} for payload files under GMPDT/."""
    files = {}
    if archive.suffix == ".zip":
        with zipfile.ZipFile(archive) as z:
            names = z.namelist()
            if len(names) > 4096:
                fail("archive entry count exceeds updater limits")
            for name in names:
                if not name.startswith("GMPDT/") or name.endswith("/"):
                    fail(f"unexpected archive entry outside GMPDT/: {name}")
                rel = name[len("GMPDT/"):]
                if rel in files:
                    fail(f"duplicate archive entry: {rel}")
                files[rel] = z.read(name)
    else:
        with tarfile.open(archive) as t:
            members = [m for m in t.getmembers() if m.isfile()]
            if len(members) > 4096:
                fail("archive entry count exceeds updater limits")
            for m in members:
                if not m.name.startswith("GMPDT/"):
                    fail(f"unexpected archive entry outside GMPDT/: {m.name}")
                rel = m.name[len("GMPDT/"):]
                if rel in files:
                    fail(f"duplicate archive entry: {rel}")
                files[rel] = t.extractfile(m).read()
    for rel in files:
        parts = rel.split("/")
        if any(p in ("", ".", "..") or "\\" in p for p in parts):
            fail(f"unsafe archive entry path: {rel}")
    return files


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--archive", required=True, help="GMPDT-win-x64.zip or GMPDT-linux-x64.tar.gz")
    ap.add_argument("--rid", required=True, choices=["win-x64", "linux-x64"])
    ap.add_argument("--commit", required=True, help="full 40-hex commit the archive was built from")
    ap.add_argument("--tag", help="release tag being published (must be unified-<commit[:7]> when given)")
    ap.add_argument("--checksums", help="optional SHA256SUMS.txt to verify the archive line against")
    args = ap.parse_args()

    if not re.fullmatch(r"[0-9a-f]{40}", args.commit):
        fail("--commit must be 40 lowercase hex characters")
    if args.tag is not None and args.tag != "unified-" + args.commit[:7]:
        fail(f"tag '{args.tag}' is not discoverable by existing updaters (expected unified-{args.commit[:7]})")

    suffix = ".exe" if args.rid == "win-x64" else ""
    launcher = "GMPDT.exe" if args.rid == "win-x64" else "GMPDT"
    required = [launcher, f"mcp/GMPDT.Mcp{suffix}", f"updater/GMPDT.UpdateHelper{suffix}"] + REQUIRED

    files = read_payload(__import__("pathlib").Path(args.archive))
    missing = [r for r in required if r not in files]
    if missing:
        fail(f"payload is missing required files: {missing}")

    expected_info = (
        f"Commit: {args.commit}\n"
        f"Runtime: {args.rid}\n"
        "Configuration: framework-dependent unified distribution\n"
    )
    actual_info = files["BUILD-INFO.txt"].decode("utf-8", errors="replace")
    if actual_info.splitlines() != expected_info.splitlines() or not actual_info.endswith("\n"):
        fail(f"BUILD-INFO.txt must be exactly:\n{expected_info}got:\n{actual_info!r}")

    inventory = files["PACKAGE-FILES.txt"].decode("utf-8", errors="strict").splitlines()
    if len(inventory) != len(set(inventory)):
        fail("PACKAGE-FILES.txt contains duplicates")
    if set(inventory) != set(files):
        fail(f"PACKAGE-FILES.txt does not match payload files (only in inventory: {sorted(set(inventory) - set(files))[:5]}, "
             f"only in payload: {sorted(set(files) - set(inventory))[:5]})")

    if args.checksums:
        import pathlib
        sums = pathlib.Path(args.checksums).read_text().splitlines()
        name = pathlib.Path(args.archive).name
        want = hashlib.sha256(pathlib.Path(args.archive).read_bytes()).hexdigest()
        found = [ln.split()[0] for ln in sums if len(ln.split()) == 2 and ln.split()[1] == name]
        if found != [want]:
            fail(f"SHA256SUMS.txt has no correct line for {name}")

    print(f"OK {args.archive}: updater discovery + staging validation passed "
          f"(commit {args.commit[:7]}, {len(files)} payload files)")


if __name__ == "__main__":
    main()
