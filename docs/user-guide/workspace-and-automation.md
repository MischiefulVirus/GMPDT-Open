# Workspace, recovery, and automation

[Back to the guide](README.md)

## Change the area around the canvas

Right-click a blank margin **outside** the image to pick a gray preset or
**Custom Color…**. Zoom out first if the canvas fills the workspace. Choose
**Theme Default** to reset the override so changing themes controls the regular
canvas surround again. A regular right-click is still available for the active
tool on the image, even where its pixels are transparent. Finish any active
edit or switch away from the Pan tool before opening the surround menu.

The choice is remembered in your GMPDT preferences and shared between ordinary
and precision canvases. It does not change the image, transparency checkerboard,
project or export.

## Make space for a drawing

Choose **Studio → Workspace Layouts → Start from Preset** to change the open
window. Neither choice changes your art, brush, shortcuts assigned to keys, or
the layout used at startup.

| Starter | What changes |
| --- | --- |
| **FireAlpaca-inspired drawing** | A wider tool grid, Layers above Colors, and a shortcut row for references, rulers, screentones, and comics. |
| **Photoshop-inspired editing** | A narrow tool rail on the left, with Colors, History, and Layers stacked on the right. The illustration shortcut row stays out of the way. |

These are GMPDT arrangements, not imports of either program's workspace.
For example, Colors and Layers stay in GMPDT's inspector unless you float them.
To make one yours, try dragging a sidebar divider, then choose **Studio →
Workspace Layouts → Save Layout** and give it a name. Open that name from the
same menu when you want it back. **Restore Defaults** returns to GMPDT's usual
layout without deleting saved setups. Choosing a starter again restores its
original arrangement.

- **Studio → Illustration Workspace** opens an optional preset with wider tool
  and inspector areas and illustration shortcuts. To show just the shortcut row
  without moving or resizing your panels, choose
  **Studio → Arrange Panels → Show Illustration Shortcuts**.
- Under **Studio → Arrange Panels**, swap Tools and Inspector, reorder **History**,
  **Layers**, and **Colors**, or float a panel into its own window. Closing a
  floating panel docks the actual panel again, without changing the document.
- Use **Studio → Restore Default Layout → Save Layout** to save a named setup.
  Apply it from the same submenu, or choose **Manage Layouts** to rename or
  delete it. **Restore Defaults** returns to the original arrangement.
- For a Layers-only sidebar, choose **Studio → Arrange Panels → History →
  Show Panel** to uncheck it; do the same for Colors. Hidden panes don't leave
  gaps. If you hide all three, the sidebar and its divider disappear. A hidden
  floating pane comes back docked when you switch it on.
- To see all three again in one step, use **Studio → Arrange Panels → Show All
  Inspector Panels**. This keeps the order, sidebar width, and any panels still
  floating. **Studio → Show Inspector** instead toggles the whole group while
  remembering your chosen subset. **Save Layout** remembers individual panes too.
- **View → Navigator / Second View** follows the active document. That view can
  zoom, pan, rotate, or mirror while the editing canvas stays unchanged.
- **View → Repeat Pattern Preview** repeats the current canvas without editing
  it. Try **Tile** for a regular repeat or **Half-drop** for alternate columns
  offset down by half a tile. Toggle **Show tile edges** to check where seams
  fall. The window follows the active tab; it does not add layers or export a
  repeated image. To paint actual copies, use **View → Drawing ruler → Configure Ruler** and
  choose **Tile** (2/3/4 grids) or **Half-drop** (2/4 grids). The ruler repeats
  Paintbrush and Eraser strokes on the active layer. Where a copy falls outside
  the artwork, it is clipped rather than wrapped to the other edge.
- **View → Open Reference Image** opens the reference board. Load several local
  images, switch between them, and sample colors directly from a reference.
  These reference images are session-only.
- **View → Color Studio** offers a hue and saturation/value picker and recent
  foreground colors. **Settings → User Interface → Keyboard Shortcuts…** lets you record, reset, or
  unassign shortcuts for supported commands. Some text-editing and pending
  canvas operations reserve their keys.

## Recover work without replacing the original

1. Choose **Settings → Recovery → Auto-save Recovery Copies** if you want periodic
   local copies. Use **File → Recovery → Save Recovery Copy Now** to create one on demand.
2. If a session was interrupted, choose **File → Recovery → Browse Recovery Copies** and open the
   desired copy. The recovered image opens in its own unsaved tab; the source
   file path is not inherited.
3. Inspect the restored image, then use **File → Save As** to name a new working
   file. Recovery only captures committed revisions and keeps a limited number
   of copies. It does not preserve pending previews, undo history, selection
   state, or existing timelapse frames.

See [recovery limits and retention](../RECOVERY.md). Keep normal saves even with
recovery enabled.

## Connect a local assistant

This is optional. No assistant is needed to paint, process images, or export.
Only connect clients you trust to edit files locally under your account.

1. Open a **scratch** image in the desktop app and leave the target tab active.
   Turn on **Settings → Automation → Enable local MCP control**. It is off by default and applies only to the current session.
2. Point the client's MCP setting to **the bridge executable**, not the editor.
   Use its absolute path inside the extracted package. Pass the editor PID as
   `--pid 12345` with your actual process ID.

   | Platform | Bridge inside the package |
   | --- | --- |
   | Windows | `mcp/GMPDT.Mcp.exe` |
   | Linux | `mcp/GMPDT.Mcp` |

3. Start with **get_state** to confirm the active document, then ask for a preview.
   Try: “On this scratch image, add a transparent layer, make a gradient from
   teal to indigo, show the committed preview, and ask before writing any files.”
4. For a saved output, supply an explicit local path you own, and use a new
   filename. Use ORA to keep layers or PNG for a rendered image.
5. Turn off local control when you finish. Don't assume closing a client
   automatically turns it off in the editor.

The assistant preview is the **committed** image, not a live preview with pending
drag handles. See [MCP setup and command reference](../MCP.md) for PID
selection, example configuration, and desktop/automation differences.
Install an effect plug-in only when you trust its code. Developing plug-ins is
covered separately in the [plug-in SDK guide](../PAINTCLONE-PLUGIN-SDK.md).

## When a tool is missing or input feels wrong

| Symptom | Check |
| --- | --- |
| The menu from this guide isn't there | Verify that you are using the [latest unified release](https://github.com/lowonopsec/GMPDT-Open/releases/latest), not the archived WinForms editor. |
| The Windows executable closes immediately | Extract the entire ZIP, then check that the x64 .NET 10 Runtime is available. |
| Linux says it cannot open a display | Launch from a terminal in the graphical session, not a plain remote shell. Try the opt-in native Wayland launcher only from a Wayland session. |
| Tablet strokes all look the same | Check **Settings → Pen & Tablet**, the per-brush override, and the backend. On Linux try the default X11/XWayland launcher first. Brush Lab's test pad can check how a preset responds without relying on physical pen events. |
| A layer change doesn't show up | Confirm which tab and layer are active. Check visibility, opacity, mask, clipping, selection and Solo Active Layer. |
| A layer appears while editing but disappears from the PNG | Check the layer's **Draft** flag. Drafts are deliberately excluded from rendered output. |
| An effect or shape disappears after closing its controls | Use its own **OK**, checkmark, or **Enter** to commit rather than cancel. |
