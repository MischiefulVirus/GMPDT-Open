// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Threading;

namespace PaintClone;

/// <summary>A bounded interactive input. Only current full-size pixels may be applied.</summary>
internal sealed class EffectDragPreviewBuffer
{
    internal const int MaxEdge = 400;
    internal double Scale { get; }
    internal bool IsFullSize => Scale == 1;
    internal int Width { get; }
    internal int Height { get; }
    internal int[] Pixels { get; }
    internal byte[] Mask { get; }

    internal EffectDragPreviewBuffer(int[] source, byte[] mask, int width, int height, CancellationToken cancellation)
    {
        Scale = Math.Min(1, (double)MaxEdge / Math.Max(width, height));
        Width = Math.Max(1, (int)Math.Round(width * Scale));
        Height = Math.Max(1, (int)Math.Round(height * Scale));
        if (IsFullSize)
        {
            Pixels = source;
            Mask = mask;
            return;
        }
        Pixels = new int[Width * Height];
        if (mask != null) Mask = new byte[Pixels.Length];
        var columns = new int[Width];
        for (int x = 0; x < Width; x++)
            columns[x] = (int)(((2L * x + 1) * width) / (2L * Width));
        for (int y = 0; y < Height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            int row = (int)(((2L * y + 1) * height) / (2L * Height)) * width;
            for (int x = 0; x < Width; x++)
            {
                int i = y * Width + x, sourceIndex = row + columns[x];
                Pixels[i] = source[sourceIndex];
                if (Mask != null) Mask[i] = mask[sourceIndex];
            }
        }
    }

    internal Bitmap Sample(int[] pixels, int originalWidth, int originalHeight, Rectangle bounds, Size size)
    {
        int left = Math.Clamp((int)((long)bounds.Left * Width / originalWidth), 0, Width - 1);
        int top = Math.Clamp((int)((long)bounds.Top * Height / originalHeight), 0, Height - 1);
        int right = Math.Clamp((int)(((long)bounds.Right * Width + originalWidth - 1) / originalWidth), left + 1, Width);
        int bottom = Math.Clamp((int)(((long)bounds.Bottom * Height + originalHeight - 1) / originalHeight), top + 1, Height);
        return EffectPreviewArgbSampler.Sample(pixels, Width, Height,
            Rectangle.FromLTRB(left, top, right, bottom), size);
    }
}
