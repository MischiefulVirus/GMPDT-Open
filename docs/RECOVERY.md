# Local recovery copies

**Settings → Recovery → Auto-save Recovery Copies** opts in to automatic recovery.
Every two minutes, GMPDT checks regular raster tabs for changed, committed
revisions and snapshots one changed tab at a time. **File → Recovery → Save
Recovery Copy Now** updates a regular raster tab's copy on demand, even when
automatic recovery is off.

**16-bit tabs are not included in recovery copies.** Use **File → Save** or
`Ctrl+S` to save a `.gmp16` project. If the tab was opened from a PNG or PSD,
the first Save prompts for a separate project file and keeps the source intact.

**Browse Recovery Copies** shows the copy names, timestamps, and sizes.
Opening a copy creates a new unsaved tab. Save that tab to a destination you
choose. A copy does not inherit the original file path and never overwrites the
original image. To clear a particular copy, select it and use **Delete Copy**.

Recovery copies are local to this user on this computer. GMPDT keeps at most 12
copies and 160 MiB total, dropping older copies after 14 days or when it needs
room. It skips images over the recovery size limits (64 MiB encoded per copy or
24 million pixels across the canvas and its layers). Disabling automatic recovery
does not delete existing copies.

The first recovery copy for a tab is a complete snapshot. When a later edit
affects a small number of layers, recovery can write just those layer resources
and the updated layer list. Large or structural changes write a new full copy.
If the smaller update is missing or damaged, GMPDT can still open the last
complete snapshot. Normal **Save** and **Save As** are unchanged.

Recovery preserves layers, masks, compact ink, the assigned CMYK output profile,
and committed edits. It does not keep live
previews, undo history, selection state, or embedded time-lapse history. The
latest stroke may not have been saved, so continue to use Save for important work.
