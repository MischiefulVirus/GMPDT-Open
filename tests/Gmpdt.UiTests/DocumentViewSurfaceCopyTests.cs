// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class DocumentViewSurfaceCopyTests
{
    [AvaloniaFact]
    public void CopyPreservesUnpremultipliedBgraIncludingHiddenRgbAndEveryRow()
    {
        const int width = 5, height = 3;
        // Distinct bytes in every channel, including nonzero RGB at alpha zero.
        int[] sourcePixels =
        {
            0x00123456, 0x0100cfff, 0x7f3ca4c7, unchecked((int)0xff123456), 0x005684ff,
            0x157f3400, 0x00641199, unchecked((int)0xbbcc1234), 0x00135724, 0x4fda7b10,
            0x0000ff01, 0x240001ff, 0x3212097d, unchecked((int)0xdb00ffff), 0x0079a30b,
        };
        using var source = Px.Make(width, height);
        Px.Set(source, sourcePixels);
        using var target = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);

        DocumentView.CopyToSurface(target, source);
        Assert.Equal(sourcePixels, ReadRows(target, width, height));
        Assert.Equal(sourcePixels, Px.Get(source));

        // The existing surface is reused for a new frame of the same size.
        Array.Reverse(sourcePixels);
        Px.Set(source, sourcePixels);
        DocumentView.CopyToSurface(target, source);
        Assert.Equal(sourcePixels, ReadRows(target, width, height));
    }

    private static int[] ReadRows(WriteableBitmap target, int width, int height)
    {
        using var frame = target.Lock();
        var pixels = new int[width * height];
        for (int y = 0; y < height; y++)
            Marshal.Copy(IntPtr.Add(frame.Address, y * frame.RowBytes), pixels, y * width, width);
        return pixels;
    }
}
