# SPDX-License-Identifier: GPL-3.0-or-later
"""Gather attribution for the actual locked-in RID payload, without network access."""
import argparse
import base64
import hashlib
import json
import re
import shutil
import sys
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath
from zipfile import BadZipFile, ZipFile

REPO = Path(__file__).resolve().parents[1]
BUNDLED = REPO / "licenses" / "unified"
LEGACY = REPO / "licenses" / "third-party"
NOTICE_NAME = re.compile(r"^(licen[cs]e|notice|copyright|copying|ofl|third[-_ ]?party[-_ ]?notices)([._ -]|$)", re.I)
PACKAGE_KEY = re.compile(r"^[a-z0-9_.-]+/[a-z0-9_.+-]+$", re.I)
EXACT_DOWNLOAD = re.compile(r"^\[([^\s,\]]+),\s*\1\]$")
REQUIRE_NATIVE_NOTICE = ("skiasharp.nativeassets.", "harfbuzzsharp.nativeassets.")


def die(message):
    raise ValueError(message)


def localname(tag):
    return tag.rsplit("}", 1)[-1]


def source_record(meta):
    record = next((child.attrib for child in meta if localname(child.tag) == "repository"), None)
    return record or {}


def pinned(package, source):
    name, version = package.casefold().split("/")
    repo = source.get("url", "").lower().rstrip("/").removesuffix(".git")
    rev = source.get("commit")
    # A package upgrade or source move requires explicit review, not notice reuse.
    if repo == "https://github.com/avaloniaui/avalonia" and version == "12.2.1" and rev == "f82550b9cd828c89a362de308cf57e433b6f147f":
        names = ["Avalonia-12.2.1-LICENSE.md", "Avalonia-12.2.1-NOTICE.md"]
        if name == "avalonia.fonts.inter":
            names.append("Inter-3.019-OFL.txt")
        return [BUNDLED / item for item in names]
    lookup = {
        ("microcom.runtime/0.11.7", "https://github.com/kekekeks/microcom", "cd2fa3c89525fbe7b46bd13f9ec8c77bd829e815"): "MicroCom.Runtime-0.11.7-LICENSE.txt",
        ("nwayland/0.11.0", "https://github.com/kekekeks/nwayland", "2c37c6f84c45e2e0428221b24ff486187e8ae873"): "NWayland-0.11.0-LICENSE.md",
        ("tmds.dbus.protocol/0.94.1", "https://github.com/tmds/tmds.dbus", "b4a7fed0b878f74cb54f7cca84d2889af4e596ba"): "Tmds.DBus.Protocol-0.94.1-COPYING.txt",
        ("avalonia.buildservices/12.0.0", "https://github.com/avaloniaui/avalonia.buildservices", "685c3525eec51a4e96903c1b163b5a0c6aaf2709"): "Avalonia.BuildServices-12.0.0-LICENSE.txt",
        ("charls.managed/0.9.0", "https://github.com/team-charls/charls-dotnet", "39f4ff5cbd6856906fe8b5078e8bfac2bb8dc7c9"): "CharLS.Managed-0.9.0-LICENSE.md",
        ("corej2k/2.3.3.91", "https://github.com/cinderblocks/corej2k", "4405df86bcd3c41bca9e0c12f3094209834bbba7"): "CoreJ2K-2.3.3.91-LICENSE.txt",
    }
    if name == "qrcoder" and version == "1.7.0":
        return [LEGACY / "QRCoder-LICENSE.txt", LEGACY / "QRCoder.txt"]
    item = lookup.get((package.casefold(), repo, rev))
    return [BUNDLED / item] if item else []


