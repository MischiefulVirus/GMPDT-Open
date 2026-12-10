# Editable ink

Use **Layer → Illustration layers → Add Editable Ink Layer**, or turn on **Editable ink** in the Paintbrush toolbar and start a stroke. Normal layers still use the raster Paintbrush when the option is off. Brush size, foreground color, paint opacity, and antialiasing set the new stroke's look.

- **Change thickness:** select the ink layer and Paintbrush. Set the desired **Brush size**, turn on **Set ink width**, then click a stroke. Turn the mode off (or press Esc) to draw again.
- **Trim a stroke:** select the ink layer, switch to **Eraser**, then click the part to remove. The ink eraser trims to the nearest crossing with another stroke on either side. Without a crossing, the entire stroke is erased. Other strokes are not erased, and an exact tie picks the most recently drawn stroke.
- **Save:** save an OpenRaster (.ora) project to keep editing the ink. Other OpenRaster readers and exported images see the rendered pixels. Undo/redo is available for each stroke, width change, or erase.

Editable ink is a solid, constant-width centerline tool, separate from the textured raster Brush Lab and compact coverage layers. It does not apply raster selections, per-point pressure, or brush preset dynamics. Intersection erase uses other stroke centerlines on the same layer, not self-crossings or parallel overlaps. To paint on it with raster tools or apply destructive transforms, use **Rasterize Active Layer** first; some destructive commands automatically bake the rendered pixels.
