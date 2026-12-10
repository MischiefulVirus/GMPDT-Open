// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EffectDragPreviewPolicyTests
{
    [Fact]
    public void GenuineBuiltInSlidersOptInButLookalikesAndParameterlessEffectsDoNot()
    {
        var registered = EffectNamed("Gaussian Blur");
        Assert.True(EffectDragPreviewPolicy.CanUse(registered));
        Assert.True(EffectDragPreviewPolicy.CanUse(EffectNamed("Hue / Saturation")));
        Assert.False(EffectDragPreviewPolicy.CanUse(EffectNamed("Invert Colors")));
        Assert.False(EffectDragPreviewPolicy.CanUse(null));
        Assert.False(EffectDragPreviewPolicy.CanUse(new Effect
        {
            Name = registered.Name, Cat = registered.Cat, Ps = registered.Ps, Run = registered.Run,
        }));
        Assert.False(EffectDragPreviewPolicy.CanUse(new Effect
        {
            Name = registered.Name, Ps = registered.Ps, Run = registered.Run, PluginEffectId = "test/builtin-lookalike",
        }));
    }

    [Fact]
    public void DatamoshAndOtherPixelKernelsScaleWithoutMutatingOriginalValues()
    {
        double[] original = [16, 55, -123, 55, 8, 85, 42];
        var datamosh = EffectNamed("Datamosh Motion Vectors");
        Assert.Equal(new double[] { 4, 14, -123, 55, 8, 85, 42 },
            EffectDragPreviewPolicy.ScaleValues(datamosh, original, .25));
        Assert.Equal(new double[] { 2, 1, -123, 55, 8, 85, 42 },
            EffectDragPreviewPolicy.ScaleValues(datamosh, original, .01));
        Assert.Equal(new double[] { 16, 55, -123, 55, 8, 85, 42 }, original);
        Assert.Equal(new double[] { 2, 6 }, Scale("Gaussian Blur+", .15, 16, 6));
        Assert.Equal(new double[] { 120, 1 }, Scale("Motion Blur", .01, 120, 80));
    }

    [Fact]
    public void LabelsThatLookSpatialDoNotScaleUnlessTheirUnitsAreKnown()
    {
        Assert.Equal(new double[] { 70, 110 }, Scale("Vignette", .2, 70, 110));
        Assert.Equal(new double[] { 32, 66 }, Scale("Displacement", .999, 32, 66));
        Assert.Equal(new double[] { 32, 16 }, Scale("Displacement", .25, 32, 66));
        Assert.Equal(new double[] { -3.25, 41, 63, 90 },
            Scale("Radial Chromatic Aberration", .25, -13, 41, 63, 90));
        Assert.Equal(new double[] { 0, 30, 45, 12, 13 }, Scale("Radial Streak Blur", .2, 0, 30, 45, 12, 13));
    }

    [Fact]
    public void ChoiceColorAndUnsignedFlagsStayUntouchedAndInvalidScaleCopiesInputs()
    {
        var dots = EffectNamed("Dots (Square)");
        double[] stock = dots.Ps.Select(parameter => parameter.Def).ToArray();
        double[] scaled = EffectDragPreviewPolicy.ScaleValues(dots, stock, .25);
        Assert.True(scaled[0] < stock[0]);
        Assert.Equal(stock[1..], scaled[1..]);

        // The third parameter chooses a source; it is never a spatial scalar.
        Assert.Equal(new double[] { 20, 45, 3, 91 }, Scale("Self Displacement", .25, 82, 45, 3, 91));
        double[] values = [12, 7];
        var unchanged = EffectDragPreviewPolicy.ScaleValues(EffectNamed("Gaussian Blur+"), values, double.NaN);
        Assert.Equal(values, unchanged);
        Assert.NotSame(values, unchanged);
    }

    private static Effect EffectNamed(string name) =>
        Fx.FindEffect(name) ?? throw new InvalidOperationException($"Expected built-in effect '{name}'.");

    private static double[] Scale(string effect, double factor, params double[] values) =>
        EffectDragPreviewPolicy.ScaleValues(EffectNamed(effect), values, factor);
}
