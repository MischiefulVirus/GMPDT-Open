#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Produce an original two-layer RGBA16 GMPDT fixture, without app dependencies."""
import argparse
import json
import math
import random
import struct
import zipfile
import zlib
from pathlib import Path

W, H = 640, 360
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("output", type=Path, nargs="?", default=Path("prismatic-valley-before.gmp16"))
OUTPUT = parser.parse_args().output
RGBA = ">4H"

def triangle(x, center, radius):
    return max(0, 1 - abs(x - center) / radius)

def code(value):
    return round(min(65535, max(0, 257 * value)))

def set_pixel(data, x, y, rgba):
    struct.pack_into(RGBA, data, y * (W * 8 + 1) + 1 + x * 8, *rgba)

def get_pixel(data, x, y):
    return struct.unpack_from(RGBA, data, y * (W * 8 + 1) + 1 + x * 8)

backdrop = bytearray((W * 8 + 1) * H)  # PNG filter byte zero on every row.
terrain = bytearray(len(backdrop))
for y in range(H):
    v = (y + .5) / H
    for x in range(W):
        u = (x + .5) / W
        mist, shine = v ** 1.65, 4 * math.sin(v * 26 + u * 2)
        r, g, b = 16 + 155 * mist + shine, 19 + 63 * mist + shine, 53 + 61 * mist
        dy = v - .29
        moon = math.hypot((u - .70) * W / H, dy)
        if moon < .125:
            weight = min(1, (.125 - moon) * H)
            r = r * (1 - weight) + (244 - 10 * dy) * weight
            g = g * (1 - weight) + (168 - 90 * dy) * weight
            b = b * (1 - weight) + (147 + 49 * dy) * weight
        set_pixel(backdrop, x, y, (code(r), code(g), code(b), 65535))

        ridge = .58 - .22 * triangle(u, .52, .31) - .16 * triangle(u, .24, .14)
        lower = .79 - .15 * triangle(u, .63, .27) + .018 * math.sin(u * 19)
        near = .88 - .13 * triangle(u, .36, .35) - .10 * triangle(u, .84, .16)
        if v >= near:
            t = min(1, max(0, (v - near) * 3))
            set_pixel(terrain, x, y, (code(20 + 10 * t), code(44 + 22 * t), code(67 + 22 * t), 65535))
        elif v >= lower:
            set_pixel(terrain, x, y, (0x292A, 0x7769, 0x927A, 65535))
        elif v >= ridge:
            set_pixel(terrain, x, y, (0x2697, 0xA812, 0xAA71, 65535))

stars = random.Random(4431)
for _ in range(56):
    x, y = stars.randrange(14, W - 14), stars.randrange(8, H // 3)
    if W * .62 < x < W * .78 and y > H * .14:
        continue
    light = stars.randrange(33000, 64000)
    set_pixel(backdrop, x, y, (light, light - 3500, light + 900, 65535))

assert get_pixel(terrain, int(.46 * W), int(.61 * H)) == (0x2697, 0xA812, 0xAA71, 65535)
assert get_pixel(terrain, 115, 233) == (0x2697, 0xA812, 0xAA71, 65535)

def chunk(name, payload):
    return struct.pack(">I", len(payload)) + name + payload + struct.pack(">I", zlib.crc32(name + payload))

def png(data):
    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 16, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(data, 8)) + chunk(b"IEND", b""))

with zipfile.ZipFile(OUTPUT, "w", compression=zipfile.ZIP_STORED) as archive:
    archive.writestr(zipfile.ZipInfo("gmpdt-precision.json"), json.dumps({
        "Version": 1, "LinearLight": False,
        "Layers": [{"Name": name, "Visible": True, "Opacity": 65535, "Mode": 0}
                   for name in ("Dusk and moon", "Valley color fields")],
    }))
    archive.writestr(zipfile.ZipInfo("layer-0.png"), png(backdrop))
    archive.writestr(zipfile.ZipInfo("layer-1.png"), png(terrain))
with zipfile.ZipFile(OUTPUT) as archive:
    assert archive.testzip() is None
    assert all(archive.read(name)[24:26] == bytes((16, 6))
               for name in ("layer-0.png", "layer-1.png"))
print(OUTPUT)
