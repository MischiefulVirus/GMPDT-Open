// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class OriginalShapeGeometryTests
{
    [Fact]
    public void DefaultToolbarShapesKeepWinFormsIndices()
    {
        Assert.Equal(new[] { "Line", "Rectangle", "Rounded Rectangle", "Ellipse", "Freeform Shape" },
            System.Linq.Enumerable.Take(OriginalShapeGeometry.Names, 5));
        Assert.Equal(32, OriginalShapeGeometry.Names.Count);
        Assert.Equal("Gear", OriginalShapeGeometry.Names[30]);
        Assert.Equal("Heart", OriginalShapeGeometry.Names[31]);
    }

    [Fact]
    public void EveryParametricPresetProducesDistinctNonEmptyFilledGeometry()
    {
        var hashes = new HashSet<string>();
        var bounds = new RectangleF(20, 20, 83, 67);
        using var pen = new Pen(Color.Black, 1);
        for (int kind = 5; kind <= 31; kind++)
        {
            using var path = OriginalShapeGeometry.BuildPath(kind, bounds);
            Assert.True(path.PointCount > 0, OriginalShapeGeometry.Names[kind]);

            using var image = Px.Make(125, 110);
            using (var g = Graphics.FromImage(image))
                OriginalShapeGeometry.DrawNonLine(g, pen, Color.Red, Color.Blue, 1, kind, bounds);

            var pixels = Px.Get(image);
            Assert.Contains(pixels, pixel => pixel == Color.Red.ToArgb());
            Assert.True(hashes.Add(Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))),
                OriginalShapeGeometry.Names[kind] + " repeats an earlier shape");
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public void RegularPolygonsAndStarsNormalizeToTheEntireRectangle(int kind)
    {
        var bounds = new RectangleF(23, 16, 81, 57);
        using var path = OriginalShapeGeometry.BuildPath(kind, bounds);
        var actual = path.GetBounds();
        Assert.Equal(bounds.Left, actual.Left, 3);
        Assert.Equal(bounds.Top, actual.Top, 3);
        Assert.Equal(bounds.Right, actual.Right, 3);
        Assert.Equal(bounds.Bottom, actual.Bottom, 3);
    }

    [Fact]
    public void GearFillPreservesTransparentHub()
    {
        using var image = Px.Make(130, 130);
        using var pen = new Pen(Color.Blue, 1);
        using (var g = Graphics.FromImage(image))
            OriginalShapeGeometry.DrawNonLine(g, pen, Color.Red, Color.Blue, 1, 30,
                new RectangleF(15, 15, 100, 100));

        Assert.Equal(0, image.GetPixel(65, 65).A);
        Assert.Equal(Color.Red.ToArgb(), image.GetPixel(91, 65).ToArgb());
        Assert.Equal(0, image.GetPixel(10, 10).A);
    }

    [Fact]
    public void FreeformRemapsItsOriginalPointsToTheMovedAndResizedBounds()
    {
        var points = new List<PointF>();
        RectangleF source = default;
        foreach (var p in new[] { new PointF(8, 18), new PointF(28, 18), new PointF(28, 18), new PointF(8, 28) })
            source = OriginalShapeGeometry.AppendFreeformPoint(points, p, source);

        Assert.Equal(3, points.Count);
        Assert.Equal(new RectangleF(8, 18, 20, 10), source);
        var target = new RectangleF(30, 40, 60, 35);
        using var path = OriginalShapeGeometry.BuildPath(4, target, points, source);
        Assert.Equal(target, path.GetBounds());

        using var image = Px.Make(110, 100);
        using var pen = new Pen(Color.Blue, 1);
        using (var g = Graphics.FromImage(image))
            OriginalShapeGeometry.DrawNonLine(g, pen, Color.Red, Color.Blue, 1, 4, target, points, source);
        Assert.Equal(Color.Red.ToArgb(), image.GetPixel(40, 47).ToArgb());
        Assert.Equal(0, image.GetPixel(85, 68).A);
    }

    [Fact]
    public void TwoPointFreeformUsesThePenInFillOnlyMode()
    {
        var points = new[] { new PointF(8, 18), new PointF(28, 28) };
        using var image = Px.Make(110, 100);
        using var pen = new Pen(Color.Blue, 3);
        using (var g = Graphics.FromImage(image))
            OriginalShapeGeometry.DrawNonLine(g, pen, Color.Red, Color.Red, 1, 4,
                new RectangleF(30, 40, 60, 40), points, new RectangleF(8, 18, 20, 10));

        Assert.Equal(Color.Blue.ToArgb(), image.GetPixel(60, 60).ToArgb());
        Assert.Equal(0, image.GetPixel(60, 50).A);
    }
}
