#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Hosted package smoke for the actual detached update helper and restarted editor."""
import hashlib
import os
import struct
from pathlib import Path
import select
import shutil
import signal
import subprocess
import tempfile
import time


def windows_process_api():
    import ctypes
    from ctypes import wintypes

    class ProcessEntry(ctypes.Structure):
        _fields_ = [
            ("size", wintypes.DWORD), ("usage", wintypes.DWORD), ("pid", wintypes.DWORD),
            ("default_heap", ctypes.c_size_t), ("module", wintypes.DWORD),
            ("threads", wintypes.DWORD), ("parent_pid", wintypes.DWORD),
            ("priority", wintypes.LONG), ("flags", wintypes.DWORD),
            ("name", wintypes.WCHAR * 260),
        ]

    kernel = ctypes.WinDLL("kernel32", use_last_error=True)

    def bind(name, result, *arguments):
        method = getattr(kernel, name)
        method.restype = result
        method.argtypes = arguments
        return method

    return (ctypes, wintypes, ProcessEntry,
            bind("CreateToolhelp32Snapshot", wintypes.HANDLE, wintypes.DWORD, wintypes.DWORD),
            bind("Process32FirstW", wintypes.BOOL, wintypes.HANDLE, ctypes.POINTER(ProcessEntry)),
            bind("Process32NextW", wintypes.BOOL, wintypes.HANDLE, ctypes.POINTER(ProcessEntry)),
            bind("CloseHandle", wintypes.BOOL, wintypes.HANDLE),
            bind("OpenProcess", wintypes.HANDLE, wintypes.DWORD, wintypes.BOOL, wintypes.DWORD),
            bind("QueryFullProcessImageNameW", wintypes.BOOL, wintypes.HANDLE, wintypes.DWORD,
                 wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)),
            bind("GetProcessTimes", wintypes.BOOL, wintypes.HANDLE,
                 *[ctypes.POINTER(wintypes.FILETIME)] * 4),
            bind("TerminateProcess", wintypes.BOOL, wintypes.HANDLE, wintypes.UINT),
            bind("WaitForSingleObject", wintypes.DWORD, wintypes.HANDLE, wintypes.DWORD))


def process_identity(pid, windows):
    if not windows:
        stat = Path(f"/proc/{pid}/stat").read_text(encoding="ascii")
        return int(stat[stat.rindex(")") + 1:].split()[19])
    ctypes, types, _, _, _, _, close, open_process, _, times, _, _ = windows_process_api()
    handle = open_process(0x1000, False, pid)
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        created, departed, kernel, user = (types.FILETIME() for _ in range(4))
        if not times(handle, *(ctypes.byref(t) for t in (created, departed, kernel, user))):
            raise ctypes.WinError(ctypes.get_last_error())
        # FILETIME counts 100 ns from 1601, DateTime ticks from 0001.
        return (created.dwHighDateTime << 32) + created.dwLowDateTime + 504911232000000000
    finally:
        close(handle)


def matching_editor_pid(parent_pid, executable, windows):
    if windows:
        ctypes, _, entry_type, snapshot, first, next_, close, *_ = windows_process_api()
        handle = snapshot(0x00000002, 0)  # TH32CS_SNAPPROCESS
        if handle == ctypes.c_void_p(-1).value:
            raise ctypes.WinError(ctypes.get_last_error())
        candidates = []
        try:
            entry = entry_type()
            entry.size = ctypes.sizeof(entry)
            found = first(handle, ctypes.byref(entry))
            while found:
                if entry.parent_pid == parent_pid and entry.name.casefold() == executable.name.casefold():
                    candidates.append(entry.pid)
                found = next_(handle, ctypes.byref(entry))
        finally:
            close(handle)
    else:
        candidates = set()
        # The .NET helper may start the editor on a worker thread.
        for children in Path(f"/proc/{parent_pid}/task").glob("*/children"):
            try:
                candidates.update(map(int, children.read_text(encoding="ascii").split()))
            except FileNotFoundError:
                continue
        if not candidates and not Path(f"/proc/{parent_pid}").exists():
            # The helper can exit before final cleanup. This absolute fixture path
            # is unique to the private temporary install and never a user's app.
            candidates = {int(p.name) for p in Path("/proc").iterdir() if p.name.isdecimal()}
    for pid in candidates:
        if act_on_editor(pid, executable, windows, terminate=False):
            return pid
    return None


def act_on_editor(pid, executable, windows, terminate):
    """Confirm the OS process handle still points at this fixture before signaling."""
    if windows:
        ctypes, types, _, _, _, _, close, open_process, query, _, kill, wait = windows_process_api()
        access = 0x1000 | (0x100001 if terminate else 0)
        handle = open_process(access, False, pid)
        if not handle:
            return False
        try:
            buffer = ctypes.create_unicode_buffer(32768)
            size = types.DWORD(len(buffer))
            if not query(handle, 0, buffer, ctypes.byref(size)) or Path(buffer.value) != executable:
                return False
            if terminate and kill(handle, 1):
                wait(handle, 5000)
            return True
        finally:
            close(handle)
    try:
        fd = os.pidfd_open(pid)
        try:
            if Path(os.readlink(f"/proc/{pid}/exe")) != executable:
                return False
            if terminate:
                signal.pidfd_send_signal(fd, signal.SIGTERM)
                if not select.select([fd], [], [], 5)[0]:
                    signal.pidfd_send_signal(fd, signal.SIGKILL)
                    select.select([fd], [], [], 5)
            return True
        finally:
            os.close(fd)
    except ProcessLookupError:
        return False
    except (FileNotFoundError, PermissionError):
        return False


