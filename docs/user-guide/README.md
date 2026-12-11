# GMPDT user guide

A visual quick start for the unified Windows and Linux app.

[Layers and effects](layers-and-effects.md) · [Photo retouching](photo-retouch.md) · [Brushes and inking](brushes-and-inking.md) · [Text and lettering](text-and-lettering.md) · [Animation, comics, and print](animation-comics-print.md) · [Workspace, recovery, and automation](workspace-and-automation.md)

## Get started

1. Get GMPDT from [Downloads](../../README.md#downloads). On **Windows**, run the
   installer, then open **GMPDT** from Start. On **Linux**, get the archive labeled
   **with .NET included**, extract it into a fresh folder, and run the top-level
   `./GMPDT` launcher. Neither option needs a separate .NET installation.
2. Download [Afterimage, the layered practice file](examples/afterimage-starter.ora),
   then choose **File → Open**. Use **File → Save As** to make an editable copy.
   Use **File → Export** when you want a rendered image instead.

For updates, use **Settings → Updates**. **Help → Check for Updates…** opens that page on builds with Settings.
See [update settings and manual downloads](../../README.md#updates). Use
[GitHub Actions candidates](https://github.com/lowonopsec/GMPDT-Open/actions/workflows/avalonia-cross-platform.yml)
or [build from source](../../README.md#build-and-contribute) only if you want to test unreleased changes.

See [launch and update troubleshooting](../LAUNCH-AND-UPDATES.md) for common first-run problems and what to include in a bug report.

## Find your way around

![GMPDT workspace with arrows to the File menu, tool options, document tab, toolbar, Layers and Colors.](images/walkthrough-workspace.png)

**1. File:** Open, Save As, or Export. **2. Tool options:** change with the
active tool. **3. Tab:** check this before editing. **4. Tools:** choose what to
do on the canvas. **5. Layers:** choose what to edit. **6. Colors:** choose what
to paint with. **Ctrl+Z** undoes a committed edit; **Ctrl+B** fits the canvas.

Tip: Press **Ctrl+Shift+P** (or choose **Help → Find Command…**) and type a
command name or category if you do not know which menu it lives in. Use the
arrow keys to pick a result, then press **Enter**.

## Change app settings

Open **Settings** from the top bar. Pick a category on the left, then adjust
its options on the right:

- **User Interface:** choose a **Theme preset** and click **Apply Theme**, customize colors, or edit keyboard shortcuts.
- **Pen & Tablet:** control how pen pressure changes brush size and opacity.
- **Graphics:** open graphics diagnostics for the interface and effects.
- **Updates:** check for an update, view the last result, or turn startup checks off.
- **Recovery:** opt in to recovery copies for regular raster tabs. Use **File →
  Recovery** to save or browse copies. For 16-bit tabs, use **File → Save** to
  keep a `.gmp16` project instead.
- **Plugins:** manage installed effect plugins.
- **Automation:** enable local MCP control for the current session only.

Document commands like canvas size, layers, and effects stay in their usual menus.

## Follow a screenshot

### Hide a layer without changing your selection

**1.** Click a layer row to make it active. **2.** Click another layer's **eye**
to hide or show it without switching layers. In this screenshot, **Moon halo**
stays active while **Alternate cloud** is hidden.

![Layers panel with one arrow pointing to the selected Moon halo row and another to the hidden Alternate cloud eye.](images/walkthrough-layers.png)

[Keep going: masks, selections, and effects](layers-and-effects.md).

### Try a brush before drawing on the canvas

Select **Paintbrush**, pick a preset, and click **Edit** in the Brushes pane.
**1.** Adjust **Default size**. **2.** Draw in the **Test pad**. **3.** Click **OK**
to keep it, or **Cancel** to leave the preset unchanged.

![Brush Lab with numbered arrows to Default size, the Test pad, and OK.](images/walkthrough-brush.png)

[Keep going: Brush Lab, pen pressure, and inking](brushes-and-inking.md#set-up-brush-lab-and-tablet-pressure).

### Make a short animation loop

Open **Studio → Animation Timeline…**. **1.** Create a frame. **2.** Select it
and use **Edit selected frame** to draw its cel. **3.** Use **Play / pause** once
you have a few frames.

![Animation Timeline with arrows to New blank frame, the frame list, and Play / pause.](images/walkthrough-animation.png)

[Keep going: frame duration, onion skin, and export](animation-comics-print.md#make-a-frame-by-frame-loop).

### Place art on a print cover

On a cover spread, **1.** use the outer dotted trim guides to see where the
cover is cut. **2.** Use the narrow center strip for the spine.
**3.** Place important lettering inside the inner safe guides.

![Comic cover spread with arrows to the outer trim, the center spine, and the inner safe area.](images/walkthrough-cover.png)

[Keep going: ordered pages, cover layout, and print](animation-comics-print.md#organize-a-comic-and-lay-out-a-cover).

### Fill part of a 16-bit image

In a **16-bit** tab, **1.** use the mode picker to choose **Select polygon**,
click its corners and press **Enter**, then choose **Bucket fill**. **2.** Enter
the RGB hex color. **3.** Click inside the dashed polygon. The gold fill below
shows where it stopped.

![16-bit workspace with arrows to the mode picker, RGB hex field, and gold area inside a dashed polygon.](images/walkthrough-precision.png)

[Try it with the editable Prismatic Valley example](../HIGH-BIT-DEPTH.md#try-it-fill-prismatic-valley).

The screenshots are actual renders of the unified app. The numbered arrows are
guide overlays, not app controls. [Regenerate the overlays](examples/make-screenshot-callouts.py).

## File formats and display help

- **Keep editing:** use `.ora` for regular layered art, `.gmp16` for 16-bit
  projects, `.gmpanim` for animation, or `.gmpcomic` for ordered comic pages.
- **Share a copy:** export PNG when you need transparency, JPEG for opaque
  art, and GIF or APNG for a loop. See [PSD limits](../LAYERED-PSD.md) and
  [print color and DPI](animation-comics-print.md#soft-proof-and-deliver-a-print-file).
- **Linux input trouble?** Try the default X11/XWayland launcher first. See
  [display, tablet, and drag-and-drop troubleshooting](workspace-and-automation.md#when-a-tool-is-missing-or-input-feels-wrong).
- **Checking GPU acceleration?** Open **Settings → Graphics → Graphics Diagnostics…** to see
  which renderer the interface uses and whether GPU effect processing is available.
