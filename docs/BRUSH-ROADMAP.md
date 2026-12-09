# Brush roadmap

Research comparison, not a list of shipped GMPDT features. The goal is for one
brush preset to describe how the tool actually behaves, not just what a stamp
looks like. Preserve the existing Paintbrush behavior and keep the advanced
editor optional.

## First implementation

[Brush Lab](BRUSH-LAB.md) implements live test strokes, per-preset pen overrides,
flow and a few speed responses, selectable end taper, color materials, preset
groups and packs, outlines, and two optional material overlays. It does not
make the applications equivalent. Non-overlapping stipple, seeded hue variation,
imported paper textures, repeating and draw-once ribbons, independent pigment
pickup and replenishment, and alpha masks between the passes are in Brush Lab.
A one-tile ribbon keeps its aspect-ratio length rather than stretching to any
stroke. Device-level tablet and application-to-application verification, response
graphs for additional parameters, and an original brush library remain open. The [advanced studio](STUDIO-ADVANCED.md) includes optional
pressure/speed response curves for size, opacity and spacing and restricted
single-path scalable SVG tips.

## Baseline at comparison time

| Area | GMPDT | FireAlpaca reference |
| --- | --- | --- |
| Stroke dynamics | Hardness, spacing, stabilization, start taper, opacity, pressure-to-width and opacity using a global curve | Per-brush pressure and minimum width; brush-specific stabilizer/AA; live editor preview |
| Tips and scatter | Single coverage tip, imported PNG/BMP/GIF; spacing, scatter, follow-stroke rotation, angle jitter, procedural grain | Full-color or tinted stamps; multiple tip images with a material order; hue and color jitter; separate spray strength, particle size and variation |
| Specialist brush types | Smudge/blur, procedural watercolor presets with wet mix, patterned brush fills, and an outline effect | Outline painted in the stroke, ribbon roller, adjustable pickup/replenishment, mix-only brush, eraser through layers |
| Libraries | Local search/categories and JSON exchange; stroke swatches in brush list | User groups, duplication/deletion, editable size lists, create from image layers, file exchange, Lua, and an in-app library |
| Advanced SE engine | One paint pipeline, with pressure mapping for width and opacity | Up to three passes, pass masking/clipping, SVG paths, non-overlapping stipple, separate flow/opacity, and independent speed/pressure response curves |

References: [FireAlpaca brush classification](https://firealpaca.net/manual/brush/brush-classification/),
[editor controls](https://firealpaca.net/manual/window/about-windows/),
[brush commands](https://firealpaca.net/manual/menu/brush/), [SE brush engine](https://firealpaca.com/fase/brush/),
[SE input curves](https://firealpaca.com/fase_res/images/brush_main_l2_en.png).
FireAlpaca materials are not redistribution assets for GMPDT.

## Original implementation sequence

1. **Brush Lab:** test strokes in a scratch preview; per-preset pressure and minimum
   width, with independent width/flow curves and backward-compatible defaults.
   Add configurable stroke start/end taper, brush groups, duplication, and size presets.
2. **Materials:** full-color and tintable tips, multiple tips with sequential/seeded
   random order, painted selections/layers as tip sources, independent particle
   density/size/jitter, and optional non-overlap.
3. **Stroke behavior:** outline pen, ribbon, grain materials and independent
   pickup/replenishment. Define opacity and per-dab flow as separate controls.
4. **Advanced compositor:** optional additional stroke components with blend/mask
   rules, speed and pressure inputs per parameter, and scalable procedural or SVG
   tips. Keep imported brush presets data-only; architect programmable brush
   extensions separately rather than treating downloaded presets as executable.
5. **Artist workflow:** preview renders backed by the same rasterizer, an original
   permissively licensed brush pack, and local export/restore for the entire library.

Acceptance: old JSON presets retain the same mouse output, while an inking nib and
a soft shader can store and reload different pressure behaviors. A full-color
multi-tip brush reproduces the same fixed-seed headless stroke after export/import.
Test latency, short/light strokes, endpoint behavior, and physical tablets
separately from the headless raster tests on both desktop platforms.
