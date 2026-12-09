// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using SkiaSharp;

namespace System.Drawing;

internal static class ArgbViewportSampler
{
    /// <summary>
    /// Sample finalized ARGB pixels into an independent viewport bitmap.
    /// The source is borrowed only during a synchronous CPU raster draw.
    /// </summary>
    internal static unsafe Bitmap? TrySample(int[] pixels, int width, int height, Rectangle bounds, Size destination)
    {
        if (!BitConverter.IsLittleEndian || width <= 0 || height <= 0 || width > int.MaxValue / sizeof(int) ||
            (long)width * height != pixels.LongLength || bounds.X < 0 || bounds.Y < 0 ||
            bounds.Width <= 0 || bounds.Height <= 0 || bounds.X > width - bounds.Width ||
            bounds.Y > height - bounds.Height || destination.Width <= 0 || destination.Height <= 0)
            return null;

        // ARGB packed int has BGRA byte order on little-endian platforms.
        // Unpremultiplied color info and identical draw arguments match
        // Graphics.DrawImage's SourceCopy / NearestNeighbor sampling.
        fixed (int* address = pixels)
        {
            using var borrowed = new SKBitmap();
            if (!borrowed.InstallPixels(Image.NewInfo(width, height), (IntPtr)address, width * sizeof(int)))
                return null;

            // Skia can share this storage with its short-lived image instead
            // of cloning a mutable bitmap. No draw or source object escapes
            // the pin or is ever handed to an Avalonia/GPU surface.
            borrowed.SetImmutable();
            var result = new Bitmap(destination.Width, destination.Height);
            try
            {
                using var canvas = new SKCanvas(result.Pixels);
                using var paint = new SKPaint { BlendMode = SKBlendMode.Src, FilterQuality = SKFilterQuality.None };
                canvas.DrawBitmap(borrowed, new SKRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
                    new SKRect(0, 0, destination.Width, destination.Height), paint);
                canvas.Flush();
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
    }
}
