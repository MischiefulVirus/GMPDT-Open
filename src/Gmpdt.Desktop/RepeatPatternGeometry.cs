// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;

namespace PaintClone;

/// <summary>Shared tile parity for repeating guides and paint transforms.</summary>
internal static class RepeatPatternGeometry
{
    internal static double ColumnOffset(int column, bool halfDrop) =>
        halfDrop && (column & 1) != 0 ? .5 : 0;

    internal static PointF[] StrokeOffsets(int width, int height, int count, bool halfDrop, PointF down)
    {
        double tileWidth = (double)width / count;
        double tileHeight = (double)height / count;
        int originColumn = Math.Clamp((int)Math.Floor(down.X / tileWidth), 0, count - 1);
        double originDrop = ColumnOffset(originColumn, halfDrop);
        var offsets = new PointF[count * count];
        int index = 1; // Pass zero is always the unmodified input.
        for (int column = 0; column < count; column++)
        {
            double shift = (ColumnOffset(column, halfDrop) - originDrop) * tileHeight;
            for (int row = 0; row < count; row++)
            {
                if (column == originColumn && row == 0) continue;
                double translatedY = down.Y + shift + row * tileHeight;
                double wrappedY = translatedY - Math.Floor(translatedY / height) * height;
                // Wrap the initial position, not every pointer event. Each
                // replica keeps a continuous path even across a tile guide.
                offsets[index++] = new PointF((float)((column - originColumn) * tileWidth),
                    (float)(wrappedY - down.Y));
            }
        }
        return offsets;
    }
}
