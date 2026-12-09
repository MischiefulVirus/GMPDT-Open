// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CompactInkLayerTests
{
    [Fact]
    public void BinaryAndSoftInkUseDistinctCompactCoverageAndRejectInvalidPadding()
    {
        using var bitmap = Px.Make(9, 1);
        Px.Set(bitmap, new[] { Pixel(0), Pixel(127), Pixel(128), Pixel(200), Pixel(255), Pixel(127), Pixel(0), Pixel(0), Pixel(255) });
        var binary = CompactInkRaster.FromProjection(bitmap, 1, 0xDA1950);
        var soft = CompactInkRaster.FromProjection(bitmap, 8, 0xDA1950);
        Assert.Equal(2, binary.ByteCount);
        Assert.Equal(9, soft.ByteCount);
        using var oneBit = new MemoryStream();
        binary.Write(oneBit);
        var bytes = oneBit.ToArray();
        Assert.Equal(new byte[] { 0x38, 0x80 }, bytes[20..]);
        var encoded = new MemoryStream(bytes);
        var reopened = CompactInkRaster.Read(encoded, encoded.Length, 9, 1);
        using var projection = reopened.Project();
        Assert.Equal(new[] { 0, 0, 255, 255, 255, 0, 0, 0, 255 },
            Px.Get(projection).Select(c => c >>> 24));
        Assert.Equal(0xDA1950, projection.GetPixel(2, 0).ToArgb() & 0xFFFFFF);
        using var color = soft.Project();
        Assert.Equal(Px.Get(bitmap).Select(c => c >>> 24), Px.Get(color).Select(c => c >>> 24));
        bytes[^1] |= 1;
        Assert.Throws<InvalidDataException>(() => CompactInkRaster.Read(new MemoryStream(bytes), bytes.Length, 9, 1));
    }

    [Fact]
    public void CompactSnapshotsHonorAlphaLockAndSurviveFlipAcrossInactiveLayer()
    {
        using var doc = new Document(6, 2, false);
        var layer = doc.Active;
        layer.Bmp.SetPixel(1, 1, SD.Color.FromArgb(80, 15, 5, 50));
        layer.Ink = CompactInkRaster.FromProjection(layer.Bmp, 8, 0x103060);
        layer.Settings = layer.Settings with { AlphaLock = true };
        doc.Touch();
        doc.Commit("Convert fixture", preserveLayerAlpha: false);
        Assert.Null(doc.Hist[doc.HI].Ls[0].Img);
        layer.Bmp.SetPixel(1, 1, SD.Color.Red);
        layer.Bmp.SetPixel(2, 1, SD.Color.Red);
        doc.Touch();
        doc.Commit("Locked change");
        Assert.Equal(80, layer.Ink.CoverageAt(7));
        Assert.Equal(0, layer.Ink.CoverageAt(8));
        Assert.Equal(0x103060, layer.Bmp.GetPixel(1, 1).ToArgb() & 0xFFFFFF);

        doc.AddLayer();
        doc.FlipImage(true);
        Assert.Equal(80, doc.Layers[0].Ink.CoverageAt(10));
        Assert.Equal(0, doc.Layers[0].Ink.CoverageAt(7));
        doc.Undo();
        Assert.Equal(80, doc.Layers[0].Ink.CoverageAt(7));
        doc.Redo();
        Assert.Equal(80, doc.Layers[0].Ink.CoverageAt(10));
    }

    [Fact]
    public void OraPreservesExactCoverageTintAndIndependentMaskAndFallsBackToNormalPng()
    {
        using var doc = new Document(4, 2, false);
        var layer = doc.Active;
        layer.Bmp.SetPixel(1, 0, SD.Color.FromArgb(240, 30, 20, 10));
        layer.Ink = CompactInkRaster.FromProjection(layer.Bmp, 8, 0x102030);
        layer.RasterMask = new byte[] { 0, 128, 255, 255, 0, 0, 128, 255 };
        doc.Touch();
        doc.Commit("Ink fixture", preserveLayerAlpha: false);
        using (var recovered = RecoveryStore.CopyCommitted(doc))
        {
            Assert.Same(layer.Ink, recovered.Active.Ink);
            Assert.NotSame(layer.Bmp, recovered.Active.Bmp);
            Assert.Equal(240, recovered.Active.Bmp.GetPixel(1, 0).A);
        }
        var path = Path.Combine(Path.GetTempPath(), "gmpdt-ink-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            Ora.Save(doc, path);
            using (var reopened = Ora.Load(path))
            {
                Assert.Equal(8, reopened.Active.Ink.Depth);
                Assert.Equal(8, reopened.Active.Ink.ByteCount);
                Assert.Equal(240, reopened.Active.Ink.CoverageAt(1));
                Assert.Equal(0x102030, reopened.Active.Ink.InkRgb);
                Assert.Equal(layer.RasterMask, reopened.Active.RasterMask);
                Assert.Equal(((240 * 128 + 127) / 255), reopened.Composite().GetPixel(1, 0).A);
            }
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string inkPath = "gmpdt/ink/layer0.ink";
                Assert.Equal(28, archive.GetEntry(inkPath)!.Length);
                archive.GetEntry(inkPath)!.Delete();
                using var corrupt = archive.CreateEntry(inkPath).Open();
                corrupt.Write(new byte[28]);
            }
            using var fallback = Ora.Load(path);
            Assert.Null(fallback.Active.Ink);
            Assert.Equal(240, fallback.Active.Bmp.GetPixel(1, 0).A);
            Assert.Equal(((240 * 128 + 127) / 255), fallback.Composite().GetPixel(1, 0).A);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void InkMenuCreatesEditableBinaryLayerAndChangesTintWithoutChangingCoverage()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            Click(window, "New 1-bit Ink Layer");
            Assert.Equal(1, doc.Active.Ink.Depth);
            Assert.Equal((doc.W * doc.H + 7) / 8, doc.Active.Ink.ByteCount);
            int initialRgb = doc.Active.Ink.InkRgb;
            int swatch = Array.FindIndex(window.PaletteSwatches.ToArray(), color => (color.Argb & 0xFFFFFF) != (uint)initialRgb);
            Assert.True(swatch >= 0);
            window.UsePaletteSwatch(swatch, secondaryColor: false);

            var tools = window.FindControl<ListBox>("ToolBox")!;
            tools.SelectedItem = tools.Items.OfType<ListBoxItem>()
                .Single(item => AutomationProperties.GetName(item) == "Pencil");
            view.Fit();
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
            var p = view.TranslatePoint(new Point(view.PanX + 100.5 * view.Zoom, view.PanY + 140.5 * view.Zoom), window);
            Assert.NotNull(p);
            window.MouseDown(p.Value, MouseButton.Left);
            window.MouseUp(p.Value, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(255, doc.Active.Ink.CoverageAt(140 * doc.W + 100));
            Assert.Equal(initialRgb, doc.Active.Bmp.GetPixel(100, 140).ToArgb() & 0xFFFFFF);

            var before = doc.Active.Ink;
            Click(window, "Set Ink Color from Foreground");
            Assert.Same(before.StorageIdentity, doc.Active.Ink.StorageIdentity);
            Assert.Equal(window.PrimaryArgb & 0xFFFFFF, (uint)(doc.Active.Bmp.GetPixel(100, 140).ToArgb() & 0xFFFFFF));
            doc.Undo();
            Assert.Same(before, doc.Active.Ink);

            Click(window, "Convert Ink to Regular Layer");
            Assert.Null(doc.Active.Ink);
            Assert.Equal(initialRgb, doc.Active.Bmp.GetPixel(100, 140).ToArgb() & 0xFFFFFF);
            doc.Undo();
            Assert.Equal(1, doc.Active.Ink.Depth);
        }
        finally
        {
            doc.MarkSaved();
            window.Close();
        }
    }

    [Fact]
    public void DarkLineExtractionTreatsOpaquePaperAsTransparentAndPremultipliesExistingAlpha()
    {
        using var bitmap = Px.Make(3, 1);
        Px.Set(bitmap, [SD.Color.White.ToArgb(), SD.Color.Black.ToArgb(), SD.Color.FromArgb(128, 128, 128, 128).ToArgb()]);
        var ink = CompactInkRaster.FromProjection(bitmap, 8, 0x123456, darkness: true);
        Assert.Equal(0, ink.CoverageAt(0));
        Assert.Equal(255, ink.CoverageAt(1));
        Assert.Equal(64, ink.CoverageAt(2));
    }

    private static int Pixel(int alpha) => (alpha << 24) | 0x112233;

    private static void Click(MainWindow window, string command)
    {
        var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Layers"));
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
        var action = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == command);
        Assert.True(action.IsEnabled);
        action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}
