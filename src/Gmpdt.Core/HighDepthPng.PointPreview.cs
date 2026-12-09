// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal const int PointPreviewMaxWidth = 320, PointPreviewMaxHeight = 200;

    /// <summary>Exact nearest source samples for a display proxy. Resolve source
    /// transparency into alpha, but never convert the saved image or copy viewport pixels.</summary>
    internal HighDepthPng CreatePointPreviewProxy()
    {
        double scale = Math.Min(1, Math.Min(PointPreviewMaxWidth / (double)Width, PointPreviewMaxHeight / (double)Height));
        int width = Math.Min(PointPreviewMaxWidth, Math.Max(1, (int)Math.Round(Width * scale)));
        int height = Math.Min(PointPreviewMaxHeight, Math.Max(1, (int)Math.Round(Height * scale)));
        bool gray = IsGrayscale;
        int stride = gray ? 2 : 4;
        var pixels = new ushort[width * height * stride];
        for (int y = 0, i = 0; y < height; y++)
        {
            int sy = PointPreviewCoordinate(y, Height, height);
            for (int x = 0; x < width; x++)
            {
                var p = Pixel(PointPreviewCoordinate(x, Width, width), sy);
                pixels[i++] = p.R;
                if (!gray) { pixels[i++] = p.G; pixels[i++] = p.B; }
                pixels[i++] = p.A;
            }
        }
        // The proxy is never serialized, color-managed, used to decide linear
        // compatibility, or installed in the project. That decision is made from
        // the original layer. Omitting ICC avoids copying megabytes for a preview.
        return new HighDepthPng(width, height, gray ? (byte)4 : (byte)6, stride, pixels, new Dictionary<uint, byte[]>());
    }

    internal static int PointPreviewCoordinate(int coordinate, int sourceSize, int previewSize) =>
        (int)(((2L * coordinate + 1) * sourceSize) / (2L * previewSize));
}
