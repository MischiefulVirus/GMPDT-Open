# Local recovery copies

**File → Recovery → Auto-save Recovery Copies** opts in to automatic recovery.
Every two minutes, GMPDT checks for changed, committed revisions and snapshots one
changed tab at a time. **Save Recovery Copy Now** updates the current tab's
recovery copy on demand, even when automatic recovery is off.

**Browse Recovery Copies** shows the copy names, timestamps, and sizes.
Opening a copy creates a new unsaved tab. Save that tab to a destination you
choose. A copy does not inherit the original file path and never overwrites the
original image. To clear a particular copy, select it and use **Delete Copy**.

Recovery copies are local to this user on this computer. GMPDT keeps at most 12
copies and 160 MiB total, dropping older copies after 14 days or when it needs
room. It skips images over the recovery size limits (64 MiB encoded per copy or
24 million pixels across the canvas and its layers). Disabling automatic recovery
does not delete existing copies.

Recovery preserves layers, masks, and committed edits. It does not keep live
previews, undo history, selection state, or embedded time-lapse history. The
latest stroke may not have been saved, so continue to use Save for important work.
