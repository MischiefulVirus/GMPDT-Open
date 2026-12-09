// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionLayerMaskTests
{
    private const ushort Full = ushort.MaxValue;
    private static readonly (ushort R, ushort G, ushort B) Pigment = (0x1234, 0x5678, 0xABCD);

    [Fact]
    public void ExactMaskAttenuationWithOneVisibleLayerCannotBypassMaskAndLeavesOriginalSamples()
    {
        var source = Paint(3, 1, Pigment, 0xFEDC);
        var project = new HighDepthProject(source, "Pigment");
        var edit = PrecisionTileRaster.Blank(3, 1, 1).Edit();
        edit.Set(0, 0, 0, 0x4321);
        edit.Set(1, 0, 0, Full);
        var mask = edit.Freeze();
        var masked = project.UpdateMask(0, mask);

        Assert.Same(project, project.UpdateMask(0, null));
        Assert.Same(masked, masked.UpdateMask(0, mask));
        Assert.Same(source, masked[0].Image);
        Assert.Same(mask, masked[0].Mask);
        Assert.NotSame(source, masked.Composite());
        Assert.Equal((Pigment.R, Pigment.G, Pigment.B, Attenuate(0xFEDC, 0x4321)), masked.Composite().Pixel(0, 0));
        Assert.Equal((Pigment.R, Pigment.G, Pigment.B, (ushort)0), masked.Composite().Pixel(1, 0));
        Assert.Equal(source.Pixel(2, 0), masked.Composite().Pixel(2, 0));
        Assert.Equal((Pigment.R, Pigment.G, Pigment.B, (ushort)0xFEDC), source.Pixel(0, 0));
        Assert.Equal((Pigment.R, Pigment.G, Pigment.B, (ushort)0xFEDC), source.Pixel(1, 0));

        var disabled = masked.UpdateMask(0, mask, enabled: false);
        Assert.Same(mask, disabled[0].Mask);
        Assert.False(disabled[0].HasEnabledMask);
        Assert.Same(source, disabled.Composite());
        Assert.Same(source, disabled.UpdateMask(0, null).Composite());
    }

    [Fact]
    public void MaskAttenuationRunsBeforeLayerOpacityAndLivePreviewDoesNotMutateProject()
    {
        var background = Paint(2, 1, (Full, 0, 0), Full);
        var top = Paint(2, 1, (0, 0, Full), 0x8765);
        var raw = new HighDepthProject(background, "Base").Add(top, "Top");
        const ushort opacity = 0x8123, hidden = 0x3412;
        var project = raw.Update(1, raw[1] with { Opacity = opacity });
        var edit = PrecisionTileRaster.Blank(2, 1, 1).Edit();
        edit.Set(0, 0, 0, hidden);
        var layers = project.PreviewLayers(1, overrideImage: null, overrideMask: edit.Freeze());
        var preview = HighDepthPng.CompositeAt(layers, 0, 0);
        ushort blue = (ushort)Math.Round((double)Attenuate(0x8765, hidden) * opacity / Full);
        Assert.Equal(((ushort)(Full - blue), (ushort)0, blue, Full), preview);
        Assert.Null(project[1].Mask);
        Assert.NotEqual(project.Composite().Pixel(0, 0), preview);

        var edited = project.UpdateMask(1, edit.Freeze()).Move(1, 0);
        Assert.Equal(hidden, edited[0].Mask!.Get(0, 0, 0));
        Assert.Null(edited[1].Mask);
        Assert.Same(top, edited[0].Image);
    }

    [Fact]
    public void MaskTilesCountTowardHistoryWithSharedBoundsAndCheckLayerSize()
    {
        var original = new HighDepthProject(HighDepthPng.Blank(65, 67), "Base");
        var edit = PrecisionTileRaster.Blank(65, 67, 1).Edit();
        edit.Set(0, 0, 0, 1);
        edit.Set(64, 66, 0, 0x1234);
        var masked = original.UpdateMask(0, edit.Freeze());
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Assert.Equal(0, original.CountNewTileBytes(seen));
        Assert.Equal((64 * 64 + 3) * sizeof(ushort), masked.CountNewTileBytes(seen));
        var disabled = masked.UpdateMask(0, masked[0].Mask, false);
        Assert.Equal(0, disabled.CountNewTileBytes(seen));
        edit.Set(64, 66, 0, 0x1235);
        var later = masked.UpdateMask(0, edit.Freeze());
        Assert.Equal(3 * sizeof(ushort), later.CountNewTileBytes(seen));
        Assert.Equal(0x1234, masked[0].Mask!.Get(64, 66, 0));
        Assert.Equal(0x1235, later[0].Mask!.Get(64, 66, 0));
        Assert.Throws<ArgumentException>(() => masked.ReplaceImage(0, HighDepthPng.Blank(67, 65)));
        Assert.Throws<ArgumentException>(() => disabled.ReplaceImage(0, HighDepthPng.Blank(67, 65)));
        Assert.Throws<ArgumentException>(() => original.UpdateMask(0, PrecisionTileRaster.Blank(65, 67, 2)));
        Assert.Throws<ArgumentException>(() => original.UpdateMask(0, PrecisionTileRaster.Blank(67, 65, 1)));

        var large = HighDepthPng.Blank(4096, 2048);
        var budget = new HighDepthProject(large, "Large").Add(large, "Another");
        Assert.Throws<ArgumentException>(() => budget.UpdateMask(0, PrecisionTileRaster.Blank(4096, 2048, 1)));
    }

    [Fact]
    public void MaskedArchiveUsesGrayscale16WithExactLowBytesAndDisabledState()
    {
        var original = Paint(3, 1, Pigment, 0xFEDC);
        var edit = PrecisionTileRaster.Blank(3, 1, 1).Edit();
        edit.Set(0, 0, 0, 0x0101);
        edit.Set(1, 0, 0, 0x0102);
        var project = new HighDepthProject(original, "First").UpdateMask(0, edit.Freeze(), enabled: false);
        using var archive = new MemoryStream();
        project.Write(archive);
        archive.Position = 0;

        using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var manifest = JsonDocument.Parse(zip.GetEntry("gmpdt-precision.json")!.Open());
            Assert.Equal(2, manifest.RootElement.GetProperty("Version").GetInt32());
            using var stream = zip.GetEntry("mask-0.png")!.Open();
            using var png = new MemoryStream();
            stream.CopyTo(png);
            byte[] bytes = png.ToArray();
            Assert.Equal(16, bytes[24]);
            Assert.Equal(0, bytes[25]);
            var row = InflatePng(bytes);
            Assert.Equal(1, row[0]);
            for (int i = 3; i < row.Length; i++) row[i] = unchecked((byte)(row[i] + row[i - 2]));
            Assert.Equal(0x0101, BinaryPrimitives.ReadUInt16BigEndian(row.AsSpan(1, 2)));
            Assert.Equal(0x0102, BinaryPrimitives.ReadUInt16BigEndian(row.AsSpan(3, 2)));
        }

        archive.Position = 0;
        var reopened = HighDepthProject.Read(archive);
        Assert.False(reopened[0].MaskEnabled);
        Assert.Equal(0x0102, reopened[0].Mask!.Get(1, 0, 0));
        Assert.Equal(original.Pixel(1, 0), reopened.Composite().Pixel(1, 0));
        Assert.Equal(Attenuate(0xFEDC, 0x0102),
            reopened.UpdateMask(0, reopened[0].Mask).Composite().Pixel(1, 0).A);
    }

    [Fact]
    public void OldUnmaskedArchiveStillReadsAndWritesVersionOne()
    {
        var rgb = Paint(2, 2, Pigment, Full);
        using var legacy = Archive("""{"Version":1,"Layers":[{"Name":"Old","Visible":true,"Opacity":65535}]}""", rgb);
        var restored = HighDepthProject.Read(legacy);
        Assert.Equal("Old", restored[0].Name);
        Assert.Null(restored[0].Mask);
        Assert.Equal(rgb.Pixel(1, 1), restored.Composite().Pixel(1, 1));

        using var saved = new MemoryStream();
        restored.Write(saved);
        saved.Position = 0;
        using var zip = new ZipArchive(saved, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("mask-0.png"));
        using var manifest = JsonDocument.Parse(zip.GetEntry("gmpdt-precision.json")!.Open());
        Assert.Equal(1, manifest.RootElement.GetProperty("Version").GetInt32());
        Assert.False(manifest.RootElement.GetProperty("Layers")[0].TryGetProperty("HasMask", out _));
    }

    [Fact]
    public void RejectsMissingWrongTypeWrongSizeOversizedAndVersionOneMaskEntries()
    {
        const string masked = """{"Version":2,"Layers":[{"Name":"Layer","Visible":true,"Opacity":65535,"HasMask":true}]}""";
        var rgb = Paint(2, 2, Pigment, Full);
        var mask = HighDepthPng.FromMaskRaster(PrecisionTileRaster.Blank(2, 2, 1));

        using var missing = Archive(masked, rgb);
        using var wrongType = Archive(masked, rgb, rgb.Write);
        using var wrongSize = Archive(masked, rgb, HighDepthPng.FromMaskRaster(PrecisionTileRaster.Blank(3, 2, 1)).Write);
        using var old = Archive(masked.Replace("\"Version\":2", "\"Version\":1", StringComparison.Ordinal), rgb, mask.Write);
        using var oversized = Archive(masked, rgb, entry =>
        {
            // 4 MiB metadata allowance plus 8 actual sample bytes, then one byte over.
            var zeros = new byte[4096];
            for (int i = 0; i < 1024; i++) entry.Write(zeros);
            entry.Write(zeros.AsSpan(0, 9));
        });
        using var invalidFlag = Archive("""{"Version":2,"Layers":[{"Name":"Layer","Visible":true,"Opacity":65535,"MaskDisabled":true}]}""", rgb);
        foreach (var bad in new[] { missing, wrongType, wrongSize, old, oversized, invalidFlag })
            Assert.Throws<InvalidDataException>(() => HighDepthProject.Read(bad));
    }

    private static ushort Attenuate(ushort alpha, ushort conceal) =>
        (ushort)(((long)alpha * (Full - conceal) + 32767) / Full);

    private static HighDepthPng Paint(int w, int h, (ushort R, ushort G, ushort B) color, ushort alpha)
    {
        var stroke = new HighDepthPng.PaintStroke(HighDepthPng.Blank(w, h), color, alpha, 1, erase: false);
        for (int y = 0; y < h; y++) stroke.DrawSegment(.5, y + .5, w - .5, y + .5);
        return stroke.Image;
    }

    private static MemoryStream Archive(string manifest, HighDepthPng image, Action<Stream>? mask = null)
    {
        var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var stream = zip.CreateEntry("gmpdt-precision.json").Open()) stream.Write(Encoding.UTF8.GetBytes(manifest));
            using (var stream = zip.CreateEntry("layer-0.png").Open()) image.Write(stream);
            if (mask != null)
            {
                using var stream = zip.CreateEntry("mask-0.png").Open();
                mask(stream);
            }
        }
        result.Position = 0;
        return result;
    }

    private static byte[] InflatePng(byte[] png)
    {
        using var compressed = new MemoryStream();
        int cursor = 8;
        while (cursor < png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(cursor));
            if (png.AsSpan(cursor + 4, 4).SequenceEqual("IDAT"u8))
                compressed.Write(png.AsSpan(cursor + 8, length));
            cursor += 12 + length;
        }
        compressed.Position = 0;
        using var inflater = new ZLibStream(compressed, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflater.CopyTo(raw);
        return raw.ToArray();
    }
    [Fact]
    public void GeometryKeepsPreciseMaskAndPixelsAlignedIncludingDisabledMasks()
    {
        var stroke = new HighDepthPng.PaintStroke(HighDepthPng.Blank(7, 5),
            (0x1235, 0x368F, 0xABCD), 65535, 1, erase: false);
        stroke.DrawSegment(1.5, 3.5, 1.5, 3.5);
        var mask = PrecisionTileRaster.Blank(7, 5, 1).Edit();
        mask.Set(1, 3, 0, 0x4567);
        var project = new HighDepthProject(stroke.Image, "Paint").UpdateMask(0, mask.Freeze(), enabled: false);

        var mirrored = project.TransformSingleLayer(image => image.Mirror(horizontal: true));
        Assert.Equal(0x4567, mirrored[0].Mask!.Get(5, 3, 0));
        Assert.Equal(stroke.Image.Pixel(1, 3), mirrored[0].Image.Pixel(5, 3));
        Assert.False(mirrored[0].MaskEnabled);
        var turned = mirrored.TransformSingleLayer(image => image.RotateClockwise());
        Assert.Equal((5, 7), (turned.Width, turned.Height));
        Assert.Equal(0x4567, turned[0].Mask!.Get(1, 5, 0));
        Assert.Equal(stroke.Image.Pixel(1, 3), turned[0].Image.Pixel(1, 5));
        Assert.Equal(65535 - 0x4567, turned.UpdateMask(0, turned[0].Mask).Composite().Pixel(1, 5).A);
        Assert.Equal(0x4567, project[0].Mask!.Get(1, 3, 0));
    }

    [Fact]
    public void LinearLightAloneUsesNewVersionAndEarlierLinearLightArchivesRemainReadable()
    {
        var project = new HighDepthProject(HighDepthPng.Blank(4, 3), "Linear").WithLinearLight(true);
        using var file = new MemoryStream();
        project.Write(file);
        file.Position = 0;
        using (var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true))
        using (var manifest = JsonDocument.Parse(archive.GetEntry("gmpdt-precision.json")!.Open()))
        {
            Assert.Equal(2, manifest.RootElement.GetProperty("Version").GetInt32());
            Assert.True(manifest.RootElement.GetProperty("LinearLight").GetBoolean());
            Assert.Null(archive.GetEntry("mask-0.png"));
        }

        using var old = new MemoryStream();
        using (var archive = new ZipArchive(old, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("gmpdt-precision.json").Open()))
                writer.Write("""{"Version":1,"Layers":[{"Name":"Linear","Visible":true,"Opacity":65535}],"LinearLight":true}""");
            using (var entry = archive.CreateEntry("layer-0.png").Open())
                HighDepthPng.Blank(4, 3).Write(entry);
        }
        old.Position = 0;
        Assert.True(HighDepthProject.Read(old).LinearLight);
    }

    [Fact]
    public void WholeCanvasGeometryMovesEachPrecisionLayerAndMaskAsOneRevision()
    {
        var bottomStroke = new HighDepthPng.PaintStroke(HighDepthPng.Blank(9, 5),
            (0x1234, 0x2345, 0x3456), 65535, 1, erase: false);
        bottomStroke.DrawSegment(2.5, 1.5, 2.5, 1.5);
        var topStroke = new HighDepthPng.PaintStroke(HighDepthPng.Blank(9, 5),
            (0x1235, 0xABCD, 0x6789), 65535, 1, erase: false);
        topStroke.DrawSegment(7.5, 3.5, 7.5, 3.5);
        var mask = PrecisionTileRaster.Blank(9, 5, 1).Edit();
        mask.Set(7, 3, 0, 0x2401);
        var original = new HighDepthProject(bottomStroke.Image, "Bottom")
            .Add(topStroke.Image, "Top")
            .UpdateMask(1, mask.Freeze())
            .WithLinearLight(true);
        original = original.Update(1, original[1] with { Opacity = 0xEF34, Visible = false, Mode = HighDepthProject.Blend.Screen });

        var turned = original.TransformCanvas(image => image.RotateClockwise());
        Assert.Equal((5, 9), (turned.Width, turned.Height));
        Assert.Equal(2, turned.Count);
        Assert.Equal("Bottom", turned[0].Name);
        Assert.Equal("Top", turned[1].Name);
        Assert.True(turned.LinearLight);
        Assert.False(turned[1].Visible);
        Assert.Equal(0xEF34, turned[1].Opacity);
        Assert.Equal(HighDepthProject.Blend.Screen, turned[1].Mode);
        Assert.Equal(bottomStroke.Image.Pixel(2, 1), turned[0].Image.Pixel(3, 2));
        Assert.Equal(topStroke.Image.Pixel(7, 3), turned[1].Image.Pixel(1, 7));
        Assert.Equal(0x2401, turned[1].Mask!.Get(1, 7, 0));
        Assert.Equal((9, 5), (original.Width, original.Height));
        Assert.Equal(0x2401, original[1].Mask!.Get(7, 3, 0));
    }

}
