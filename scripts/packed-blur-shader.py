# SPDX-License-Identifier: GPL-3.0-or-later
"""Verify or stage GMPDT's checked-in PackedBlur SPIR-V embedding."""
import argparse
import base64
import binascii
import hashlib
import json
from pathlib import Path
import re
import struct
import subprocess
import sys
import tempfile
import textwrap


ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "src/Gmpdt.Core/GpuShaders/PackedBlur.comp"
EMBED = ROOT / "src/Gmpdt.Core/PackedBlurSpirv.g.cs"
LOCK = Path(__file__).with_name("packed-blur-shader.lock.json")
TARGET = "vulkan1.0"
FLAGS = ["-V", "--target-env", TARGET, "-Os"]
MAX_SPIRV_BYTES = 256 * 1024
MAX_EMBED_BYTES = 512 * 1024
PAYLOAD = re.compile(r'Convert\.FromBase64String\(\n        """\n([A-Za-z0-9+/=\n ]+)\n        """\);')
SHA256 = re.compile(r"[a-f0-9]{64}")


def read_bounded(path, maximum):
    with path.open("rb") as stream:
        result = stream.read(maximum + 1)
    if not 0 < len(result) <= maximum:
        raise ValueError(f"{path.name}: expected 1–{maximum} bytes")
    return result


def read_lf(path, maximum):
    result = read_bounded(path, maximum).replace(b"\r\n", b"\n")
    if b"\r" in result:
        raise ValueError(f"{path.name}: bare carriage return")
    result.decode("utf-8")
    return result


def sha(data):
    return hashlib.sha256(data).hexdigest()


def check_header(payload):
    if not 20 <= len(payload) <= MAX_SPIRV_BYTES or len(payload) % 4:
        raise ValueError("SPIR-V must be a bounded, word-aligned binary")
    magic, version, _, bound, schema = struct.unpack_from("<5I", payload)
    if magic != 0x07230203 or version != 0x00010000 or bound == 0 or schema != 0:
        raise ValueError("expected a little-endian SPIR-V 1.0 module (Vulkan 1.0)")


def render_cs(payload):
    wrapped = "\n".join("        " + line for line in textwrap.wrap(
        base64.b64encode(payload).decode("ascii"), width=100))
    return ('// SPDX-License-Identifier: GPL-3.0-or-later\n'
            '// Generated from GpuShaders/PackedBlur.comp with glslangValidator -V --target-env vulkan1.0 -Os.\n'
            '// Shader is fixed application data; no external or plugin shader can reach the Vulkan backend.\n'
            'using System;\n\nnamespace PaintClone;\n\ninternal static class PackedBlurSpirv\n{\n'
            '    internal static byte[] Decode() => Convert.FromBase64String(\n        """\n'
            + wrapped + '\n        """);\n}\n')


def read_embed():
    text = read_lf(EMBED, MAX_EMBED_BYTES).decode("utf-8")
    match = PAYLOAD.search(text)
    if not match:
        raise ValueError("PackedBlurSpirv.g.cs contains no canonical base64 embedding")
    payload = base64.b64decode("".join(match[1].split()), validate=True)
    check_header(payload)
    if text != render_cs(payload):
        raise ValueError("PackedBlurSpirv.g.cs format differs from deterministic generator output")
    return payload


def build_lock(source, payload, banner):
    return {"schema": 1, "target": TARGET, "glslang_flags": FLAGS,
            "glslang_version": banner, "source_sha256": sha(source), "spirv_sha256": sha(payload)}


def verify_manifest(source, payload):
    recorded = json.loads(read_lf(LOCK, 16 * 1024))
    if not isinstance(recorded, dict):
        raise ValueError("invalid shader lock")
    banner = recorded.get("glslang_version")
    if not isinstance(banner, str) or not banner.startswith("Glslang Version:"):
        raise ValueError("shader lock does not record glslangValidator --version")
    for key in ("source_sha256", "spirv_sha256"):
        if not isinstance(recorded.get(key), str) or not SHA256.fullmatch(recorded[key]):
            raise ValueError(f"missing or invalid {key}")
    expected = build_lock(source, payload, banner)
    for key in expected:
        if expected[key] != recorded.get(key):
            raise ValueError(f"{key} mismatch; review source/embedding and regenerate deliberately")
    if set(recorded) != set(expected):
        raise ValueError("unexpected shader lock fields")
    return banner


def run(tool, args, directory=None):
    result = subprocess.run([tool, *args], cwd=directory, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, encoding="utf-8", errors="replace",
                            timeout=30, check=False)
    if result.returncode != 0:
        raise ValueError(f"{Path(tool).name} exited {result.returncode}: {result.stdout.strip()}")
    return result.stdout.strip()


def compile_spirv(source, compiler):
    # Use one relative input name and LF bytes for reproducible staging on either OS.
    with tempfile.TemporaryDirectory(prefix="gmpdt-packed-blur-") as directory:
        folder = Path(directory)
        (folder / SOURCE.name).write_bytes(source)
        run(compiler, [*FLAGS, SOURCE.name, "-o", "PackedBlur.spv"], folder)
        payload = read_bounded(folder / "PackedBlur.spv", MAX_SPIRV_BYTES)
    check_header(payload)
    return payload


def validate_spirv(payload, validator):
    with tempfile.TemporaryDirectory(prefix="gmpdt-validate-spv-") as directory:
        path = Path(directory) / "PackedBlur.spv"
        path.write_bytes(payload)
        run(validator, ["--target-env", TARGET, str(path)])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true", help="verify the lock without a compiler (default)")
    mode.add_argument("--rebuild-check", action="store_true", help="recompile with the recorded glslang banner and compare bytes")
    mode.add_argument("--stage", type=Path, metavar="NEW_DIRECTORY", help="validate a new build and stage C# and its lock for review")
    parser.add_argument("--validate", action="store_true", help="also validate the embedded module with spirv-val")
    parser.add_argument("--compiler", default="glslangValidator", help="trusted glslangValidator executable")
    parser.add_argument("--validator", default="spirv-val", help="trusted spirv-val executable")
    options = parser.parse_args()

    try:
        source = read_lf(SOURCE, 64 * 1024)
        if options.stage is not None:
            banner = run(options.compiler, ["--version"])
            if not banner.startswith("Glslang Version:"):
                raise ValueError("compiler does not identify itself as glslangValidator")
            payload = compile_spirv(source, options.compiler)
            validate_spirv(payload, options.validator)
            # A new directory only avoids silently replacing files being reviewed.
            options.stage.mkdir()
            (options.stage / EMBED.name).write_bytes(render_cs(payload).encode("utf-8"))
            (options.stage / LOCK.name).write_bytes(
                (json.dumps(build_lock(source, payload, banner), indent=2) + "\n").encode("utf-8"))
            print(f"Staged {EMBED.name} and {LOCK.name} in {options.stage}; source tree unchanged.")
            return 0

        payload = read_embed()
        recorded = verify_manifest(source, payload)
        if options.rebuild_check:
            actual = run(options.compiler, ["--version"])
            if recorded != actual:
                raise ValueError("glslangValidator --version differs from the lock; use the recorded "
                                 "toolchain, or stage an intentional compiler upgrade")
            if compile_spirv(source, options.compiler) != payload:
                raise ValueError("recompiled bytes differ from the checked-in embedding")
        if options.validate:
            validate_spirv(payload, options.validator)
        print(f"PackedBlur {TARGET}: {len(payload)} bytes, SHA-256 {sha(payload)}")
        return 0
    except (OSError, ValueError, binascii.Error, subprocess.TimeoutExpired) as error:
        print(f"PackedBlur shader check failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
