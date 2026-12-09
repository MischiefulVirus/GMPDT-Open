// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone;

internal sealed partial class PrecisionSelection
{
    /// <summary>Consume unique matching coordinates directly into one sparse selection raster.</summary>
    internal static PrecisionSelection BuildBinary(int width, int height, Action<Action<int, int>> populate)
    {
        ArgumentNullException.ThrowIfNull(populate);
        var empty = Empty(width, height);
        var editor = empty.samples.Edit();
        int count = 0;
        populate((x, y) =>
        {
            editor.Set(x, y, 0, ushort.MaxValue);
            count++;
        });
        if (count == 0) return empty;
        if (count == width * height) return empty.Invert();
        return new PrecisionSelection(editor.Freeze(), count, count);
    }
}
