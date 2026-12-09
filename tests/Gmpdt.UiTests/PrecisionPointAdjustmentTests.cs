// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionPointAdjustmentTests
{
    [Fact]
    public void InvertUsesEveryBitAndLeavesAlphaAndFullyHiddenColorsUnchanged()
    {
        var source = Fixture(6, new ushort[][] { [4660, 4661, 65535, 32769], [50001, 50002, 50677, 0] });
        var inverted = source.WithInvertedColors();
        Assert.Equal(((ushort)60875, (ushort)60874, (ushort)0, (ushort)32769), inverted.Pixel(0, 0));
        Assert.Equal(source.Pixel(1, 0), inverted.Pixel(1, 0));
        var reversed = inverted.WithInvertedColors();
        Assert.Equal(source.Pixel(0, 0), reversed.Pixel(0, 0));
        Assert.Equal(source.Pixel(1, 0), reversed.Pixel(1, 0));
        Assert.Equal(((ushort)4660, (ushort)4661, (ushort)65535, (ushort)32769), source.Pixel(0, 0));
    }

    [Fact]
    public void ExplicitAlphaPreventsAKeyCollisionAfterColorAdjustment()
    {
        var key = new ushort[] { 60875, 60874, 45535 };
        var source = Fixture(2, new ushort[][] { key, [4660, 4661, 20000] },
            new() { ["tRNS"] = Words(key) });
        var changed = source.WithInvertedColors();
        Assert.Equal("RGBA", changed.Channels);
        Assert.Equal(((ushort)60875, (ushort)60874, (ushort)45535, (ushort)0), changed.Pixel(0, 0));
        Assert.Equal(((ushort)60875, (ushort)60874, (ushort)45535, ushort.MaxValue), changed.Pixel(1, 0));
        var bytes = Encoded(changed);
        Assert.Equal(16, bytes[24]);
        Assert.Equal(6, bytes[25]);
        Assert.DoesNotContain("tRNS", Chunks(bytes).Keys);
        using var encoded = new MemoryStream(bytes);
        var reopened = HighDepthPng.Read(encoded);
        Assert.Equal(changed.Pixel(0, 0), reopened.Pixel(0, 0));
        Assert.Equal(changed.Pixel(1, 0), reopened.Pixel(1, 0));
    }

    [Fact]
    public void SaturationPreservesHueAndLightnessAndExposureRetainsLowBytesInBothModes()
    {
        var source = Fixture(6, new ushort[][] { [50000, 30000, 20000, 256], [4660, 4661, 32768, 65535], [4660, 4661, 4662, 1000] });
        Assert.Same(source, source.WithSaturation(100));
        Assert.Same(source, source.WithExposure(0));
        Assert.Equal(((ushort)42500, (ushort)32500, (ushort)27500, (ushort)256), source.WithSaturation(50).Pixel(0, 0));
        Assert.Equal(((ushort)4661, (ushort)4661, (ushort)4661, (ushort)1000), source.WithSaturation(0).Pixel(2, 0));
        Assert.Equal(((ushort)9320, (ushort)9322, ushort.MaxValue, ushort.MaxValue), source.WithExposure(1).Pixel(1, 0));
        // Independently computed from (L×2), sRGB EOTF and inverse at these input samples.
        Assert.Equal(((ushort)7427, (ushort)7429, (ushort)44947, ushort.MaxValue), source.WithExposure(1, linearSrgb: true).Pixel(1, 0));

        var gray = Fixture(4, new ushort[][] { [4661, 65432] });
        Assert.Same(gray, gray.WithSaturation(200));
        Assert.Equal("Grayscale + alpha", gray.WithExposure(1).Channels);
        Assert.Equal(((ushort)9322, (ushort)9322, (ushort)9322, (ushort)65432), gray.WithExposure(1).Pixel(0, 0));
        Assert.Throws<ArgumentException>(() => source.WithExposure(double.NaN));
        Assert.Throws<ArgumentException>(() => source.WithSaturation(201));
    }

    [Fact]
    public void SelectionUsesSixteenBitCoverageWithoutChangingUnselectedAlphaOrBackground()
    {
        ushort[] original = [256, 8192, 45312, 0x9235];
        byte[] background = Words(355, 600, 200);
        var src = Fixture(6, new[] { original, original, original }, new() { ["bKGD"] = background });
        Assert.Same(src, src.WithInvertedColors((_, _) => 0));
        var result = src.WithInvertedColors((x, _) => x switch { 0 => 0, 1 => 1, _ => 65535 });
        Assert.Equal(src.Pixel(0, 0), result.Pixel(0, 0));
        Assert.Equal(((ushort)257, (ushort)8193, (ushort)45312, (ushort)0x9235), result.Pixel(1, 0));
        Assert.Equal(((ushort)65279, (ushort)57343, (ushort)20223, (ushort)0x9235), result.Pixel(2, 0));
        Assert.Equal(background, Chunks(Encoded(result))["bKGD"]);
        Assert.Equal(Words(65180, 64935, 65335), Chunks(Encoded(src.WithInvertedColors()))["bKGD"]);
    }

    [Fact]
    public void EncodingProfileAndPhysicalMetadataSurviveAndUnsupportedLinearConversionIsRejected()
    {
        using var profile = new MemoryStream();
        profile.Write("Example"u8);
        profile.WriteByte(0); // profile name terminator
        profile.WriteByte(0); // zlib compression
        using (var compressed = new ZLibStream(profile, CompressionLevel.Fastest, true))
        {
            byte[] profileFixture = new byte[128];
            BinaryPrimitives.WriteInt32BigEndian(profileFixture, profileFixture.Length);
            "acsp"u8.CopyTo(profileFixture.AsSpan(36));
            compressed.Write(profileFixture);
        }
        byte[] icc = profile.ToArray();
        byte[] gamma = [0, 0, 177, 143];
        byte[] phys = [0, 0, 46, 35, 0, 0, 46, 35, 1];
        var input = Fixture(6, new ushort[][] { [4661, 40000, 23123, 57464] }, new()
        {
            ["iCCP"] = icc, ["gAMA"] = gamma, ["pHYs"] = phys, ["sBIT"] = [12, 12, 12, 16],
        });
        Assert.True(input.HasProfile);
        Assert.False(input.SupportsLinearExposure);
        Assert.Throws<ArgumentException>(() => input.WithExposure(1, linearSrgb: true));
        var output = input.WithExposure(1);
        Assert.True(input.SameColorEncoding(output));
        var chunks = Chunks(Encoded(output));
        Assert.Equal(icc, chunks["iCCP"]);
        Assert.Equal(gamma, chunks["gAMA"]);
        Assert.Equal(phys, chunks["pHYs"]);
        Assert.DoesNotContain("sBIT", chunks.Keys);
        Assert.Contains("sBIT", Chunks(Encoded(input)).Keys);
    }

    [AvaloniaFact]
    public async Task PrecisionDialogAppliesExposureAndCreatesOnlyOneUndoRevision()
    {
        var window = new HighDepthPngWindow();
        window.Show();
        try
        {
            var source = Fixture(6, new ushort[][] { [4661, 32768, 46, 32769] });
            var pane = window.Pane;
            window.SetImage(source, "Precision adjust");
            Assert.Contains(pane.GetLogicalDescendants().OfType<Button>(),
                button => AutomationProperties.GetName(button) == "Adjust 16-bit colors");
            var before = pane.CurrentProject;
            var canceled = pane.ShowPrecisionPointAdjustmentsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Click(dialog, "Cancel");
            await canceled;
            Assert.Same(before, pane.CurrentProject);

            var accepted = pane.ShowPrecisionPointAdjustmentsAsync();
            dialog = Assert.Single(window.OwnedWindows);
            dialog.GetLogicalDescendants().OfType<ComboBox>()
                .Single(item => AutomationProperties.GetName(item) == "Precision point adjustment").SelectedIndex = 2;
            dialog.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(item => AutomationProperties.GetName(item) == "Precision adjustment amount").Value = 1;
            Click(dialog, "Apply");
            await accepted;
            Assert.Equal(((ushort)9322, ushort.MaxValue, (ushort)92, (ushort)32769), pane.CurrentProject![0].Image.Pixel(0, 0));
            await pane.ApplyPrecisionPointAdjustmentAsync(PrecisionPointOperation.Exposure, 0);
            pane.StepHistory(undoing: true);
            Assert.Same(before, pane.CurrentProject);
            Assert.False(pane.HasUnsavedChanges);
            Assert.True(pane.CanRedo);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
        }

        static void Click(Window dialog, string caption) => dialog.GetLogicalDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, caption)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static byte[] Encoded(HighDepthPng image)
    {
        using var stream = new MemoryStream();
        image.Write(stream);
        return stream.ToArray();
    }

    private static Dictionary<string, byte[]> Chunks(byte[] bytes)
    {
        var values = new Dictionary<string, byte[]>();
        for (int offset = 8; offset < bytes.Length;)
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset));
            values[Encoding.ASCII.GetString(bytes, offset + 4, 4)] = bytes.AsSpan(offset + 8, size).ToArray();
            offset += size + 12;
        }
        return values;
    }

    private static HighDepthPng Fixture(byte type, ushort[][] pixels, Dictionary<string, byte[]>? metadata = null)
    {
        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, pixels.Length);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 1);
        header[8] = 16;
        header[9] = type;
        Add(png, "IHDR", header);
        if (metadata != null) foreach (var item in metadata) Add(png, item.Key, item.Value);
        using var zip = new MemoryStream();
        using (var zlib = new ZLibStream(zip, CompressionLevel.Fastest, true))
        {
            zlib.WriteByte(0);
            foreach (var pixel in pixels) zlib.Write(Words(pixel));
        }
        Add(png, "IDAT", zip.ToArray());
        Add(png, "IEND", []);
        png.Position = 0;
        return HighDepthPng.Read(png);
    }

    private static byte[] Words(params ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), values[i]);
        return bytes;
    }

    private static void Add(Stream stream, string kind, byte[] data)
    {
        Span<byte> cell = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(cell, data.Length);
        stream.Write(cell);
        byte[] type = Encoding.ASCII.GetBytes(kind);
        stream.Write(type);
        stream.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in type.Concat(data))
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(cell, ~crc);
        stream.Write(cell);
    }
}