def discover(paths, rid, published_files):
    packages = {}
    host_versions = set()
    for path in paths:
        assets = json.loads(path.read_text(encoding="utf-8-sig"))
        by_tfm = [(target.split("/", 1)[0], entries) for target, entries in assets["targets"].items()
                  if target.endswith("/" + rid)]
        if len(by_tfm) != 1:
            die(f"{path}: expected one resolved target for {rid}, found {len(by_tfm)}")
        framework, runtime = by_tfm[0]
        roots = [Path(folder) for folder in assets["packageFolders"]]
        for key, entry in runtime.items():
            if entry.get("type") != "package":
                continue
            if key.casefold().startswith("magick."):
                die(f"{path}: distribution restores {key}; rebuild with EnableMagickCodecs=false")
            lib = assets["libraries"][key]
            payload = [member for field in ("runtime", "native", "resources")
                       for member in entry.get(field, {}) if PurePosixPath(member).name != "_._"]
            if not payload:
                continue
            # For nominal RID entries SDK may omit files it excludes (e.g. native PDBs).
            if not any(PurePosixPath(member).name.casefold() in published_files for member in payload):
                continue
            add(packages, key, roots, lib["sha512"])
        for dep in assets["project"]["frameworks"][framework].get("downloadDependencies", []):
            key = dep["name"].casefold()
            version_match = EXACT_DOWNLOAD.fullmatch(dep["version"])
            if not version_match:
                die(f"{path}: {dep['name']} download is not exact: {dep['version']}")
            version = version_match[1]
            if key == "microsoft.netcore.app.host." + rid:
                host_versions.add(version)
                # On-target SDKs carry the host in packs/ instead of the NuGet cache.
                continue
            if key == "qrcoder" and "qrcoder.dll" in published_files:
                add(packages, f"{dep['name']}/{version}", roots, None)
                continue
            die(f"{path}: unreviewed download dependency {dep['name']}/{version}")
    if "qrcoder.dll" in published_files and not any(x.startswith("qrcoder/") for x in packages):
        die("QRCoder.dll is shipped but missing from resolved packages or PackageDownload")
    return packages, host_versions


def add(packages, key, roots, digest):
    if not PACKAGE_KEY.fullmatch(key):
        die(f"invalid package key {key!r}")
    normalized = key.casefold()
    old = packages.get(normalized)
    if old and old[2] and digest and old[2] != digest:
        die(f"conflicting NuGet digests for {key}")
    packages[normalized] = (key, list(dict.fromkeys((old[1] if old else []) + roots)),
                            digest or (old[2] if old else None))


def read_package(key, roots, expected):
    package, version = key.casefold().split("/")
    rel = Path(package) / version / f"{package}.{version}.nupkg"
    src = next((root / rel for root in roots if (root / rel).is_file()), None)
    if not src:
        die(f"missing restored archive {rel}")
    archive_digest = base64.b64encode(hashlib.sha512(src.read_bytes()).digest()).decode("ascii")
    # The signed archive's wire hash and NuGet's unsigned payload content hash
    # are distinct. Compare each with its corresponding cached restore value.
    cache_hash = src.with_suffix(".nupkg.sha512")
    if not cache_hash.is_file() or clean_hash(cache_hash.read_text(encoding="utf-8-sig").strip()) != archive_digest:
        die(f"archive SHA-512 does not match NuGet cache for {key}")
    restore_meta = json.loads((src.parent / ".nupkg.metadata").read_text(encoding="utf-8-sig"))
    if expected and clean_hash(restore_meta.get("contentHash")) != clean_hash(expected):
        die(f"package content hash does not match restore graph for {key}")
    with ZipFile(src) as package_zip:
        nuspec = [item for item in package_zip.namelist() if item.endswith(".nuspec") and "/" not in item]
        if len(nuspec) != 1:
            die(f"expected one nuspec in {key}")
        root = ET.fromstring(package_zip.read(nuspec[0]))
        meta = next(node for node in root if localname(node.tag) == "metadata")
        license_node = next((node for node in meta if localname(node.tag) == "license"), None)
        license_value = license_node.text if license_node is not None else None
        license_type = license_node.get("type") if license_node is not None else None
        entries = set()
        for item in package_zip.namelist():
            if item.endswith("/"):
                continue
            basename = PurePosixPath(item).name
            if NOTICE_NAME.match(basename) and not item.startswith(("_rels/", "package/")):
                entries.add(item)
        if license_type == "file":
            if license_value not in package_zip.namelist():
                die(f"{key}: nuspec license file {license_value!r} is absent")
            entries.add(license_value)
        notes = {}
        for item in sorted(entries):
            filename = PurePosixPath(item).name
            if filename in notes:
                die(f"{key}: duplicate notice filename {filename!r}")
            notes[filename] = package_zip.read(item)
        repository = source_record(meta)
    additions = pinned(key, repository)
    if not additions and not any(re.match(r"^(licen[cs]e|copying|ofl)([._ -]|$)", note, re.I) for note in notes):
        if license_type != "file" or license_value is None:
            die(f"{key}: no full license in NuGet and no verified pinned publisher notice")
    if package.startswith(REQUIRE_NATIVE_NOTICE) and not any(re.match(r"^third[-_ ]?party[-_ ]?notices", n, re.I) for n in notes):
        die(f"{key}: required native third-party notices are missing")
    for note in additions:
        if not note.is_file():
            die(f"{key}: missing pinned notice {note.name}")
        notes[note.name] = note.read_bytes()
    if any(not data.strip() for data in notes.values()):
        die(f"{key}: found an empty required notice")
    return notes, repository, archive_digest


