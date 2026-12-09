"""Render reproducible guide callouts over unmodified headless GMPDT captures.

Run with Python 3, Pillow, and DejaVu Sans:
    python docs/user-guide/examples/make-screenshot-callouts.py
The source screenshot files are not modified.
"""

from math import atan2, cos, sin
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

IMAGES = Path(__file__).resolve().parent.parent / "images"
BG = "#141926"
INK = "#f7fafc"
ACCENT = "#ffdb62"
EDGE = "#131721"
TITLE = ImageFont.truetype("DejaVuSans-Bold.ttf", 30)
LABEL = ImageFont.truetype("DejaVuSans-Bold.ttf", 22)
NUM = ImageFont.truetype("DejaVuSans-Bold.ttf", 18)


def figure(source, output, title, callouts, *, crop=None):
    # Callout coordinates are relative to the captured viewport. Negative
    # coordinates occupy the border/header, not the captured screenshot.
    with Image.open(IMAGES / f"{source}.png") as capture:
        shot = capture.convert("RGB")
    if crop:
        shot = shot.crop(crop)
    ox, oy = 22, 90
    chart = Image.new("RGB", (shot.width + ox * 2, shot.height + oy + 22), BG)
    chart.paste(shot, (ox, oy))
    draw = ImageDraw.Draw(chart)
    draw.text((ox, 20), title, fill=INK, font=TITLE)
    draw.line((ox, 68, shot.width + ox, 68), fill="#38435b", width=2)

    def offset(point):
        return (ox + point[0], oy + point[1])

    for n, label, position, arrow in callouts:
        tip = offset(arrow[-1])
        points = [offset(p) for p in arrow]
        draw.line(points, fill=EDGE, width=9, joint="curve")
        draw.line(points, fill=ACCENT, width=4, joint="curve")
        prev = points[-2]
        angle = atan2(tip[1] - prev[1], tip[0] - prev[0])
        head = [tip] + [(tip[0] - 16 * cos(angle + a), tip[1] - 16 * sin(angle + a))
                        for a in (-.47, .47)]
        draw.polygon(head, fill=ACCENT, outline=EDGE, width=2)
        x, y = offset(position)
        w = int(draw.textlength(label, font=LABEL)) + 56
        assert 0 <= x and x + w <= chart.width and 0 <= y and y + 42 <= chart.height
        draw.rounded_rectangle((x, y, x + w, y + 42), 9, fill=EDGE, outline=ACCENT, width=2)
        draw.ellipse((x + 7, y + 7, x + 35, y + 35), fill=ACCENT)
        draw.text((x + 21, y + 20), str(n), fill=EDGE, font=NUM, anchor="mm")
        draw.text((x + 43, y + 20), label, fill=INK, font=LABEL, anchor="lm")
    chart.save(IMAGES / f"{output}.png", optimize=True)


figure("layer-eyes", "walkthrough-workspace", "Find your way around GMPDT", [
    (1, "File", (92, 7), [(94, 27), (54, 27), (31, 15)]),
    (2, "Tool options", (392, 74), [(394, 94), (365, 93), (326, 82)]),
    (3, "Document tab", (345, 151), [(347, 174), (310, 174), (243, 144)]),
    (4, "Tools", (123, 392), [(125, 413), (96, 413), (51, 376)]),
    (5, "Layers", (551, 263), [(686, 284), (739, 284), (783, 255)]),
    (6, "Colors", (590, 543), [(721, 564), (748, 564), (785, 531)]),
])

figure("layer-eyes", "walkthrough-layers", "Hide one layer without selecting it", [
    (1, "Select Moon halo", (16, 42), [(246, 62), (279, 62), (429, 30)]),
    (2, "Click the eye", (17, 132), [(199, 153), (277, 153), (333, 97)]),
], crop=(447, 246, 1039, 450))

figure("brush-lab", "walkthrough-brush", "Change a brush, then test it", [
    (1, "Default size", (307, 535), [(309, 556), (297, 556), (297, 375), (65, 367)]),
    (2, "Test pad", (615, 203), [(665, 244), (665, 266), (612, 270)]),
    (3, "Keep changes", (458, 598), [(640, 618), (682, 618), (740, 639)]),
])

figure("animation-timeline", "walkthrough-animation", "Build and play an animation", [
    (1, "Add a frame", (372, 127), [(374, 148), (349, 148), (302, 36)]),
    (2, "Select a frame", (202, 290), [(204, 309), (178, 309), (134, 229)]),
    (3, "Play / pause", (593, 336), [(595, 357), (523, 357), (475, 187), (221, 187), (160, 111)]),
])

figure("precision-polygon-bucket", "walkthrough-precision", "Fill only the selected polygon", [
    (1, "Mode", (18, 142), [(58, 143), (58, 117), (59, 83)]),
    (2, "Fill color", (225, 139), [(276, 139), (268, 83)]),
    (3, "Click inside", (414, 449), [(416, 467), (344, 467), (231, 502)]),
], crop=(325, 325, 935, 955))


figure("comic-cover-guides", "walkthrough-cover", "Read the print cover guides", [
    (1, "Trim", (21, 88), [(23, 109), (16, 109), (23, 37)]),
    (2, "Spine", (260, 270), [(320, 271), (320, 241), (317, 181)]),
    (3, "Safe area", (442, 125), [(443, 146), (412, 146), (412, 62)]),
], crop=(344, 255, 981, 705))
