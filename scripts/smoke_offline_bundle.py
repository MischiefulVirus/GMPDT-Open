# SPDX-License-Identifier: GPL-3.0-or-later
"""Smoke the real user-facing launcher/installer on a dedicated GitHub-hosted runner."""
import json
import os
import re
from pathlib import Path
import signal
import subprocess
import time


def editor_pid(app):
    # The tiny Windows bootstrapper exits immediately. Match the actual child by full path,
    # never by name alone and never close a pre-existing editor in another directory.
    query = "$p=Get-Process -Name GMPDT -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $env:GMPDT_SMOKE_EDITOR}; if($p){$p.Id}"
    result = subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", query],
                            env={**os.environ, "GMPDT_SMOKE_EDITOR": str(app)}, capture_output=True, text=True, timeout=10)
    ids = [int(n) for n in result.stdout.splitlines() if n.strip().isdigit()]
    return ids[0] if len(ids) == 1 else None


def smoke_start(folder, version, scratch):
    windows = os.name == "nt"
    suffix = ".exe" if windows else ""
    runtime = folder / "runtime"
    fake = str(scratch / "deliberately missing runtime")
    trace = scratch / "editor-host.log"
    state = scratch / "settings"
    state.mkdir()
    env = {**os.environ, "DOTNET_ROOT": fake, "DOTNET_ROOT_X64": fake, "DOTNET_MULTILEVEL_LOOKUP": "0",
           "DOTNET_HOST_TRACE": "1", "DOTNET_HOST_TRACEFILE": str(trace), "GMPDT_DISABLE_UPDATE_CHECKS": "1",
           "APPDATA": str(state), "LOCALAPPDATA": str(state), "XDG_CONFIG_HOME": str(state),
           "XDG_DATA_HOME": str(state), "XDG_STATE_HOME": str(state)}
    env.pop("GMPDT_BACKEND", None)
    # Probe arguments containing spaces. PPM isn't a stock supported format; use an actual tiny RGB PNG.
    import base64
    picture = scratch / "picture with a space.png"
    picture.write_bytes(base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAIAAAASFvFNAAAAEElEQVR4nGP4z8AAQQxwFgBB0gX7h/C5SAAAAABJRU5ErkJggg=="))
    cmd = [folder / ("GMPDT" + suffix), "--enable-mcp", picture]
    started = subprocess.Popen(cmd, cwd=scratch, env=env)
    pid = None if windows else started.pid
    try:
        deadline = time.monotonic() + 65
        while time.monotonic() < deadline:
            if windows and pid is None:
                pid = editor_pid(folder / "app/GMPDT.exe")
            if pid:
                try:
                    reply = subprocess.run([runtime / ("dotnet" + suffix), folder / "app/mcp/GMPDT.Mcp.dll",
                                            "--pid", str(pid), "call", "get_state", "{}"],
                                           capture_output=True, timeout=4, text=True, errors="replace")
                    if reply.returncode == 0:
                        data = json.loads(reply.stdout)
                        if data.get("ok") and picture.name in json.dumps(data.get("value", {})):
                            break
                except (subprocess.TimeoutExpired, json.JSONDecodeError):
                    pass
            time.sleep(.45)
        else:
            raise RuntimeError("Outer launcher did not open the given image in the live editor via MCP")
        # DOTNET_ROOT in the parent was unusable. Confirm the child did not fall back to installed .NET.
        private = str(runtime / "shared/Microsoft.NETCore.App" / version).replace("\\", "/").casefold()
        recorded = trace.read_text(encoding="utf-8", errors="replace").replace("\\", "/").casefold()
        if private not in recorded:
            raise RuntimeError("Editor host trace does not contain the bundled Microsoft.NETCore.App path")
        print("Opened the named document via the actual outer launcher and verified the private runtime:", version)
    finally:
        if windows:
            observed = editor_pid(folder / "app/GMPDT.exe")
            if observed is not None and observed == pid:
                os.kill(observed, signal.SIGTERM)
        elif started.poll() is None:
            started.terminate()
        started.wait(timeout=15)


def windows_association_probe(extracted, installed, version):
    """Inspect only this edition's shell registration in the ephemeral Windows runner."""
    import winreg

    marker = (extracted / "app/BUILD-INFO.txt").read_text(encoding="utf-8").splitlines()[0]
    sha = marker.split()[1]
    edition = f"{sha[:7]}-dotnet-{version}"
    progid = f"GMPDT.Image.{edition}"
    registered = f"GMPDT-{edition}"
    capability = rf"Software\GMPDT\Editions\{edition}\Capabilities"
    definition = Path(__file__).resolve().parents[1] / "packaging/bootstrap/WindowsImageAssociations.iss"
    extensions = re.findall(r'Software\\Classes\\(\.[a-z0-9]+)\\OpenWithProgids"', definition.read_text(encoding="utf-8"))
    if not extensions:
        raise RuntimeError("Missing Windows association expectations")

    def read(key, name=""):
        try:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, key) as handle:
                return winreg.QueryValueEx(handle, name)
        except FileNotFoundError:
            return None

    def defaults():
        return {
            ext: (
                read(rf"Software\Classes\{ext}"),
                read(rf"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoice", "ProgId"),
            ) for ext in extensions
        }

    original = defaults()

    def check(is_installed):
        if defaults() != original:
            raise RuntimeError("Installer changed an existing Windows default image app")
        expected = [
            (r"Software\RegisteredApplications", registered, capability),
            (capability, "ApplicationName", f"GMPDT ({edition})"),
            (rf"Software\Classes\{progid}\shell\open\command", "", f'"{installed / "GMPDT.exe"}" "%1"'),
        ]
        for ext in extensions:
            expected.extend([
                (rf"Software\Classes\{ext}\OpenWithProgids", progid, ""),
                (capability + r"\FileAssociations", ext, progid),
            ])
        for key, name, value in expected:
            if read(key, name) != ((value, winreg.REG_SZ) if is_installed else None):
                raise RuntimeError(f"Unexpected GMPDT association after {'install' if is_installed else 'uninstall'}: {key} ({name})")
    return check


