# GMPDT user guide

GMPDT is a raster editor for Windows and Linux. This guide starts with a layered
image you can edit, then walks through drawing, effects, animation, comics, and
print. The examples use the unified Avalonia app. The advanced tools described
here are on the `illustration-tools` feature branch. The public Downloads page may
point to an older build; if a menu is missing, check which build you installed.
The old WinForms build is separate.

## Jump to a task

| I want to… | Go to |
| --- | --- |
| Install the app and make an editable copy | [Get started](#get-started) |
| Edit a layer, mask a shape, or move several layers together | [Layers, selections, and effects](layers-and-effects.md) |
| Paint with a tablet, build a brush, or ink against a guide | [Brushes and inking](brushes-and-inking.md) |
| Make an animation, draw a comic, or prepare a cover for print | [Animation, comics, and print](animation-comics-print.md) |
| Rearrange panels, recover work, or connect a local assistant | [Workspace, recovery, and automation](workspace-and-automation.md) |
| Fill a polygon without reducing bit depth | [Try it: fill Prismatic Valley](../HIGH-BIT-DEPTH.md#try-it-fill-prismatic-valley) |

## Get started

1. Install the **.NET 10 Runtime (10.0.15 or later)** and fully extract the archive
   for your operating system. Launch `GMPDT.exe` on Windows or `./GMPDT` from the
   extracted folder on Linux. See the [download instructions](../../README.md#downloads)
   for runtime and launcher options.
2. To try the newest branch features from GitHub, open the
   [cross-platform workflow](https://github.com/lowonopsec/GMPDT-Open/actions/workflows/avalonia-cross-platform.yml),
   select a successful run specifically for `illustration-tools`, and choose the
   Windows or Linux **candidate** under **Artifacts** if one is available.
   GitHub may require sign-in. Extract the downloaded artifact and then its
   platform archive. Candidate builds are not a public release. If a candidate
   has expired or doesn't exist for this commit, use the [source build steps](../../README.md#build-and-contribute).
3. Download [Afterimage, a layered practice project](examples/afterimage-starter.ora).
   If GitHub shows a source page, use **Download raw file**. In GMPDT, choose
   **File → Open** and open the `.ora`.
4. Choose **File → Save As** and name your copy `afterimage-edit.ora`. Keep this
   copy while you try the exercises. **File → Export** writes a rendered copy for
   sharing without replacing your working project.

![Preview of the original Afterimage practice artwork: a warm moon over teal ridges](examples/afterimage-preview.png)

The practice project contains four editable layers: **Sky**, **Horizon light**,
**Ridges**, and **Highlights**. It's original guide artwork, not a third-party
asset. The [ribbon bitmap](examples/ribbon-tip.png) and
[diamond SVG path](examples/diamond-tip.svg) are small importable brush tips.
[Rebuild the practice files](examples/generate.py) with Python and Pillow if you
want to change the sample artwork.

The interface screenshots in the chapters are actual headless Avalonia renders
from the feature build, using original synthetic artwork. Native title-bar and
dialog decoration will vary by platform.


## Find your way around

- **Tools** chooses the editing tool. The strip above the canvas shows options
  for that tool. If you switch from Paintbrush to a selection, expect the brush
  controls to disappear.
- **Document tabs** switch between open images. The current tab matters for
  edits, exports, panel guides, and MCP commands.
- **Layers** shows what will receive the next edit. Select **Highlights**, hide
  it with its visibility control, and show it again. The underlying **Ridges**
  and **Sky** are unchanged.
- **History** shows committed changes. Undo with **Ctrl+Z** and redo with
  **Ctrl+Y**. When a canvas placement or effect is still in preview, finish or
  cancel that edit before expecting an undo entry.
- **Colors** holds the foreground/background swatches, wheel, and palettes.
  Change the foreground and make a stroke on a fresh layer to see the difference.
- **Ctrl+B** fits the image. **Ctrl+0** shows actual size. **F6** toggles the
  workspace panels if the canvas feels cramped.

On Linux, **X11/XWayland is the default**. Use the default launcher for your first
tablet-pressure test; don't force native Wayland for that test. If the default
launcher cannot open a display and you're already in a Wayland desktop session,
`env GMPDT_BACKEND=wayland ./GMPDT` tries the native backend, but pressure,
file pickers, and drag-and-drop can behave differently. Use the corresponding
section in [Workspace, recovery, and automation](workspace-and-automation.md#when-a-tool-is-missing-or-input-feels-wrong)
to narrow down a problem.

## Choose a file format

| Keep or share | Use | Important boundary |
| --- | --- | --- |
| Editable illustration | **OpenRaster `.ora`** | Best working format for GMPDT layers, masks, and app-specific metadata. Another ORA editor may ignore some of that metadata. |
| Layered handoff | **RGB PSD** | The supported subset is 8-bit RGB raster layers, common blends, simple masks, and compatible flat folders. Keep an ORA original before rasterizing editable content. |
| Finished still image | **PNG** or **JPEG** | PNG keeps transparency; JPEG is for opaque output. Both render down the layers. |
| Editable animation | **`.gmpanim`** | Preserves editable cels. GIF and APNG are rendered delivery formats. |
| Editable comic project | **`.gmpcomic`** | Preserves ordered pages and cover layout metadata. Export pages separately for sharing. |
| Printer handoff | **Print PNG** or **CMYK PSD** | Print PNG carries a DPI tag. CMYK PSD is flattened and needs an output ICC profile and Little CMS 2. |
| Keep original 16-bit PNG samples | **File → Open** | PNGs at 16 bits per channel and layered `.gmp16` projects open in a precision tab. The normal canvas is still 8-bit. |

See [package format limits](../AVALONIA-PACKAGING.md) and [layered PSD support](../LAYERED-PSD.md)
before passing editable work to another app.
