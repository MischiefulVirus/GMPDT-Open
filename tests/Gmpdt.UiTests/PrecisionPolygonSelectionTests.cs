// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionPolygonSelectionTests
{
    private const ushort Full = ushort.MaxValue;

    [Fact]
    public void Vertical_And_Horizontal_One_Code_Slivers_Are_Not_Lost_To_Subpixel_Sampling()
    {
        double code = 1d / Full;
        var thinX = PrecisionSelection.Polygon(4, 4, Box(1, 1, 1 + code, 2));
        var thinY = PrecisionSelection.Polygon(4, 4, Box(1, 1, 2, 1 + code));
        foreach (var polygon in new[] { thinX, thinY })
        {
            Assert.False(polygon.IsEmpty);
            Assert.Equal(1, polygon.GetCoverage(1, 1));
            Assert.Equal(1, polygon.ApplyToStrength(1, 1, 0xFEDC));
            Assert.Equal(0, polygon.GetCoverage(2, 1));
            Assert.Equal(Full - 1, polygon.Invert().GetCoverage(1, 1));
        }
    }

    [Fact]
    public void Oblique_Edge_Integrates_Exact_Triangular_Area_Across_Negative_Coordinates()
    {
        (double X, double Y)[] triangle = { (-.5, -.5), (4.5, -.5), (-.5, 4.5) };
        var polygon = PrecisionSelection.Polygon(6, 6, triangle);
        Assert.Equal(Full, polygon.GetCoverage(1, 1)); // square lies entirely inside x+y <= 4
        Assert.Equal(32768, polygon.GetCoverage(2, 1)); // diagonal bisects this unit square
        Assert.Equal(0, polygon.GetCoverage(2, 2));
        Assert.Equal(32768, polygon.GetCoverage(0, 3));

        var offset = PrecisionSelection.Polygon(2, 2, new (double X, double Y)[] { (0, 0), (1, 0), (0, .25) });
        Assert.Equal(8192, offset.GetCoverage(0, 0)); // area 1/8 of a pixel, not sample count
    }

    [Fact]
    public void Concave_L_Uses_Area_Of_Union_And_Is_Invariant_To_Winding()
    {
        (double X, double Y)[] l = { (0, 0), (4, 0), (4, 1.25), (1.25, 1.25), (1.25, 4), (0, 4) };
        var shape = PrecisionSelection.Polygon(5, 5, l);
        Assert.Equal(28672, shape.GetCoverage(1, 1)); // 1/4 horizontal + 1/4 vertical minus shared 1/16
        Assert.Equal(16384, shape.GetCoverage(1, 2));
        Assert.Equal(Full, shape.GetCoverage(0, 3));
        Assert.Equal(0, shape.GetCoverage(2, 2));
        var reversed = PrecisionSelection.Polygon(5, 5, l.Reverse().ToArray());
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 5; x++)
                Assert.Equal(shape.GetCoverage(x, y), reversed.GetCoverage(x, y));
    }

    [Fact]
    public void Even_Odd_Contours_Give_A_Hole_Regardless_Of_Winding()
    {
        IReadOnlyList<(double X, double Y)>[] two =
        {
            Box(0, 0, 5, 5), Box(1.25, 1.25, 3.75, 3.75),
        };
        var mask = PrecisionSelection.Polygon(5, 5, two);
        Assert.Equal(Full, mask.GetCoverage(0, 0));
        Assert.Equal(28672, mask.GetCoverage(1, 1)); // 1 - (3/4)^2
        Assert.Equal(0, mask.GetCoverage(2, 2));
        Assert.Equal(16384, mask.GetCoverage(2, 3));
        two[1] = two[1].Reverse().ToArray();
        var reversed = PrecisionSelection.Polygon(5, 5, two);
        Assert.Equal(mask.GetCoverage(1, 1), reversed.GetCoverage(1, 1));
        Assert.Equal(mask.GetCoverage(2, 2), reversed.GetCoverage(2, 2));
    }

    [Fact]
    public void Self_Crossing_Is_Split_Inside_A_Scan_Row_Before_Coverage_Integration()
    {
        (double X, double Y)[] bow = { (0, 0), (2, 1), (0, 1), (2, 0) };
        var polygon = PrecisionSelection.Polygon(3, 2, bow);
        Assert.Equal(32768, polygon.GetCoverage(0, 0)); // selected by two triangles, half-area in each square
        Assert.Equal(32768, polygon.GetCoverage(1, 0));
        Assert.Equal(0, polygon.GetCoverage(2, 0));
        Assert.Equal(0, polygon.GetCoverage(0, 1));

        // The crossing is at (0.8, 0.4). Clipped triangle/trapezoid areas
        // in the first two pixel columns are 23/40 and 7/24, respectively.
        (double X, double Y)[] asymmetric = { (0, 0), (2, 1), (0, 1), (2, -.5) };
        var actual = PrecisionSelection.Polygon(3, 2, asymmetric);
        Assert.Equal(37683, actual.GetCoverage(0, 0));
        Assert.Equal(19114, actual.GetCoverage(1, 0));
    }

    [Fact]
    public void Outside_Degenerate_And_Bounded_Invalid_Input_Do_Not_Produce_Partial_Selection()
    {
        Assert.True(PrecisionSelection.Polygon(4, 4, Box(-10, 0, -1, 4)).IsEmpty);
        Assert.True(PrecisionSelection.Polygon(4, 4, Box(0, 5, 3, 7)).IsEmpty);
        Assert.True(PrecisionSelection.Polygon(4, 4, new[] { (1d, 1d), (1d, 1d), (1d, 1d) }).IsEmpty);
        Assert.True(PrecisionSelection.Polygon(4, 4, Box(-10, -10, 10, 10)).IsFull);
        Assert.Throws<ArgumentException>(() => PrecisionSelection.Polygon(4, 4, new[] { (0d, 0d), (1d, double.NaN), (2d, 2d) }));
        Assert.Throws<ArgumentException>(() => PrecisionSelection.Polygon(4, 4, new (double, double)[PrecisionSelection.MaxPolygonVertices + 1]));
    }

    [Fact]
    public void Scanline_Work_Has_A_Separate_Budget_From_Vertex_Count()
    {
        var manyCoincidentEdges = Enumerable.Range(0, PrecisionSelection.MaxPolygonVertices / 4)
            .SelectMany(_ => Box(0, 0, 2, HighDepthPng.MaxSide)).ToArray();
        var error = Assert.Throws<ArgumentException>(() =>
            PrecisionSelection.Polygon(3, HighDepthPng.MaxSide, manyCoincidentEdges));
        Assert.Contains("too complex", error.Message);
    }

    private static (double X, double Y)[] Box(double left, double top, double right, double bottom) =>
        new[] { (left, top), (right, top), (right, bottom), (left, bottom) };
}
