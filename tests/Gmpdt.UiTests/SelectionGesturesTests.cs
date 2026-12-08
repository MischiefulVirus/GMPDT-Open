// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using PaintClone;
using Xunit;
using DrawingPoint = System.Drawing.Point;
using DrawingPointF = System.Drawing.PointF;

namespace Gmpdt.UiTests;

/// <summary>
/// Deterministic coverage for the UI-free lasso and magic-wand adapters.
/// These tests use synthetic pixel data only; no window or rendering is involved.
/// </summary>
public class SelectionGesturesTests
{
    private const int Red = unchecked((int)0xFFFF0000);
    private const int Blue = unchecked((int)0xFF0000FF);
    private const int Clear = 0;

    [Fact]
    public void Lasso_Fills_Polygon_Interior_And_Leaves_Exterior_Empty()
    {
        using var doc = new Document(20, 20, false);
        var points = new[]
        {
            new DrawingPointF(2, 2),
            new DrawingPointF(18, 2),
            new DrawingPointF(18, 18),
            new DrawingPointF(2, 18),
        };

        var mask = SelectionGestures.CreateLassoMask(doc, points);

        Assert.NotNull(mask);
        Assert.Equal(doc.W * doc.H, mask.Length);
        Assert.Equal(255, (int)mask[10 * doc.W + 10]);
        Assert.Equal(0, (int)mask[0]);
        Assert.Equal(0, (int)mask[19 * doc.W + 19]);

        // The adapter must not mutate the document's selection or history.
        Assert.Null(doc.Mask);
        Assert.Single(doc.Hist);
    }

    [Fact]
    public void Lasso_Empty_Or_Degenerate_Gesture_Returns_No_Selection()
    {
        using var doc = new Document(8, 8, false);
        var twoPoints = new[]
        {
            new DrawingPointF(1, 1),
            new DrawingPointF(6, 6),
        };

        Assert.Null(SelectionGestures.CreateLassoMask(doc, null));
        Assert.Null(SelectionGestures.CreateLassoMask(doc, Array.Empty<DrawingPointF>()));
        Assert.Null(SelectionGestures.CreateLassoMask(doc, twoPoints));

        Assert.Null(doc.Mask);
        Assert.Single(doc.Hist);
    }

    [Fact]
    public void Wand_Contiguous_Only_Matches_Connected_Pixels_But_Global_Matches_All()
    {
        using var doc = new Document(5, 1, false);
        Px.Set(doc.Active.Bmp, new[] { Red, Red, Blue, Red, Red });

        var contiguous = SelectionGestures.CreateWandMask(
            doc, new DrawingPoint(0, 0), tolerance: 0, contiguous: true, sampleAllLayers: false);
        var global = SelectionGestures.CreateWandMask(
            doc, new DrawingPoint(0, 0), tolerance: 0, contiguous: false, sampleAllLayers: false);

        Assert.Equal(new byte[] { 255, 255, 0, 0, 0 }, contiguous);
        Assert.Equal(new byte[] { 255, 255, 0, 255, 255 }, global);

        Assert.Null(doc.Mask);
        Assert.Single(doc.Hist);
    }

    [Fact]
    public void Wand_Can_Sample_The_Composite_Instead_Of_The_Active_Layer()
    {
        using var doc = new Document(4, 1, false);
        Px.Set(doc.Active.Bmp, new[] { Blue, Blue, Blue, Blue });

        var top = new Layer(doc.W, doc.H, "Top");
        Px.Set(top.Bmp, new[] { Clear, Red, Clear, Clear });
        doc.Layers.Add(top);
        doc.Touch();

        var activeMask = SelectionGestures.CreateWandMask(
            doc, new DrawingPoint(0, 0), tolerance: 0, contiguous: true, sampleAllLayers: false);
        var compositeMask = SelectionGestures.CreateWandMask(
            doc, new DrawingPoint(0, 0), tolerance: 0, contiguous: true, sampleAllLayers: true);

        Assert.Equal(new byte[] { 255, 255, 255, 255 }, activeMask);
        Assert.Equal(new byte[] { 255, 0, 0, 0 }, compositeMask);

        Assert.Null(doc.Mask);
        Assert.Single(doc.Hist);
    }
}
