// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable

namespace PaintClone;

internal sealed partial class HighDepthProject
{
    // Identity, not a history index or content hash: a new branch can have the same
    // length and pixels as a saved branch without being the revision that was written.
    // Nothing in a stamp points back to its project, layers, or tiles.
    internal sealed class RevisionStamp { }
    internal RevisionStamp Revision { get; } = new();
}
