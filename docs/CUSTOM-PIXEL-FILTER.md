# Author a custom pixel filter

Choose **Effects → Custom Pixel Filter…** on a regular raster layer. The
built-in example adjusts color across the canvas; move slider **p** to go from
the original to the full effect. Type a formula, wait for **Preview ready**,
and choose **Apply** for one undoable edit. **Cancel** leaves the artwork
untouched. The normal **Repeat Last Effect** command reuses the last applied
program and settings in this editor session. On a monochrome ink layer,
convert the layer to a regular raster layer or select another layer first.

Use **Open preset…** and **Save preset…** to exchange a local `.gmppixel`
file with the formulas and three slider values. Files contain data only and
are not discovered or run in the background.

## Write formulas

Write one expression per output channel: `r = ...`, `g = ...`, `b = ...`,
or `a = ...`. Unassigned channels stay unchanged. Inputs always come from
the original active-layer pixels, not another expression's output. Values
are straight-alpha, normalized 8-bit sRGB components (0 to 1). Lines
beginning with `#`, and text after `#` on a line, are comments.

| Input | What it means |
| --- | --- |
| `r g b a` | Source red, green, blue, and alpha |
| `luma` | Source RGB weighted by 0.2126, 0.7152, and 0.0722 |
| `x y` | Normalized position on the full image (0–1) |
| `p q t` | The three slider values (0–1) |
| `sampleR(dx,dy)` etc. | Original channel at nearest offset pixel |

Offsets round to nearest whole pixel, clamp to ±16 pixels, and hold the
nearest edge pixel outside the canvas. The effect reads the active layer,
including near pixels outside a selection. The selection limits where the
**result** is written. Alpha Lock preserves the original transparency.

Operators: `+`, `-`, `*`, `/`, `%`, and parentheses. Functions:
`sin(x)`, `cos(x)`, `abs(x)`, `floor(x)`, `fract(x)`, `clamp(x)` (0–1),
`min(a,b)`, `max(a,b)`, `pow(a,b)`, and `mix(a,b,t)`. The constant `pi`
uses radians. Non-finite calculations are bounded; a divide or remainder
by zero returns 0. Outputs are clipped to 0–1.

### Recipe: a two-pixel color ghost

Set **q** around 0.5. Higher values shift red more strongly to the right and
blue to the left. The source alpha and green channel are left alone.

```text
r = mix(r, sampleR(-2,0), q)
b = mix(b, sampleB( 2,0), q)
```

### Recipe: a gentle monochrome screen

Use **t** to fade between the original colors and the screen.

```text
r = mix(r, luma * (0.9 + 0.1 * cos(y * 160 * pi)), t)
g = mix(g, luma * (0.9 + 0.1 * cos(y * 160 * pi)), t)
b = mix(b, luma * (0.9 + 0.1 * cos(y * 160 * pi)), t)
```

## Limits

This is GMPDT's original CPU formula editor, not FireAlpaca MFG, a general
scripting engine, or a GPU shader language. Presets cannot open files,
run commands, perform network requests, load plugins, or loop. The editor
limits formula text, expression complexity, dimensions, and total work.
Preview may require a smaller image or simpler formula for large projects.
