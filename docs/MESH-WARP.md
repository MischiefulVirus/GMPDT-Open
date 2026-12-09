# Warp selected pixels with a mesh

Draw a selection around the part of a raster layer you want to reshape. Choose
**Layers → Mesh Warp**, set **Knot columns** and **Knot rows** independently
from 2 through 8, and leave **Selected pixels only** checked. Click
**Start Warp**, then drag the square knots. A drag between knots moves the
whole mesh. Arrow keys move it by one pixel, or ten pixels with Ctrl.

The guides and preview don't change the original layer. Press **Enter** to
apply in one undo step, or **Esc** to cancel. The original selection stays
in place: a warp can uncover transparent pixels inside it, but cannot write
outside it or in an unselected hole. Feathered edges use the selection's
opacity; an attached layer mask remains fixed. This is useful for adjusting part
of a drawing without dragging a nearby feature along with it.

For a whole-layer mesh warp, clear **Selected pixels only** or deselect before
opening the dialog. A whole-layer warp still moves the raster mask with the
layer. **Perspective Warp** still uses four corners and affects the whole
layer. Selection-only mode is for ordinary raster layers, not editable text,
shapes, panel borders, or adjustments. Rasterize a copy first if you want to
warp an editable object.

This tool uses piecewise affine cells and bilinear image sampling. It does not
offer symmetric knot manipulation, arbitrary interpolation controls, or moving
the selection marquee together with the image.
