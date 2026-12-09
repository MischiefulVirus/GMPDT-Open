#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Build the original sample artwork distributed with the GMPDT user guide."""
from io import BytesIO
from pathlib import Path
from xml.etree.ElementTree import Element, SubElement, tostring
from zipfile import ZipFile, ZIP_STORED

from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parent
SIZE = (960, 600)


def png(image):
    stream = BytesIO()
    image.save(stream, format="PNG", optimize=True)
    return stream.getvalue()


def new_layer():
    image = Image.new("RGBA", SIZE)
    return image, ImageDraw.Draw(image)


background, b = new_layer()
for y in range(SIZE[1]):
    b.line((0, y, SIZE[0], y), fill=(10 + y // 43, 14 + y // 40, 32 + y // 17, 255))
for x, y in [(278, 124), (420, 83), (495, 141), (584, 69), (692, 133), (831, 102), (887, 155)]:
    b.ellipse((x - 2, y - 2, x + 2, y + 2), fill="#98e1e8")

moon, m = new_layer()
m.ellipse((565, 95, 805, 335), fill="#ee9b87")
m.arc((595, 120, 775, 300), 225, 348, fill="#ffe0a5", width=4)

ridge, r = new_layer()
r.polygon([(0, 461), (130, 335), (228, 396), (340, 257), (462, 401),
           (583, 345), (645, 411), (750, 306), (960, 470), (960, 600), (0, 600)], fill="#154057")
r.polygon([(0, 525), (174, 440), (290, 494), (423, 397),
           (538, 477), (702, 409), (831, 488), (960, 454), (960, 600), (0, 600)], fill="#102c41")

details, d = new_layer()
for x, y, length in [(91, 523, 142), (365, 552, 119), (711, 540, 169)]:
    d.line((x, y, x + length, y), fill="#67ccd3", width=3)
for i in range(8):
    d.line((603 + i * 26, 400 + i * 5, 670 + i * 26, 400 + i * 5),
           fill=(240, 158, 145, 120), width=2)

layers = [("Sky", background), ("Horizon light", moon), ("Ridges", ridge), ("Highlights", details)]
document = Element("image", {"w": str(SIZE[0]), "h": str(SIZE[1]), "version": "0.0.3"})
stack = SubElement(document, "stack")
merged = Image.new("RGBA", SIZE)
for _, layer in layers:
    merged = Image.alpha_composite(merged, layer)
with ZipFile(HERE / "afterimage-starter.ora", "w") as archive:
    def put(name, data):
        from zipfile import ZipInfo
        archive.writestr(ZipInfo(name), data, compress_type=ZIP_STORED)

    put("mimetype", b"image/openraster")
    for index, (name, layer) in reversed(list(enumerate(layers))):
        path = f"data/layer{index}.png"
        put(path, png(layer))
        SubElement(stack, "layer", {"name": name, "src": path, "x": "0", "y": "0",
                                    "visibility": "visible", "opacity": "1", "composite-op": "svg:src-over"})
    put("stack.xml", tostring(document, encoding="utf-8", xml_declaration=True))
    put("mergedimage.png", png(merged))

preview = merged.copy()
preview.thumbnail((480, 300), Image.Resampling.LANCZOS)
(HERE / "afterimage-preview.png").write_bytes(png(preview))

strip = Image.new("RGBA", (96, 30))
draw = ImageDraw.Draw(strip)
draw.rectangle((0, 3, 95, 26), fill="#163952")
draw.line((0, 6, 95, 6), fill="#9adfd2", width=2)
draw.line((0, 23, 95, 23), fill="#ef9d87", width=2)
for x in (12, 36, 60, 84):
    draw.polygon([(x - 5, 15), (x, 10), (x + 5, 15), (x, 20)], fill="#f3d386")
(HERE / "ribbon-tip.png").write_bytes(png(strip))