def stop(proc):
    if proc is not None and proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=5)


def release_content_seal(staging):
    """Independent model of the editor's content commitment, from the original fixture."""
    seal = hashlib.sha256(b"GMPDT/payload/v1\0")
    files = sorted((p.relative_to(staging).as_posix(), p) for p in staging.rglob("*") if p.is_file())
    for name, path in files:
        relative = name.encode("utf-8")
        seal.update(struct.pack("<iq", len(relative), path.stat().st_size))
        seal.update(relative)
        with path.open("rb") as output:
            seal.update(hashlib.file_digest(output, "sha256").digest())
    return seal.hexdigest()


def smoke_detached_update(staging, rid, sha, env, call_bridge):
    if os.environ.get("GITHUB_ACTIONS") != "true" or os.environ.get("GITHUB_SHA") != sha:
        raise RuntimeError("Native detached-update smoke is only for the dedicated release runner")
    content_seal = release_content_seal(staging)
    windows = rid == "win-x64"
    old_sha = "0" * 40
    launcher = "GMPDT.exe" if windows else "GMPDT"
    helper_name = "GMPDT.UpdateHelper.exe" if windows else "GMPDT.UpdateHelper"
    bridge_name = "GMPDT.Mcp.exe" if windows else "GMPDT.Mcp"
    with tempfile.TemporaryDirectory(prefix="gmpdt-detached-update-") as scratch:
        base = Path(scratch).resolve()
        installed, payload, runner = (base / name for name in ("installed", "payload", "runner"))
        shutil.copytree(staging, installed)
        shutil.copytree(staging, payload)
        shutil.copytree(staging / "updater", runner)
        new_metadata = (payload / "BUILD-INFO.txt").read_bytes()
        old_metadata = new_metadata.replace(sha.encode("ascii"), old_sha.encode("ascii"), 1)
        if old_metadata == new_metadata:
            raise RuntimeError("The detached fixture lacks exact build provenance")
        (installed / "BUILD-INFO.txt").write_bytes(old_metadata)
        ready = runner / "install-ready"
        app = installed / launcher
        bridge = installed / "mcp" / bridge_name
        creation_flags = subprocess.CREATE_NO_WINDOW if windows else 0
        editor = helper = restarted_pid = None
        with (base / "detached.log").open("w+b") as log:
            try:
                editor = subprocess.Popen([app, "--enable-mcp"], cwd=installed, env=env,
                                          stdout=log, stderr=subprocess.STDOUT)
                timeout = time.monotonic() + 20
                while time.monotonic() < timeout:
                    if editor.poll() is not None:
                        raise RuntimeError("Detached fixture editor exited before update")
                    if call_bridge(bridge, editor.pid, "get_state", optional=True, timeout=2) is not None:
                        break
                else:
                    raise RuntimeError("Detached fixture editor did not answer MCP")
                helper = subprocess.Popen(
                    [runner / helper_name, installed, payload, old_sha, sha, rid,
                     str(editor.pid), str(process_identity(editor.pid, windows)), ready, content_seal],
                    cwd=runner, env=dict(env, GMPDT_UPDATE_REENABLE_MCP="1"),
                    stdout=log, stderr=subprocess.STDOUT, creationflags=creation_flags,
                )
                time.sleep(.2)
                if helper.poll() is not None or (installed / "BUILD-INFO.txt").read_bytes() != old_metadata:
                    raise RuntimeError("Detached updater did not wait for the editor")
                # Exercise the helper's real process/marker handshake with a synthetic approval.
                # This fixture has no user data; desktop save and cancel behavior are covered separately.
                with ready.open("xb"):
                    pass
                stop(editor)
                deadline = time.monotonic() + 15
                while time.monotonic() < deadline:
                    restarted_pid = matching_editor_pid(helper.pid, app, windows)
                    if restarted_pid is not None or helper.poll() is not None:
                        break
                    time.sleep(.05)
                if helper.wait(timeout=5) != 0 or restarted_pid is None:
                    raise RuntimeError("Detached updater did not launch the installed candidate")
                if (runner / "install-result.txt").read_text(encoding="ascii").strip() != "applied":
                    raise RuntimeError("Detached updater did not report a successful replacement")
                backups = list(base.glob(".gmpdt-previous-*"))
                if (len(backups) != 1 or (backups[0] / "BUILD-INFO.txt").read_bytes() != old_metadata
                        or (installed / "BUILD-INFO.txt").read_bytes() != new_metadata):
                    raise RuntimeError("Detached updater did not preserve the previous build")
                deadline = time.monotonic() + 12
                while time.monotonic() < deadline:
                    if call_bridge(bridge, restarted_pid, "get_state", optional=True, timeout=2) is not None:
                        break
                    time.sleep(.1)
                else:
                    raise RuntimeError("The restarted candidate did not answer MCP")
                print("Detached updater restarted the packaged editor and retained its previous copy")
            except Exception:
                log.seek(0)
                print(log.read(6000).decode("utf-8", errors="replace"))
                raise
            finally:
                try:
                    if helper is not None and restarted_pid is None:
                        restarted_pid = matching_editor_pid(helper.pid, app, windows)
                finally:
                    try:
                        stop(helper)
                        if restarted_pid is not None:
                            act_on_editor(restarted_pid, app, windows, terminate=True)
                        elif helper is not None:
                            recent = matching_editor_pid(helper.pid, app, windows)
                            if recent is not None:
                                act_on_editor(recent, app, windows, terminate=True)
                    finally:
                        stop(editor)