def clean_hash(value):
    return value.removeprefix("sha512-") if value else ""


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--rid", choices=("win-x64", "linux-x64"), required=True)
    cli.add_argument("--output", required=True, type=Path)
    cli.add_argument("--assets", required=True, type=Path, action="append")
    cli.add_argument("--publish", required=True, type=Path, action="append")
    cli.add_argument("--apphost-version", choices=("10.0.15",))
    args = cli.parse_args()
    if args.output.exists():
        die(f"output already exists: {args.output}")
    for folder in args.publish:
        if not folder.is_dir():
            die(f"publish folder does not exist: {folder}")
    published_files = {f.name.casefold() for folder in args.publish
                       for f in folder.rglob("*") if f.is_file()}
    if any(name.startswith("magick.") for name in published_files):
        die("Magick payload found in publish folder")
    packages, restored_host_versions = discover(args.assets, args.rid, published_files)
    if not packages or not any(key.startswith("avalonia/") for key in packages):
        die("no resolved Avalonia payload matched the publish folder")
    launchers = {"gmpdt", "gmpdt.linux", "gmpdt.mcp", "gmpdt.exe", "gmpdt.linux.exe", "gmpdt.mcp.exe"}
    needs_apphost = bool(launchers & published_files)
    if needs_apphost and not args.apphost_version:
        die("native .NET launcher found; pass --apphost-version for its license and native notices")
    if restored_host_versions - {args.apphost_version}:
        die(f"NuGet restored different .NET apphost versions: {sorted(restored_host_versions)}")

    records = []
    for package, roots, digest in sorted(packages.values(), key=lambda record: record[0].casefold()):
        notes, repo, archive_digest = read_package(package, roots, digest)
        records.append((package, notes, repo, archive_digest))
    args.output.mkdir(parents=True)
    lines = [f"# GMPDT dependency attribution ({args.rid})",
             "",
             "Applicable publisher copyright/license/notice text is reproduced in the listed folders.",
             "This inventory records the restored packages mapped to published binary names.",
             "The separately installed .NET runtime is not bundled.", "", "## Packages", ""]
    for key, notes, source, digest in records:
        folder = key.replace("/", "-")
        dest = args.output / folder
        dest.mkdir()
        for name, payload in notes.items():
            (dest / name).write_bytes(payload)
        url = source.get("url")
        commit = source.get("commit")
        lines.append(f"- **{key}** — [{folder}]({folder}/); NuGet SHA-512 (base64) `{digest}`."
                     + (f" Source: {url}" + (f" @ `{commit}`." if commit else ".") if url else ""))
    pinned_copies = sorted(LEGACY.glob("Palette-*.txt"))
    if "paintclone.core.dll" in published_files:
        pinned_copies.append(BUNDLED / "QOY-LICENSE.txt")
    if needs_apphost:
        for kind in ("LICENSE", "THIRD-PARTY-NOTICES"):
            pinned_copies.append(BUNDLED / f"dotnet-apphost-{args.apphost_version}-{kind}.txt")
        lines.extend(["", f"Apphost: .NET {args.apphost_version}; pinned source https://github.com/dotnet/runtime/tree/v{args.apphost_version}."])
    for note in pinned_copies:
        shutil.copyfile(note, args.output / note.name)
    lines.extend(["", "See the distributed project LICENSE, MCP license, SDK license, and exact matching project source."])
    (args.output / "DEPENDENCIES.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"Collected notices for {len(packages)} {args.rid} runtime packages in {args.output}")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError, StopIteration, ET.ParseError, BadZipFile) as error:
        print(f"collect-unified-notices: {error}", file=sys.stderr)
        raise SystemExit(1)
