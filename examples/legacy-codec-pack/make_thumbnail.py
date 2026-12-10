"""Draw the original disk-sleeve artwork. Requires Pillow; no downloaded artwork or fonts."""
from pathlib import Path
from PIL import Image, ImageDraw

S = 192, 144
im = Image.new("RGB", S, "#121a29")
d = ImageDraw.Draw(im)
# Printed dot grain only around the edges; the disk remains legible at icon size.
for x in range(1, S[0], 4):
    for y in range(1 + (x % 8 == 1) * 2, S[1], 4):
        if (x + 2 * y) % 13 < 5:
            d.point((x, y), fill="#263449")
# Offset hard-edged shadows rather than glossy overlays.
d.polygon([(48,14),(137,14),(151,28),(151,113),(48,113)],fill="#080f1c")
disk = [(44,10),(134,10),(147,23),(147,107),(44,107)]
d.polygon(disk,fill="#72534c",outline="#ebc994")
d.line([(45,105),(145,105),(145,24),(133,12)],fill="#3e3035",width=2)
d.rectangle((64,11,120,40),fill="#482e37")
d.rectangle((67,11,118,38),fill="#c9b48e")
d.rectangle((93,13,108,34),fill="#302b32")
d.line((67,38,118,38),fill="#f2dcaa")
for x in (71,74,77):
    d.line((x,14,x,31), fill="#a39077")
# Label: four flat-color inks and a pixel landscape. No screenshot impersonation.
d.rectangle((53,45,137,98),fill="#382b32")
d.rectangle((55,46,135,97),fill="#ebe1b6")
d.rectangle((59,50,131,77),fill="#283549")
d.rectangle((62,53,128,74),fill="#476375")
d.rectangle((65,56,71,56),fill="#efc177"); d.rectangle((66,55,70,57),fill="#efc177")
d.point((106,56),fill="#ddcd9b"); d.point((116,60),fill="#ddcd9b")
d.polygon([(62,70),(68,65),(72,67),(79,59),(87,66),(92,63),(103,74),(62,74)], fill="#66867c")
d.polygon([(72,74),(82,65),(88,69),(100,59),(107,64),(111,62),(128,72),(128,74)], fill="#314d55")
d.polygon([(88,74),(96,68),(100,70),(109,64),(117,71),(121,68),(128,74)], fill="#233a47")
for x in range(62,128,6):
    d.point((x,73-(x%3)), fill="#718e76")
for i,c in enumerate(("#c02030","#20a050","#3040c0","#f0d038")):
    d.rectangle((60+i*8,81,66+i*8,88),fill=c)
# Ruled label and write-protect windows.
d.line((96,83,128,83),fill="#b5a883"); d.line((96,87,121,87),fill="#b5a883")
d.line((60,92,128,92),fill="#b5a883")
for x in (48,138):
    d.rectangle((x,99,x+5,103),fill="#1e2732")
# A custom 5×7 block alphabet, used only for the sleeve title.
font = {
 'L':(16,16,16,16,16,16,31), 'E':(31,16,16,30,16,16,31),
 'G':(14,17,16,23,17,17,14), 'A':(14,17,17,31,17,17,17),
 'C':(14,17,16,16,16,17,14), 'Y':(17,17,10,4,4,4,4),
 'I':(14,4,4,4,4,4,14), 'M':(17,27,21,21,17,17,17),
 'F':(31,16,16,30,16,16,16), 'O':(14,17,17,17,17,17,14),
 'R':(30,17,17,30,20,18,17), 'T':(31,4,4,4,4,4,4),
 'S':(15,16,16,14,1,1,30), ' ': (0,)*7
}
def center_label(label, y, scale, color):
    x=(S[0] - (len(label)*6-1)*scale)//2
    for c in label:
        for j,row in enumerate(font[c]):
            for i in range(5):
                if row & (16 >> i):
                    x0=x+i*scale; y0=y+j*scale
                    d.rectangle((x0,y0,x0+scale-1,y0+scale-1),fill=color)
        x+=6*scale

center_label("LEGACY", 116, 2, "#f2dcaa")
center_label("IMAGE FORMATS", 134, 1, "#9cbbc0")
out = Path(__file__).with_name("thumbnail.png")
im.resize((384,288),Image.Resampling.NEAREST).save(out,optimize=True)
