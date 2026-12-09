// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionClippingTests
{
    private const ushort Full = ushort.MaxValue;
    private static readonly (ushort R, ushort G, ushort B) Under = (0x1101, 0x2245, 0x3976);
    private static readonly (ushort R, ushort G, ushort B) Over = (0x9337, 0x6ABA, 0xDEF0);

    [Fact]
    public void ClippingPreservesBaseCoverageExactlyAndHonorsBothMasksAndOpacity()
    {
        const ushort baseAlpha = 0xD271, baseOpacity = 0x9823, baseMask = 0x2132;
        const ushort clipAlpha = 0xE1C3, clipOpacity = 0xB745, clipMask = 0x4921;
        var basis = Paint(3, Under, baseAlpha);
        var tint = Paint(3, Over, clipAlpha);
        var project = new HighDepthProject(basis, "Base").Add(tint, "Tint");
        project = project.Update(0, project[0] with { Opacity = baseOpacity, Mask = Mask(3, baseMask, Full) });
        project = project.Update(1, project[1] with { Opacity = clipOpacity, Mask = Mask(3, clipMask, 0, Full) });
        var clipped = project.SetClipping(1, true);

        var paintAmount = Strength(clipAlpha, clipOpacity, clipMask);
        var keepAlpha = ToWord(Strength(baseAlpha, baseOpacity, baseMask));
        var expected = (Mix(Under.R, Over.R, paintAmount), Mix(Under.G, Over.G, paintAmount),
            Mix(Under.B, Over.B, paintAmount), keepAlpha);
        var flat = clipped.Composite();
        Assert.Equal(expected, flat.Pixel(0, 0));
        Assert.Equal(expected, HighDepthPng.CompositeAt(clipped.PreviewLayers(1, null), 0, 0));
        Assert.Equal((Under.R, Under.G, Under.B, (ushort)0), flat.Pixel(1, 0)); // wholly hidden base
        Assert.Equal((Under.R, Under.G, Under.B, ToWord(Strength(baseAlpha, baseOpacity, 0))), flat.Pixel(2, 0));
        Assert.NotEqual(keepAlpha, project.Composite().Pixel(0, 0).A); // independent paint adds coverage
        Assert.Same(basis, clipped[0].Image);
        Assert.Same(tint, clipped[1].Image);
        Assert.False(project[1].Clipped);
        Assert.Same(clipped, clipped.SetClipping(1, true));
        var maskDisabled = clipped.UpdateMask(1, clipped[1].Mask, enabled: false).Composite().Pixel(0, 0);
        Assert.Equal(keepAlpha, maskDisabled.A);
        Assert.NotEqual(expected.Item1, maskDisabled.R);
    }

    [Fact]
    public void HiddenTransparentAndZeroOpacityBasesDoNotLeakPaintOntoEarlierLayers()
    {
        var lower = Paint(2, Under, Full);
        var transparent = Paint(2, (1, 2, 3), 0);
        var clippedPaint = Paint(2, Over, Full);
        var project = new HighDepthProject(lower, "Backdrop").Add(transparent, "Transparent").Add(clippedPaint, "Clip");
        var clipped = project.SetClipping(2, true);
        Assert.Equal(lower.Pixel(0, 0), clipped.Composite().Pixel(0, 0));
        Assert.Equal(lower.Pixel(0, 0), HighDepthPng.CompositeAt(clipped.PreviewLayers(0, null), 0, 0));
        var hidden = clipped.Update(1, clipped[1] with { Image = clippedPaint, Visible = false });
        Assert.Equal(lower.Pixel(0, 0), hidden.Composite().Pixel(0, 0));
        Assert.Equal(lower.Pixel(0, 0), HighDepthPng.CompositeAt(hidden.PreviewLayers(0, null), 0, 0));
        var zeroOpacity = hidden.Update(1, hidden[1] with { Visible = true, Opacity = 0 });
        Assert.Equal(lower.Pixel(0, 0), zeroOpacity.Composite().Pixel(0, 0));
    }

    [Fact]
    public void OrphanClipsAreDormantAndReorderReassignsTheGroupBase()
    {
        var clip = Paint(1, Over, Full);
        var orphan = new HighDepthProject(clip, "Orphan").SetClipping(0, true);
        Assert.Equal(((ushort)0, (ushort)0, (ushort)0, (ushort)0), orphan.Composite().Pixel(0, 0));
        Assert.Equal(orphan.Composite().Pixel(0, 0), HighDepthPng.CompositeAt(orphan.PreviewLayers(0, null), 0, 0));
        var basis = Paint(1, Under, 0x5311);
        var grouped = orphan.Add(basis, "Base").Move(0, 1);
        Assert.Equal((Over.R, Over.G, Over.B, (ushort)0x5311), grouped.Composite().Pixel(0, 0));
        Assert.Equal(((ushort)0, (ushort)0, (ushort)0, (ushort)0), grouped.Remove(0).Composite().Pixel(0, 0));
        Assert.Equal(clip.Pixel(0, 0), orphan.SetClipping(0, false).Composite().Pixel(0, 0));
    }

    [Fact]
    public void MembersBlendInOrderWithinIsolatedGroupAndLinearLightStillWorks()
    {
        const ushort alpha = 0x8101;
        var basis = Paint(1, Under, alpha);
        var first = Paint(1, Over, Full);
        var second = Paint(1, (0xABC0, 0x1401, 0x7123), 0x4321);
        var project = new HighDepthProject(basis, "Base").Add(first, "First").Add(second, "Second");
        project = project.Update(1, project[1] with { Mode = HighDepthProject.Blend.Multiply, Clipped = true });
        project = project.Update(2, project[2] with { Mode = HighDepthProject.Blend.Screen, Clipped = true });
        var pixel = project.Composite().Pixel(0, 0);
        Assert.Equal(alpha, pixel.A);
        double multiplied = (Under.R / (double)Full) * (Over.R / (double)Full);
        double screened = 1 - (1 - multiplied) * (1 - 0xABC0 / (double)Full);
        double amount = 0x4321 / (double)Full;
        Assert.Equal(ToWord(multiplied * (1 - amount) + screened * amount), pixel.R);
        Assert.NotEqual(pixel.R, project.Move(1, 2).Composite().Pixel(0, 0).R);

        var black = Paint(1, (0, 0, 0), Full);
        var white = Paint(1, (Full, Full, Full), 0x8000);
        var split = new HighDepthProject(black, "Black").Add(white, "White").SetClipping(1, true);
        Assert.Equal(0x8000, split.Composite().Pixel(0, 0).R);
        var linear = split.WithLinearLight(true).Composite().Pixel(0, 0);
        Assert.Equal(Full, linear.A);
        Assert.InRange(linear.R, 48000, 48500);
    }

    [Fact]
    public void ClippedArchivesRequireVersionThreeAndRoundTripTheirMaskAndPreview()
    {
        var basis = Paint(2, Under, 0x8ACC);
        var overlay = Paint(2, Over, Full);
        var plain = new HighDepthProject(basis, "Base").Add(overlay, "Tint");
        var masked = plain.UpdateMask(0, Mask(2, 0x1235, Full));
        var clipped = masked.SetClipping(1, true);
        using var v1 = Saved(plain);
        using var v2 = Saved(masked);
        using var v3 = Saved(clipped);
        Assert.Equal(1, ReadVersion(v1));
        Assert.Equal(2, ReadVersion(v2));
        Assert.Equal(3, ReadVersion(v3));
        Assert.False(HighDepthProject.Read(v1)[1].Clipped);
        Assert.False(HighDepthProject.Read(v2)[1].Clipped);

        var result = HighDepthProject.Read(v3);
        Assert.True(result[1].Clipped);
        Assert.Equal(0x1235, result[0].Mask!.Get(0, 0, 0));
        Assert.Equal(clipped.Composite().Pixel(0, 0), result.Composite().Pixel(0, 0));
        Assert.Equal(clipped.Composite().Pixel(1, 0), result.Composite().Pixel(1, 0));
        Assert.Equal(result.Composite().Pixel(0, 0), HighDepthPng.CompositeAt(result.PreviewLayers(0, null), 0, 0));

        using var falseV1 = LegacyWithClippingFlag(1, basis);
        using var falseV2 = LegacyWithClippingFlag(2, basis);
        Assert.Throws<InvalidDataException>(() => HighDepthProject.Read(falseV1));
        Assert.Throws<InvalidDataException>(() => HighDepthProject.Read(falseV2));
    }

    private static double Strength(ushort alpha, ushort opacity, ushort conceal) =>
        ((long)alpha * (Full - conceal) + Full / 2) / Full / (double)Full * (opacity / (double)Full);
    private static ushort Mix(ushort a, ushort b, double amount) => (ushort)Math.Round(a * (1 - amount) + b * amount, MidpointRounding.AwayFromZero);
    private static ushort ToWord(double value) => (ushort)Math.Round(Full * value, MidpointRounding.AwayFromZero);

    private static HighDepthPng Paint(int width, (ushort R, ushort G, ushort B) color, ushort alpha)
    {
        var stroke = new HighDepthPng.PaintStroke(HighDepthPng.Blank(width, 1), color, alpha, 1, erase: false);
        stroke.DrawSegment(.5, .5, width - .5, .5);
        return stroke.Image;
    }

    private static PrecisionTileRaster Mask(int width, params ushort[] values)
    {
        var editor = PrecisionTileRaster.Blank(width, 1, 1).Edit();
        for (int i = 0; i < values.Length; i++) editor.Set(i, 0, 0, values[i]);
        return editor.Freeze();
    }

    private static MemoryStream Saved(HighDepthProject project)
    {
        var output = new MemoryStream();
        project.Write(output);
        output.Position = 0;
        return output;
    }

    private static int ReadVersion(MemoryStream source)
    {
        int version;
        using (var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true))
        using (var entry = archive.GetEntry("gmpdt-precision.json")!.Open())
        using (var document = JsonDocument.Parse(entry))
            version = document.RootElement.GetProperty("Version").GetInt32();
        source.Position = 0;
        return version;
    }

    private static MemoryStream LegacyWithClippingFlag(int version, HighDepthPng raster)
    {
        var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var manifest = archive.CreateEntry("gmpdt-precision.json").Open())
                manifest.Write(Encoding.UTF8.GetBytes($$"""{"Version":{{version}},"Layers":[{"Name":"Unmarked","Visible":true,"Opacity":65535,"Clipped":true}]}"""));
            using var image = archive.CreateEntry("layer-0.png").Open();
            raster.Write(image);
        }
        output.Position = 0;
        return output;
    }
}
