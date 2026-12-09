# Inking and comic pages in GMPDT

## Flat color from a line-art layer

1. Draw or import the line art on its own layer.
2. Choose **Paint Bucket** or **Magic Wand**, then choose **Reference layer** in the sampling list.
3. With the ink layer selected, click **Use Active as Reference**. Now select a separate destination layer to hold the flat color and click the area to fill. The Wand and Eraser Bucket can use the same reference.
4. If a break in the line lets a fill leak, try **Close gaps (px)** at 1 or 2. It bridges short straight horizontal or vertical gaps when finding the region, without adding pixels to the ink. Set it back to 0 to use the original matching behavior. Gap closing applies only to **Contiguous** mode.

GMPDT remembers the designated reference in the layered OpenRaster document. If the
reference is missing, these tools do nothing rather than unexpectedly modifying the wrong
region. The active layer is still the destination for a bucket, even if another layer
supplies the fill boundaries.

## Divide a panel

Use **Studio → Create Comic Page** for a whole-page grid. To subdivide
a particular frame, select its bounds with Rectangle Select and choose **Studio → Divide
Comic Panel**. Choose rows or columns, the number of panels, gutter, and border thickness.
The overlay previews the layout without changing the image. **Apply** creates one
undoable border layer; it does not erase existing artwork. With no selection, the tool
divides the page within its inset margin.

## Keep multiple pages in one editable project

**Studio → Save Comic Project** opens a page organizer. Reorder tabs, remove scratch
tabs from the project without closing them, or add open tabs back. Save the chosen
pages to a `.gmpcomic` file. **Studio → Open Comic Project** opens its editable pages
in reading order. Use **Export Comic Project Pages** to export numbered PNGs in the
organized order, or **Export Open Tabs as Comic Pages** to export every open tab in tab
order.

A project is a snapshot of the chosen pages, not a linked folder or a new Save target
for each tab. Save the project again after edits to update that snapshot. Each page
keeps the layer data that GMPDT can save to OpenRaster, except its timelapse history.
Large comics may need splitting into volumes: each project allows up to 128 pages,
with additional per-page and total limits for file size and layered pixel count.
