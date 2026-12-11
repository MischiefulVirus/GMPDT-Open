#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Publish one updater-compatible GMPDT release with all public downloads."""

import argparse
import hashlib
import json
import pathlib
import re
import subprocess
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parents[1]


def run(cmd, check=True):
    result = subprocess.run(cmd, capture_output=True, text=True)
    if check and result.returncode != 0:
        raise SystemExit(f"command failed: {' '.join(cmd)}\n{result.stdout[-1500:]}\n{result.stderr[-1500:]}")
    return result


def missing(result):
    return bool(re.search(r"HTTP 404\b|release not found", result.stderr, re.I))


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def recorded_checksums(files, destination):
    destination.write_text("".join(f"{sha256(p)}  {p.name}\n" for p in sorted(files, key=lambda p: p.name)),
                           encoding="ascii")
    return destination


def verify_tag(repo, tag, expected_sha, *, allow_missing=False):
    ref = run(["gh", "api", f"repos/{repo}/git/ref/tags/{tag}"], check=False)
    if ref.returncode != 0:
        if allow_missing and re.search(r"\bHTTP 404\b", ref.stderr):
            return False
        raise SystemExit(f"could not verify tag {tag}; refusing to publish")
    obj = json.loads(ref.stdout).get("object", {})
    if obj.get("type") != "commit" or obj.get("sha") != expected_sha:
        raise SystemExit(f"tag {tag} must be a lightweight tag for {expected_sha}; refusing to move it")
    return True


def ensure_draft(repo, tag, commit, title, notes):
    exists = verify_tag(repo, tag, commit, allow_missing=True)
    current = run(["gh", "release", "view", tag, "--repo", repo, "--json", "isDraft"], check=False)
    if current.returncode == 0:
        if not exists or json.loads(current.stdout).get("isDraft") is not True:
            raise SystemExit(f"release {tag} is already public or unverified; refusing to replace its assets")
        return
    if not missing(current):
        raise SystemExit(f"could not establish release state for {tag}; refusing to publish")
    if not exists:
        run(["gh", "api", "--method", "POST", f"repos/{repo}/git/refs",
             "-f", f"ref=refs/tags/{tag}", "-f", f"sha={commit}"])
    verify_tag(repo, tag, commit)
    run(["gh", "release", "create", tag, "--repo", repo, "--verify-tag", "--draft",
         "--title", title, "--notes-file", str(notes)])


def publish(args):
    if not re.fullmatch(r"[0-9a-f]{40}", args.commit):
        raise SystemExit("--commit must be 40 lowercase hex characters")
    if not re.fullmatch(r"\d+\.\d+\.\d+", args.version):
        raise SystemExit("--version must be X.Y.Z")
    tag = f"unified-{args.commit[:7]}"
    if args.trigger_tag and args.trigger_tag != tag:
        raise SystemExit(f"trigger tag {args.trigger_tag} must match {tag}")

    win, linux = pathlib.Path(args.win_dir), pathlib.Path(args.linux_dir)
    win_offline, linux_offline = pathlib.Path(args.win_offline_dir), pathlib.Path(args.linux_offline_dir)
    win_zip, linux_tar = win / "GMPDT-win-x64.zip", linux / "GMPDT-linux-x64.tar.gz"
    source = next((folder / "GMPDT-source.zip" for folder in (win, linux)
                   if (folder / "GMPDT-source.zip").is_file()), win / "GMPDT-source.zip")
    assets = [win_zip, linux_tar, source, win_offline / "GMPDT-setup-win-x64.exe",
              win_offline / "GMPDT-win-x64-with-runtime.zip",
              linux_offline / "GMPDT-linux-x64-with-runtime.tar.gz"]
    validation = [(win_zip, "win-x64", win / "GMPDT-win-x64-SHA256SUMS.txt"),
                  (linux_tar, "linux-x64", linux / "GMPDT-linux-x64-SHA256SUMS.txt")]
    absent = [str(p) for p in assets + [entry[2] for entry in validation]
              if not p.is_file() or p.stat().st_size == 0]
    if absent:
        raise SystemExit("release inputs missing or empty: " + ", ".join(absent))
    for archive, rid, sums in validation:
        run([sys.executable, str(ROOT / "scripts" / "validate-updater-package.py"),
             "--archive", str(archive), "--rid", rid, "--commit", args.commit,
             "--tag", tag, "--checksums", str(sums)])

    title = f"GMPDT {args.version}"
    with tempfile.TemporaryDirectory(prefix="gmpdt-release-") as tmp:
        tmp = pathlib.Path(tmp)
        notes = tmp / "release-notes.md"
        notes.write_text(
            f"## {title}\n\n"
            f"Source commit: `{args.commit}`.\n\n"
            "Use the Windows Setup download or the Linux archive with .NET included for a fresh install. "
            "The smaller portable archives are used by the in-app updater and require an installed runtime.\n\n"
            "If a previous build does not discover the update, install this release manually into a fresh folder. "
            "Keep your projects outside the application folder.\n", encoding="utf-8")
        sums = recorded_checksums(assets, tmp / "SHA256SUMS.txt")
        ensure_draft(args.repo, tag, args.commit, title, notes)
        for f in [*assets, sums]:
            run(["gh", "release", "upload", tag, "--repo", args.repo, str(f), "--clobber"])
        verify_tag(args.repo, tag, args.commit)
        run(["gh", "release", "edit", tag, "--repo", args.repo, "--title", title,
             "--notes-file", str(notes), "--draft=false", "--latest"])
    print(f"https://github.com/{args.repo}/releases/tag/{tag}")


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--repo", default="lowonopsec/GMPDT-Open")
    ap.add_argument("--commit", required=True)
    ap.add_argument("--version", required=True)
    ap.add_argument("--trigger-tag")
    for folder in ("win-dir", "linux-dir", "win-offline-dir", "linux-offline-dir"):
        ap.add_argument("--" + folder, required=True)
    publish(ap.parse_args())


if __name__ == "__main__":
    main()
