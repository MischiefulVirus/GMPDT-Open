// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    internal static HighDepthPng FromMaskRaster(PrecisionTileRaster mask)
    {
        if (mask.Channels != 1 || mask.Width > MaxSide || mask.Height > MaxSide ||
            (long)mask.Width * mask.Height > MaxPixels)
            throw new ArgumentException("A precision mask must have one channel and fit the supported canvas bounds.", nameof(mask));
        return new HighDepthPng(mask.Width, mask.Height, 0, 1, mask, new());
    }

    internal static PrecisionTileRaster TransformMaskRaster(PrecisionTileRaster source, Action<HighDepthPng> transform)
    {
        var image = FromMaskRaster(source);
        transform(image);
        return image.samples;
    }

    internal static PrecisionTileRaster ReadMaskRaster(Stream source, int width, int height, int entryLength) =>
        ReadCore(source, entryLength, exactLength: true, maskSize: (width, height)).samples;
}