def smoke_archive_and_installer(archive, setup, version, tmp, unpack):
    extracted = tmp / "extracted offline download"
    unpack(archive, extracted)
    archive_scratch = tmp / "archive-smoke"
    archive_scratch.mkdir()
    smoke_start(extracted / "GMPDT", version, archive_scratch)
    if not setup:
        return
    installed = tmp / "new install with spaces"
    flags = ["/VERYSILENT", "/NORESTART", "/SUPPRESSMSGBOXES", "/NOICONS"]
    occupied = tmp / "not empty"
    occupied.mkdir()
    keep = occupied / "keep.txt"
    keep.write_bytes(b"mine")
    if subprocess.run([setup, *flags, "/DIR=" + str(occupied)], timeout=90).returncode == 0:
        raise RuntimeError("Setup unexpectedly accepted a nonempty destination")
    if keep.read_bytes() != b"mine" or list(occupied.iterdir()) != [keep]:
        raise RuntimeError("Setup touched files in a nonempty destination")
    check_associations = windows_association_probe(extracted / "GMPDT", installed, version)
    check_associations(False)
    subprocess.run([setup, *flags, "/DIR=" + str(installed)], check=True, timeout=180)
    check_associations(True)
    installed_scratch = tmp / "installer-smoke"
    installed_scratch.mkdir()
    smoke_start(installed, version, installed_scratch)
    note = installed / "not-installer-owned.txt"
    note.write_bytes(b"keep this")
    uninstallers = list(installed.glob("unins*.exe"))
    if len(uninstallers) != 1:
        raise RuntimeError("Uninstaller not found")
    subprocess.run([uninstallers[0], *flags], check=True, timeout=120)
    deadline = time.monotonic() + 15
    while (installed / "GMPDT.exe").exists() and time.monotonic() < deadline:
        time.sleep(.25)
    if note.read_bytes() != b"keep this" or (installed / "GMPDT.exe").exists():
        raise RuntimeError("Per-user uninstall failed or removed a user-owned file")
    check_associations(False)
