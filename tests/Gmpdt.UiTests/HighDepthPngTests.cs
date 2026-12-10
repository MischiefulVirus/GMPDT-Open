// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed partial class HighDepthPngTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentPngFixtureKeepsLowBytesAlphaAcrossFiltersAndInterlace(bool interlaced)
    {
        using var fixture = Fixture(11, 9, 6, interlaced);
        var png = HighDepthPng.Read(fixture);
        for (int y = 0; y < 9; y++)
            for (int x = 0; x < 11; x++)
                Assert.Equal((Sample(x, y, 0), Sample(x, y, 1), Sample(x, y, 2), Sample(x, y, 3)), png.Pixel(x, y));

        using var saved = new MemoryStream();
        png.Write(saved);
        byte[] bytes = saved.ToArray();
        Assert.Equal(16, bytes[24]); // IHDR bit-depth byte
        Assert.Equal(6, bytes[25]); // original RGBA PNG type
        saved.Position = 0;
        var reopened = HighDepthPng.Read(saved);
        Assert.Equal(png.Pixel(10, 8), reopened.Pixel(10, 8));
        // Verify every emitted sample independently; the writer emits one Sub-filtered pass.
        byte[] inflated = InflateIdat(bytes);
        const int stride = 11 * 8 + 1;
        Assert.Equal(9 * stride, inflated.Length);
        for (int y = 0; y < 9; y++)
        {
            int offset = y * stride;
            Assert.Equal(1, inflated[offset]);
            for (int b = 8; b < stride - 1; b++)
                inflated[offset + 1 + b] = unchecked((byte)(inflated[offset + 1 + b] + inflated[offset + 1 + b - 8]));
            for (int x = 0; x < 11; x++)
                for (int k = 0; k < 4; k++)
                    Assert.Equal(Sample(x, y, k), BinaryPrimitives.ReadUInt16BigEndian(inflated.AsSpan(offset + 1 + x * 8 + k * 2)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void GeometryIsLosslessAndRetainsChannelLayoutAndResolution(int colorType)
    {
        using var fixture = Fixture(5, 3, colorType, false);
        var png = HighDepthPng.Read(fixture);
        var keep = png.Pixel(1, 2);
        Assert.NotEqual((ushort)0, keep.R);
        if (colorType is 0 or 4) { Assert.Equal(keep.R, keep.G); Assert.Equal(keep.R, keep.B); }
        if (colorType is 0 or 2) Assert.Equal(ushort.MaxValue, keep.A);

        png.Mirror(horizontal: true);
        Assert.Equal(keep, png.Pixel(3, 2));
        png.Mirror(horizontal: false);
        Assert.Equal(keep, png.Pixel(3, 0));
        png.RotateClockwise();
        Assert.Equal((3, 5), (png.Width, png.Height));
        Assert.Equal(keep, png.Pixel(2, 3));

        using var saved = new MemoryStream();
        png.Write(saved);
        byte[] bytes = saved.ToArray();
        Assert.Equal(colorType, bytes[25]);
        var resolution = Chunk(bytes, "pHYs");
        Assert.Equal(4000, BinaryPrimitives.ReadInt32BigEndian(resolution));
        Assert.Equal(3000, BinaryPrimitives.ReadInt32BigEndian(resolution.AsSpan(4)));
        Assert.Equal(45455, BinaryPrimitives.ReadInt32BigEndian(Chunk(bytes, "gAMA")));
        saved.Position = 0;
        var reopened = HighDepthPng.Read(saved);
        Assert.Equal(keep, reopened.Pixel(2, 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void LevelsKeepsLowSampleBitsAndResolvesTransparencyBeforeClipping(int type)
    {
        using var fixture = Fixture(3, 2, type, false, keyed: type is 0 or 2);
        var image = HighDepthPng.Read(fixture);
        var corrected = image.WithLevels(7000, 65000, 1);
        Assert.Equal((ushort)0, corrected.Pixel(0, 0).R);
        Assert.Equal((ushort)0, corrected.Pixel(1, 0).R);
        Assert.Equal(image.Pixel(0, 0).A, corrected.Pixel(0, 0).A);
        Assert.Equal(image.Pixel(1, 0).A, corrected.Pixel(1, 0).A);
        if (type is 0 or 2)
        {
            Assert.Equal((ushort)0, corrected.Pixel(0, 0).A);
            Assert.Equal(ushort.MaxValue, corrected.Pixel(1, 0).A);
        }
        var changed = corrected.Pixel(2, 1);
        ushort expected = (ushort)Math.Round(65535d * (Sample(2, 1, 0) - 7000) / 58000);
        Assert.NotEqual(0, expected % 257);
        Assert.Equal(expected, changed.R);
        Assert.Equal(Sample(2, 1, 0), image.Pixel(2, 1).R);
        using var output = new MemoryStream();
        corrected.Write(output);
        byte[] bytes = output.ToArray();
        Assert.Equal(16, bytes[24]);
        Assert.Equal(type is 0 or 4 ? 4 : 6, bytes[25]);
        int bpp = (type is 0 or 4 ? 2 : 4) * 2;
        int row = 3 * bpp + 1;
        byte[] inflated = InflateIdat(bytes);
        for (int i = row + 1 + bpp; i < row * 2; i++)
            inflated[i] = unchecked((byte)(inflated[i] + inflated[i - bpp]));
        Assert.Equal(expected, BinaryPrimitives.ReadUInt16BigEndian(inflated.AsSpan(row + 1 + 2 * bpp)));
        Assert.Equal(changed.A, BinaryPrimitives.ReadUInt16BigEndian(inflated.AsSpan(row + 1 + 3 * bpp - 2)));
    }

    [AvaloniaFact]
    public async Task LevelsUsesSixteenBitControlsAndUndoRedo()
    {
        using var fixture = Fixture(3, 2, 6, false);
        var tool = new HighDepthPngWindow();
        tool.Show();
        try
        {
            tool.SetImage(HighDepthPng.Read(fixture), "Levels.png");
            tool.InspectPixel(2, 1);
            string original = tool.InspectedValues;
            var input = tool.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Input black");
            input.Value = 200;
            await tool.ApplyLevels();
            tool.InspectPixel(2, 1);
            string adjusted = tool.InspectedValues;
            Assert.NotEqual(original, adjusted);
            Click("Undo");
            tool.InspectPixel(2, 1);
            Assert.Equal(original, tool.InspectedValues);
            Click("Redo");
            tool.InspectPixel(2, 1);
            Assert.Equal(adjusted, tool.InspectedValues);
        }
        finally { tool.Close(); }

        void Click(string label) => tool.GetLogicalDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [Fact]
    public void PrecisionStrokePreservesLowerBytesAndCoversContinuousPathWithoutJointBuildup()
    {
        using var input = Fixture(15, 12, 6, false);
        var source = HighDepthPng.Read(input);
        var color = (R: (ushort)0x1234, G: (ushort)0xabcd, B: (ushort)0x3456);
        var stroke = new HighDepthPng.PaintStroke(source, color, 32768, 3, erase: false);
        stroke.DrawSegment(1.5, 5.5, 6.5, 5.5);
        var joint = stroke.Image.Pixel(6, 5);
        stroke.DrawSegment(6.5, 5.5, 12.5, 5.5);
        Assert.True(stroke.Changed);
        Assert.Equal(joint, stroke.Image.Pixel(6, 5));
        double a = source.Pixel(6, 5).A / 65535d, ink = 32768 / 65535d;
        Assert.Equal((ushort)Math.Round(65535 * (ink + a * (1 - ink))), joint.A);
        Assert.Equal((ushort)Math.Round((color.R * ink + source.Pixel(6, 5).R * a * (1 - ink)) / (ink + a * (1 - ink))), joint.R);
        Assert.Equal(source.Pixel(14, 1), stroke.Image.Pixel(14, 1));

        using var opaquePng = Fixture(4, 4, 2, false, keyed: true);
        var keyed = HighDepthPng.Read(opaquePng);
        var eraser = new HighDepthPng.PaintStroke(keyed, default, 255, 1, erase: true);
        eraser.DrawSegment(2.5, 2.5, 2.5, 2.5);
        Assert.Equal(keyed.Pixel(0, 0), eraser.Image.Pixel(0, 0));
        Assert.Equal((ushort)(65535 - 255), eraser.Image.Pixel(2, 2).A);
        Assert.Equal(keyed.Pixel(2, 2).R, eraser.Image.Pixel(2, 2).R);
        using var saved = new MemoryStream();
        eraser.Image.Write(saved);
        saved.Position = 0;
        Assert.Equal(eraser.Image.Pixel(2, 2), HighDepthPng.Read(saved).Pixel(2, 2));
    }

    [AvaloniaFact]
    public void PrecisionBrushReallyPaintsOnPointerInput()
    {
        using var fixture = Fixture(32, 32, 6, false);
        var tool = new HighDepthPngWindow();
        tool.Show();
        try
        {
            tool.SetImage(HighDepthPng.Read(fixture), "Paint.png");
            var selector = tool.GetLogicalDescendants().OfType<ComboBox>()
                .Single(control => AutomationProperties.GetName(control) == "16-bit PNG mode");
            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            using (tool.CaptureRenderedFrame()) { }
            var preview = tool.GetLogicalDescendants().OfType<Image>()
                .Single(control => AutomationProperties.GetName(control) == "PNG inspection preview");
            Point click = preview.TranslatePoint(new Point(10.5, 10.5), tool)!.Value;
            tool.MouseDown(click, MouseButton.Left, RawInputModifiers.None);
            tool.MouseUp(click, MouseButton.Left, RawInputModifiers.None);
            tool.InspectPixel(10, 10);
            Assert.Equal("(10, 10)    R 4660    G 43981    B 26505    A 65535", tool.InspectedValues);
        }
        finally { tool.Close(); }
    }

    [Fact]
    public void LayeredArchiveKeepsNeighboringLowBytesAndIndependentOpacity()
    {
        var first = HighDepthPng.Blank(12, 10);
        var other = HighDepthPng.Blank(12, 10);
        var lower = new HighDepthPng.PaintStroke(first, (0x1234, 0x4567, 0x89ab), 65535, 1, erase: false);
        var upper = new HighDepthPng.PaintStroke(other, (0x1236, 0x4567, 0x89ab), 65535, 1, erase: false);
        lower.DrawSegment(5.5, 5.5, 5.5, 5.5);
        upper.DrawSegment(5.5, 5.5, 5.5, 5.5);
        var project = new HighDepthProject(lower.Image, "Base").Add(upper.Image, "Wash");
        project = project.Update(1, project[1] with { Opacity = 32768 });
        Assert.Equal((ushort)0x1235, project.Composite().Pixel(5, 5).R);
        using var archive = new MemoryStream();
        project.Write(archive);
        archive.Position = 0;
        var reopened = HighDepthProject.Read(archive);
        Assert.Equal("Wash", reopened[1].Name);
        Assert.Equal((ushort)32768, reopened[1].Opacity);
        Assert.Equal((ushort)0x1234, reopened[0].Image.Pixel(5, 5).R);
        Assert.Equal((ushort)0x1236, reopened[1].Image.Pixel(5, 5).R);
        Assert.Equal((ushort)0x1235, reopened.Composite().Pixel(5, 5).R);
        var hidden = reopened.Update(1, reopened[1] with { Visible = false });
        Assert.Equal((ushort)0x1234, hidden.Composite().Pixel(5, 5).R);
        Assert.Equal((ushort)0x1236, hidden[1].Image.Pixel(5, 5).R);
        Assert.Throws<ArgumentException>(() => hidden.Add(HighDepthPng.Blank(2, 1), "wrong size"));

        var multiply = reopened.Update(1, reopened[1] with { Opacity = 65535, Mode = HighDepthProject.Blend.Multiply });
        ushort product = (ushort)Math.Round((double)0x1234 * 0x1236 / 65535d);
        Assert.Equal(product, multiply.Composite().Pixel(5, 5).R);
        using var multiplyArchive = new MemoryStream();
        multiply.Write(multiplyArchive);
        multiplyArchive.Position = 0;
        Assert.Equal(HighDepthProject.Blend.Multiply, HighDepthProject.Read(multiplyArchive)[1].Mode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrecisionBlurIsAlphaAwareAndRetainsSubByteSamples(bool linear)
    {
        var blank = HighDepthPng.Blank(3, 1);
        var dab = new HighDepthPng.PaintStroke(blank, (0x1234, 0x5678, 0x9abc), 0x7777, 1, false);
        dab.DrawSegment(1.5, .5, 1.5, .5);
        var altered = dab.Image.WithGaussianBlur(1, linear);
        double neighborWeight = Math.Exp(-2) / (1 + 2 * Math.Exp(-2));
        ushort alpha = (ushort)Math.Round(0x7777 * neighborWeight);
        var left = altered.Pixel(0, 0);
        var right = altered.Pixel(2, 0);
        Assert.Equal(((ushort)0x1234, (ushort)0x5678, (ushort)0x9abc, alpha), left);
        Assert.Equal(left, right);
        Assert.Equal((ushort)0, dab.Image.Pixel(0, 0).A);
    }

    [Fact]
    public void TiledGrayscaleCompositeExportsOnlyGrayAndAlpha()
    {
        using var gray = Fixture(67, 65, 0, false);
        var source = HighDepthPng.Read(gray);
        var layered = new HighDepthProject(source, "Gray").Add(source.BlankLayer(), "Clear");
        using var output = new MemoryStream();
        layered.Composite().Write(output);
        output.Position = 0;
        var reopened = HighDepthPng.Read(output);
        Assert.True(reopened.IsGrayscale);
        Assert.Equal("Grayscale + alpha", reopened.Channels);
        foreach (var point in new[] { (0, 0), (63, 63), (64, 64), (66, 64) })
            Assert.Equal(source.Pixel(point.Item1, point.Item2), reopened.Pixel(point.Item1, point.Item2));
    }

    [Fact]
    public void LinearSrgbCompositesLightAndPersistsWithoutMislabelingGammaOnlyInputs()
    {
        var blank = HighDepthPng.Blank(2, 2);
        var black = new HighDepthPng.PaintStroke(blank, (0, 0, 0), 65535, 1, erase: false);
        var white = new HighDepthPng.PaintStroke(blank, (65535, 65535, 65535), 65535, 1, erase: false);
        black.DrawSegment(.5, .5, .5, .5);
        white.DrawSegment(.5, .5, .5, .5);
        var project = new HighDepthProject(black.Image, "Black").Add(white.Image, "White");
        project = project.Update(1, project[1] with { Opacity = 32768 });
        Assert.Equal((ushort)32768, project.Composite().Pixel(0, 0).R);
        var linear = project.WithLinearLight(true);
        var copy = linear.Composite().Pixel(0, 0);
        double sample = 32768d / 65535;
        ushort expected = (ushort)Math.Round(65535 * (1.055 * Math.Pow(sample, 1 / 2.4) - .055));
        Assert.Equal((expected, expected, expected, ushort.MaxValue), copy);
        using var archive = new MemoryStream();
        linear.Write(archive);
        archive.Position = 0;
        var reopened = HighDepthProject.Read(archive);
        Assert.True(reopened.LinearLight);
        Assert.Equal(copy, reopened.Composite().Pixel(0, 0));

        using var input = Fixture(2, 2, 2, false); // explicit gamma (not an sRGB transfer tag)
        var tagged = new HighDepthProject(HighDepthPng.Read(input), "Gamma only");
        Assert.False(tagged.CanUseLinearLight);
        Assert.Throws<ArgumentException>(() => tagged.WithLinearLight(true));
    }

    [Theory]
    [InlineData("cICP", 4)]
    [InlineData("mDCV", 24)]
    [InlineData("cLLI", 8)]
    public void HdrMetadataBlocksSrgbMathAndIncompatibleLayerEncoding(string tag, int length)
    {
        var data = new byte[length];
        if (tag == "cICP") { data[0] = 9; data[1] = 16; data[3] = 1; } // BT.2020 / PQ RGB
        else data[^1] = 1;
        using var first = Fixture(2, 2, 2, false, gammaTag: false, extra: (tag, data));
        var image = HighDepthPng.Read(first);
        var project = new HighDepthProject(image, "HDR");
        Assert.False(project.CanUseLinearLight);
        Assert.Throws<ArgumentException>(() => project.WithLinearLight(true));
        using var untagged = Fixture(2, 2, 2, false, gammaTag: false);
        Assert.Throws<ArgumentException>(() => project.Add(HighDepthPng.Read(untagged), "Untagged"));
        byte[] different = (byte[])data.Clone();
        different[tag == "cICP" ? 1 : length - 1] = tag == "cICP" ? (byte)18 : (byte)2;
        using var mismatch = Fixture(2, 2, 2, false, gammaTag: false, extra: (tag, different));
        Assert.Throws<ArgumentException>(() => project.Add(HighDepthPng.Read(mismatch), "Different encoding"));
        using var roundTrip = new MemoryStream();
        image.Write(roundTrip);
        roundTrip.Position = 0;
        var reopened = HighDepthPng.Read(roundTrip);
        Assert.False(reopened.SupportsLinearSrgb);
        Assert.Equal(2, project.Add(reopened, "Same encoding").Count);
    }

    [AvaloniaFact]
    public void PrecisionWorkspaceCanAddReorderAndUndoLayerEdits()
    {
        var tool = new HighDepthPngWindow();
        tool.Show();
        try
        {
            tool.SetImage(HighDepthPng.Blank(8, 8), "Canvas.png");
            var chooser = tool.GetLogicalDescendants().OfType<ComboBox>()
                .Single(control => AutomationProperties.GetName(control) == "Precision layer");
            Click("New Layer");
            Assert.Equal(1, chooser.SelectedIndex);
            Assert.Equal(new[] { "1. Canvas", "2. Layer 2" }, chooser.ItemsSource!.Cast<string>());
            Click("Lower");
            Assert.Equal(0, chooser.SelectedIndex);
            Assert.Equal(new[] { "1. Layer 2", "2. Canvas" }, chooser.ItemsSource!.Cast<string>());
            Click("Undo");
            Assert.Equal(1, chooser.SelectedIndex);
            Assert.Equal(new[] { "1. Canvas", "2. Layer 2" }, chooser.ItemsSource!.Cast<string>());
        }
        finally { tool.Close(); }

        void Click(string label) => tool.GetLogicalDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [Fact]
    public void RejectsEightBitOversizedDimensionsCorruptionAndExcessInflation()
    {
        using var lowDepth = Fixture(2, 2, 6, false, bitDepth: 8);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(lowDepth));
        using var oversized = Fixture(2, 2, 6, false, declaredWidth: 32_769);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(oversized));
        using var pixelLimit = Fixture(2, 2, 6, false, declaredWidth: 30_000, declaredHeight: 500);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(pixelLimit));
        using var overflow = Fixture(2, 2, 6, false, tail: 1);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(overflow));
        using var normal = Fixture(2, 2, 6, false);
        var damaged = normal.ToArray();
        damaged[^1] ^= 1;
        using var corrupt = new MemoryStream(damaged);
        Assert.Throws<InvalidDataException>(() => HighDepthPng.Read(corrupt));
    }

    [Fact]
    public void SavingCopyNeverReplacesAnExistingFile()
    {
        using var fixture = Fixture(2, 2, 6, false);
        var image = HighDepthPng.Read(fixture);
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-high-depth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string destination = Path.Combine(directory, "copy.png");
            image.SaveNewFile(destination);
            Assert.Equal(image.Pixel(1, 1), HighDepthPng.Load(destination).Pixel(1, 1));
            byte[] original = File.ReadAllBytes(destination);
            image.Mirror(horizontal: false);
            Assert.Throws<IOException>(() => image.SaveNewFile(destination));
            Assert.Equal(original, File.ReadAllBytes(destination));
            Assert.Single(Directory.EnumerateFiles(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [AvaloniaFact]
    public void FileMenuOpensAnIndependentPixelInspector()
    {
        using var fixture = Fixture(3, 2, 6, true);
        var main = new MainWindow();
        main.Show();
        try
        {
            var menu = main.GetLogicalDescendants().OfType<MenuItem>()
                .Single(item => AutomationProperties.GetName(item) == "16-bit PNG Tool");
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var tool = Assert.IsType<HighDepthPngWindow>(Assert.Single(main.OwnedWindows));
            tool.SetImage(HighDepthPng.Read(fixture), "Precision.png");
            tool.InspectPixel(2, 1);
            Assert.Equal($"(2, 1)    R {Sample(2, 1, 0)}    G {Sample(2, 1, 1)}    B {Sample(2, 1, 2)}    A {Sample(2, 1, 3)}",
                tool.InspectedValues);
            tool.Close();
        }
        finally
        {
            foreach (var owned in main.OwnedWindows.ToArray()) owned.Close();
            main.Close();
        }
    }

    private static ushort Sample(int x, int y, int channel) =>
        (ushort)(35 + (x * 4627 + y * 6143 + channel * 1871) % 65490);

    private static MemoryStream Fixture(int width, int height, int colorType, bool interlaced,
        int bitDepth = 16, int declaredWidth = 0, int declaredHeight = 0, int tail = 0, bool keyed = false,
        bool gammaTag = true, (string Name, byte[] Data)? extra = null)
    {
        var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13], pHYs = new byte[9], gamma = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, declaredWidth == 0 ? width : declaredWidth);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), declaredHeight == 0 ? height : declaredHeight);
        header[8] = (byte)bitDepth;
        header[9] = (byte)colorType;
        header[12] = interlaced ? (byte)1 : (byte)0;
        WriteChunk(png, "IHDR", header);
        BinaryPrimitives.WriteInt32BigEndian(gamma, 45455);
        if (gammaTag) WriteChunk(png, "gAMA", gamma);
        if (extra is { } chunk) WriteChunk(png, chunk.Name, chunk.Data);
        BinaryPrimitives.WriteInt32BigEndian(pHYs, 3000);
        BinaryPrimitives.WriteInt32BigEndian(pHYs.AsSpan(4), 4000);
        pHYs[8] = 1;
        WriteChunk(png, "pHYs", pHYs);
        if (keyed)
        {
            var key = new byte[colorType == 0 ? 2 : 6];
            for (int k = 0; k < key.Length / 2; k++)
                BinaryPrimitives.WriteUInt16BigEndian(key.AsSpan(k * 2), Sample(0, 0, k));
            WriteChunk(png, "tRNS", key);
        }
        using var deflated = new MemoryStream();
        using (var compressed = new ZLibStream(deflated, CompressionLevel.Fastest, leaveOpen: true))
        {
            if (interlaced)
            {
                // Standard Adam7 pass order, independently assembled by the fixture.
                WritePass(0, 0, 8, 8); WritePass(4, 0, 8, 8); WritePass(0, 4, 4, 8);
                WritePass(2, 0, 4, 4); WritePass(0, 2, 2, 4); WritePass(1, 0, 2, 2);
                WritePass(0, 1, 1, 2);
            }
            else WritePass(0, 0, 1, 1);
            while (tail-- > 0) compressed.WriteByte(0);

            void WritePass(int startX, int startY, int dx, int dy)
            {
                if (width <= startX || height <= startY) return;
                int channels = colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };
                int bpp = channels * 2;
                byte[] previous = new byte[((width - startX + dx - 1) / dx) * bpp];
                int rowNumber = 0;
                for (int y = startY; y < height; y += dy)
                {
                    var row = new byte[previous.Length];
                    for (int x = startX, p = 0; x < width; x += dx)
                        for (int k = 0; k < channels; k++, p += 2)
                            BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(p), Sample(x, y, k));
                    int filter = rowNumber++ % 5;
                    compressed.WriteByte((byte)filter);
                    for (int i = 0; i < row.Length; i++)
                    {
                        int left = i >= bpp ? row[i - bpp] : 0;
                        int top = previous[i];
                        int diagonal = i >= bpp ? previous[i - bpp] : 0;
                        int prediction = filter switch
                        {
                            1 => left, 2 => top, 3 => (left + top) / 2,
                            4 => new[] { left, top, diagonal }.OrderBy(value => Math.Abs(value - (left + top - diagonal))).First(),
                            _ => 0,
                        };
                        compressed.WriteByte(unchecked((byte)(row[i] - prediction)));
                    }
                    previous = row;
                }
            }
        }
        byte[] packed = deflated.ToArray();
        WriteChunk(png, "IDAT", packed.AsSpan(0, packed.Length / 2));
        WriteChunk(png, "IDAT", packed.AsSpan(packed.Length / 2));
        WriteChunk(png, "IEND", ReadOnlySpan<byte>.Empty);
        png.Position = 0;
        return png;
    }

    private static void WriteChunk(Stream output, string name, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        var type = Encoding.ASCII.GetBytes(name);
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        output.Write(type);
        output.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in type.Concat(data.ToArray()))
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        output.Write(word);
    }

    private static byte[] InflateIdat(byte[] png)
    {
        using var packed = new MemoryStream();
        for (int p = 8; p < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(p));
            if (png.AsSpan(p + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(png.AsSpan(p + 8, length));
            p += length + 12;
        }
        packed.Position = 0;
        using var output = new MemoryStream();
        using var decompressed = new ZLibStream(packed, CompressionMode.Decompress);
        decompressed.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] Chunk(byte[] png, string name)
    {
        var type = Encoding.ASCII.GetBytes(name);
        for (int p = 8; p < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(p));
            if (png.AsSpan(p + 4, 4).SequenceEqual(type)) return png.AsSpan(p + 8, length).ToArray();
            p += length + 12;
        }
        throw new InvalidDataException("Missing fixture chunk: " + name);
    }
}
