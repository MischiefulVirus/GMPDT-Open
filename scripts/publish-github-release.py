#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Publish a GMPDT release to GitHub in both updater-compatible forms.

Dual-track publishing (the permanent fix for updater discovery):
- a semantic-version release ``vX.Y.Z`` whose assets carry versioned names
  (``GMPDT-vX.Y.Z-win-x64.zip`` etc.), and
- an updater alias release ``unified-<short7>`` (lightweight tag at the same
  commit) whose assets use the canonical names the in-app updater expects
  (``GMPDT-win-x64.zip``, ``GMPDT-linux-x64.tar.gz``, ``GMPDT-source.zip``,
  ``SHA256SUMS.txt``).

Every archive is validated with scripts/validate-updater-package.py before
anything is uploaded. Releases are created if missing; assets are uploaded
with --clobber one file per gh invocation (bulk lists drop arguments when
passed through some shells). Requires `gh` authenticated (GH_TOKEN).
"""
import argparse
import hashlib
import json
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parents[1]


def run(cmd, check=True):
    result = subprocess.run(cmd, capture_output=True, text=True)
    if check and result.returncode != 0:
        raise SystemExit(f"command failed: {' '.join(cmd)}\n{result.stdout[-1500:]}\n{result.stderr[-1500:]}")
    return result


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_sums(pairs, dest):
    lines = [f"{digest}  {name}" for name, digest in sorted(pairs)]
    dest.write_text("\n".join(lines) + "\n", encoding="ascii")
    return dest


def verify_release_tag(repo, tag, expected_sha, *, allow_missing=False):
    ref = run(["gh", "api", f"repos/{repo}/git/ref/tags/{tag}"], check=False)
    if ref.returncode != 0:
        if allow_missing and re.search(r"\bHTTP 404\b", ref.stderr):
            return
        raise SystemExit(f"could not verify tag {tag}; refusing to publish")
    obj = json.loads(ref.stdout).get("object", {})
    # For manually pushed annotated semver tags, verify the tagged commit.
    for _ in range(8):
        if obj.get("type") != "tag":
            break
        obj = json.loads(run(["gh", "api",
                              f"repos/{repo}/git/tags/{obj['sha']}"]).stdout).get("object", {})
    if obj.get("type") != "commit" or obj.get("sha") != expected_sha:
        raise SystemExit(
            f"tag {tag} does not resolve to {expected_sha}; refusing to overwrite its assets")


def ensure_release(repo, tag, title, notes_path, *, expected_sha):
    exists = run(["gh", "release", "view", tag, "--repo", repo], check=False).returncode == 0
    verify_release_tag(repo, tag, expected_sha, allow_missing=not exists)
    if not exists:
        # CI may outlive the main commit it started on. Never target a moving ref.
        run(["gh", "release", "create", tag, "--repo", repo, "--title", title,
             "--notes-file", str(notes_path), "--target", expected_sha])
        verify_release_tag(repo, tag, expected_sha)
    return f"https://github.com/{repo}/releases/tag/{tag}"

def upload(repo, tag, files):
    for f in files:
        run(["gh", "release", "upload", tag, "--repo", repo, str(f), "--clobber"])


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--repo", default="lowonopsec/GMPDT-Open")
    ap.add_argument("--commit", required=True, help="full 40-hex commit being released")
    ap.add_argument("--version", help="semantic version X.Y.Z (from a v* tag or workflow_dispatch)")
    ap.add_argument("--win-dir", required=True, help="directory with win-x64 candidate artifacts")
    ap.add_argument("--linux-dir", required=True, help="directory with linux-x64 candidate artifacts")
    ap.add_argument("--win-offline-dir", help="directory with win-x64 offline (runtime) artifacts")
    ap.add_argument("--linux-offline-dir", help="directory with linux-x64 offline artifacts")
    args = ap.parse_args()
    if not re.fullmatch(r"[0-9a-f]{40}", args.commit):
        raise SystemExit("--commit must be 40 lowercase hex characters")
    unified_tag = "unified-" + args.commit[:7]
    win_dir, linux_dir = pathlib.Path(args.win_dir), pathlib.Path(args.linux_dir)
    win_zip = win_dir / "GMPDT-win-x64.zip"
    linux_tar = linux_dir / "GMPDT-linux-x64.tar.gz"
    sources = [win_dir / "GMPDT-source.zip", linux_dir / "GMPDT-source.zip"]
    source_zip = next((p for p in sources if p.exists()), None)
    if not win_zip.exists() or not linux_tar.exists() or source_zip is None:
        raise SystemExit(f"candidate archives missing under {win_dir} / {linux_dir}")

    # 1. Validate updater compatibility BEFORE publishing anything.
    for archive, rid, sums in [
        (win_zip, "win-x64", win_dir / "GMPDT-win-x64-SHA256SUMS.txt"),
        (linux_tar, "linux-x64", linux_dir / "GMPDT-linux-x64-SHA256SUMS.txt"),
    ]:
        run([sys.executable, str(ROOT / "scripts" / "validate-updater-package.py"),
             "--archive", str(archive), "--rid", rid, "--commit", args.commit,
             "--tag", unified_tag,
             *(["--checksums", str(sums)] if sums.exists() else [])])
    print(f"updater validation passed for unified tag {unified_tag}")

    # 2. Ensure the lightweight unified tag exists at this commit.
    ref_check = subprocess.run(
        ["gh", "api", f"repos/{args.repo}/git/ref/tags/{unified_tag}"],
        capture_output=True, text=True)
    if ref_check.returncode != 0:
        run(["gh", "api", "--method", "POST", f"repos/{args.repo}/git/refs",
             "-f", f"ref=refs/tags/{unified_tag}", "-f", f"sha={args.commit}"])
        print(f"created lightweight tag {unified_tag}")
    else:
        ref = json.loads(ref_check.stdout)
        if ref.get("object", {}).get("sha") != args.commit:
            raise SystemExit(f"tag {unified_tag} exists but does not point at {args.commit}; refusing to move it")

    canonical_sums_pairs = [(linux_tar.name, sha256(linux_tar)),
                            (source_zip.name, sha256(source_zip)),
                            (win_zip.name, sha256(win_zip))]
    with tempfile.TemporaryDirectory(prefix="gmpdt-release-") as tmp:
        tmp = pathlib.Path(tmp)
        win_runtime = (pathlib.Path(args.win_offline_dir) / "GMPDT-win-x64-with-runtime.zip") if args.win_offline_dir else None
        win_setup_src = (pathlib.Path(args.win_offline_dir) / "GMPDT-setup-win-x64.exe") if args.win_offline_dir else None
        linux_runtime = (pathlib.Path(args.linux_offline_dir) / "GMPDT-linux-x64-with-runtime.tar.gz") if args.linux_offline_dir else None
        win_runtime = win_runtime if win_runtime and win_runtime.exists() else None
        linux_runtime = linux_runtime if linux_runtime and linux_runtime.exists() else None
        win_setup_src = win_setup_src if win_setup_src and win_setup_src.exists() else None

        # The alias is published LAST: GitHub's /releases/latest follows the most
        # recently created release, and installed updaters require that latest
        # release to be the unified-* alias. Creating the semver release after
        # it would hide the update from earlier builds.
        # 3. Semantic-version release (versioned asset names), when a version is given.
        if args.version:
            version = args.version.lstrip("v")
            if not re.fullmatch(r"\d+\.\d+\.\d+", version):
                raise SystemExit(f"bad semantic version: {args.version}")
            semver_tag = "v" + version
            def versioned(src, suffix):
                dst = tmp / f"GMPDT-v{version}-{suffix}"
                shutil.copy2(src, dst)
                return dst
            semver_assets = [
                versioned(win_zip, "win-x64.zip"),
                versioned(linux_tar, "linux-x64.tar.gz"),
                versioned(source_zip, "source.zip"),
            ]
            pairs = [(p.name, sha256(p)) for p in list(semver_assets)]
            if win_runtime:
                r = versioned(win_runtime, "win-x64-with-runtime.zip"); semver_assets.append(r); pairs.append((r.name, sha256(r)))
            if linux_runtime:
                r = versioned(linux_runtime, "linux-x64-with-runtime.tar.gz"); semver_assets.append(r); pairs.append((r.name, sha256(r)))
            if win_setup_src:
                s = versioned(win_setup_src, "win-x64-setup.exe"); semver_assets.append(s); pairs.append((s.name, sha256(s)))
            semver_sums = write_sums(pairs, tmp / "SHA256SUMS.txt")
            semver_notes = tmp / "semver-notes.md"
            semver_notes.write_text(
                f"## GMPDT {version}\n\n"
                f"= commit `{args.commit}`. This semantic-version release is mirrored by the "
                f"updater-compatible `{unified_tag}` release with canonical asset names, "
                "so in-app updaters from earlier builds detect this update.\n")
            semver_url = ensure_release(args.repo, semver_tag, f"GMPDT {version}", semver_notes,
                                        expected_sha=args.commit)
            upload(args.repo, semver_tag, semver_assets + [semver_sums])
            print("semver release:", semver_url)


        # 4. Updater alias release (canonical asset names).
        alias_notes = tmp / "alias-notes.md"
        alias_notes.write_text(
            f"## GMPDT {unified_tag} (updater-compatible)\n\n"
            f"Updater-discovery release for commit `{args.commit}`. "
            "Contains the canonical portable archives the in-app updater "
            "installs. See the matching semantic-version release for details.\n")
        alias_url = ensure_release(args.repo, unified_tag,
                                   f"GMPDT {unified_tag}", alias_notes, expected_sha=args.commit)
        alias_sums = write_sums(canonical_sums_pairs, tmp / "SHA256SUMS.txt")
        alias_assets = [win_zip, linux_tar, source_zip, alias_sums]
        if win_setup_src:
            alias_assets.append(win_setup_src)
        upload(args.repo, unified_tag, alias_assets)
        print("alias release:", alias_url)

if __name__ == "__main__":
    main()
