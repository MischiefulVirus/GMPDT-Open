# Photo retouching

[Back to the guide](README.md)

These steps use an ordinary raster tab. For a retouching session, keep a copy of your original photo layer. **Heal samples the active layer**, so use a duplicate with pixels, not an empty layer.

## Take a color cast out of a photo

1. If something in the image should be gray, choose **Color Picker** and sample a midtone on it as your foreground color. A gray card is ideal. Avoid a blown highlight, a deep shadow, or something that is actually cream-colored.
2. Open **Adjustments → White Balance**. Change **Neutral reference** from **None (manual)** to **Use sample below**. The **Neutral sample (foreground)** swatch starts with the color you picked. You can also enter the sample directly in that field.
3. Check the preview. **Temperature** moves from cooler to warmer; **Tint** moves from green to magenta. If the correction looks too strong, lower **Strength %**. **Apply** commits the change; **Cancel** leaves the pixels alone.

No known neutral in the photo? Leave **Neutral reference** on **None (manual)** and use the two sliders. For an editable correction rather than a pixel edit, choose **Layers → Add Adjustment Layer**, then **White Balance**. This balances an already-rendered image; it does not recover clipped channels or set a RAW camera white point.

## Remove a spot without copying the wrong skin tone

1. Select the photo layer and press **K** for **Clone Stamp**. Turn on **Heal** in the tool options. Set the brush just wide enough to surround the spot, including a rim of clean skin.
2. **Ctrl-click** a clean patch with similar texture. Click the spot, or make a short stroke. The sampled texture is carried across while the color is matched to the surrounding destination. A selection limits where the repair goes; transparent destination pixels stay transparent.
3. **Ctrl+Z** undoes one stroke. Pick another clean patch before repairing a different edge, fabric pattern, or lighting region.

![Diagram: the donor has cool texture and the target a warm blemish. Clone copies the cool pixels. Heal retains the texture detail in the warm target color.](images/sampled-healing-example.svg)

Leave **Heal** off when you need an exact copy, such as a repeated tile, a hard letter edge, or an intentional color patch. Heal is not an automatic object remover: you choose the donor, and a brush straddling two different backgrounds can pick up the wrong surrounding tone.

## Where the other photo controls are

| Goal | Where to go |
| --- | --- |
| Set black/white points and adjust midtones | **Adjustments → Levels**: input black, input white, and gamma. |
| Adjust color globally | **Adjustments → Hue / Saturation**: hue, saturation, and lightness. |
| Shape tonal contrast | **Effects → Photo → Curves**: midpoint and strength apply the same curve to each RGB channel. It is not a free-point or independent-channel editor. |
| Reduce isolated specks | **Effects → Photo → Remove Dust** offers threshold and radius. **Effects → Noise → Median** smooths neighboring colors; use a small radius to keep fine detail. |
| Straighten or counter radial distortion | **Effects → Photo → Level Horizon / Plumb Bob** levels the image; **Effects → Render → Lens Distortion** has a manual radial power slider. Neither is an automatic camera/lens profile correction. |

See [Layers, selections, and effects](layers-and-effects.md) for mask and non-destructive editing workflows.

## Keep the original JPEG and its metadata

When a JPEG contains metadata such as camera tags, GPS, or an embedded color
profile, **Save** asks for a new destination instead of overwriting the
original. It does the same if the file is too large to inspect safely.
Ordinary **Save**, **Save As**, and MCP exports do not carry the source metadata.
Small JPEGs without extra metadata still use the normal **Save** workflow.

To include the camera details on a JPEG copy, use **File → Export** and choose a different
`.jpg` or `.jpeg` filename. If the opened JPEG contained compatible **camera make**,
**camera model** or **lens model** fields, the next dialog shows their exact text.
Leave **Include camera make, model and lens model** unchecked to strip them, or
check it for this export only. This does not copy the source EXIF block, GPS,
serial numbers, timestamps, comments, thumbnails, ICC or orientation tags.
It does not rotate the image or change its color space. Keep the camera original
for all other metadata; OpenRaster keeps editable layers, not these tags.
