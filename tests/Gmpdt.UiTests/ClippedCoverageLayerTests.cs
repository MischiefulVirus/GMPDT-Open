// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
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

public sealed class ClippedCoverageLayerTests
{
    [Fact]
    public void MaskAndStencilModulateOnlyTheirClippingGroupAndLeaveItsPixelsIntact()
    {
        using var doc = new Document(6, 2, false);
        doc.Active.Bmp.SetPixel(5, 0, SD.Color.Red); // Unrelated lower layer.
        doc.Touch();
        doc.AddLayer();
        var target = doc.Active;
        for (int x = 0; x < 5; x++) target.Bmp.SetPixel(x, 0, SD.Color.FromArgb(128, SD.Color.Blue));
        doc.Touch();
        doc.Commit("Target");
        var source = Px.Get(target.Bmp);

        var mask = AddCoverage(doc, ClippedCoverage.Mask, (0, SD.Color.Black), (1, SD.Color.White), (2, Gray(128)));
        Assert.Equal(new[] { 128, 0, 64, 128, 128, 255 }, ReadAlpha(doc));
        Assert.Equal(0, mask.Ink.CoverageAt(0));
        Assert.Equal(255, mask.Ink.CoverageAt(1));
        Assert.Equal(128, mask.Ink.CoverageAt(2));
        Assert.Null(doc.Hist[doc.HI].Ls[^1].Img);
        Assert.Equal(source, Px.Get(target.Bmp));
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Composite().GetPixel(5, 0).ToArgb());

        var stencil = AddCoverage(doc, ClippedCoverage.Stencil,
            (2, SD.Color.White), (3, Gray(128)), (4, SD.Color.FromArgb(128, SD.Color.White)), (5, SD.Color.White));
        Assert.Equal(new[] { 0, 0, 64, 64, 64, 255 }, ReadAlpha(doc));
        Assert.Equal(source, Px.Get(target.Bmp));

        stencil.Visible = false;
        doc.Commit("Hide stencil", pixels: false);
        Assert.Equal(new[] { 128, 0, 64, 128, 128, 255 }, ReadAlpha(doc));
        doc.Undo();
        Assert.Equal(new[] { 0, 0, 64, 64, 64, 255 }, ReadAlpha(doc));
        doc.Redo();
        Assert.Equal(new[] { 128, 0, 64, 128, 128, 255 }, ReadAlpha(doc));
    }

    [Fact]
    public void StencilOpacityMultipliesBasisRasterMaskAndClippedPaintKeepsTheResultingAlpha()
    {
        using var doc = new Document(2, 2, false);
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Blue);
        doc.Active.Bmp.SetPixel(1, 0, SD.Color.Blue);
        doc.Active.RasterMask = new byte[] { 128, 255, 255, 255 };
        doc.Touch();
        doc.Commit("Masked basis");
        var control = AddCoverage(doc, ClippedCoverage.Stencil, (0, SD.Color.White));
        control.Opacity = .5f;

        doc.AddLayer();
        doc.Active.Settings = doc.Active.Settings with { Clipped = true };
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Red);
        doc.Active.Bmp.SetPixel(1, 0, SD.Color.Red);
        doc.Touch();
        doc.Commit("Clipped highlights");

        Assert.Equal(new[] { 128, 127 }, ReadAlpha(doc));
        Assert.Equal(255, doc.Composite().GetPixel(0, 0).R);
        Assert.Equal(255, doc.Composite().GetPixel(1, 0).R);
        int history = doc.HI;
        doc.MergeDown(); // Pair would contain an editable group control.
        Assert.Equal(history, doc.HI);
        doc.Flatten();
        Assert.Single(doc.Layers);
        Assert.Equal(new[] { 128, 127 }, ReadAlpha(doc));
    }

    [Fact]
    public void OraRoundTripRestoresRoleAndSkipsCoveragePaintInOtherReaders()
    {
        using var doc = new Document(3, 2, false);
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Blue);
        doc.Active.Bmp.SetPixel(1, 0, SD.Color.Blue);
        doc.Touch();
        doc.Commit("Target");
        AddCoverage(doc, ClippedCoverage.Mask, (0, SD.Color.White));
        var disabled = AddCoverage(doc, ClippedCoverage.Stencil, (2, SD.Color.White));
        disabled.Visible = false;
        doc.Commit("Disable reveal", pixels: false);
        var key = Guid.NewGuid().ToString("N");
        string ora = Path.Combine(Path.GetTempPath(), "gmpdt-coverage-" + key + ".ora");
        string psd = Path.Combine(Path.GetTempPath(), "gmpdt-coverage-" + key + ".psd");
        try
        {
            Ora.Save(doc, ora);
            using (var archive = ZipFile.OpenRead(ora))
            {
                using var stack = archive.GetEntry("stack.xml")!.Open();
                var elements = XDocument.Load(stack).Descendants("layer").Take(2).ToArray();
                XNamespace gmpdt = "urn:paintclone:openraster";
                Assert.All(elements, el => Assert.Equal("hidden", (string)el.Attribute("visibility")));
                Assert.Null(elements[0].Attribute(gmpdt + "coverage-visible"));
                Assert.Equal("true", (string)elements[1].Attribute(gmpdt + "coverage-visible"));
            }
            using (var reopened = Ora.Load(ora))
            {
                Assert.Equal(ClippedCoverage.Mask, reopened.Layers[1].Settings.ClippedCoverage);
                Assert.Equal(ClippedCoverage.Stencil, reopened.Layers[2].Settings.ClippedCoverage);
                Assert.True(reopened.Layers[1].Visible);
                Assert.False(reopened.Layers[2].Visible);
                Assert.Equal(new[] { 0, 255, 0 }, ReadAlpha(reopened));
            }
            var error = Assert.Throws<NotSupportedException>(() => LayeredPsd.Save(doc, psd));
            Assert.Contains("mask or stencil", error.Message);
            Assert.False(File.Exists(psd));
            using (var archive = ZipFile.Open(ora, ZipArchiveMode.Update))
                archive.GetEntry("gmpdt/ink/layer1.ink")!.Delete();
            using var fallback = Ora.Load(ora);
            Assert.False(fallback.Layers[1].Visible);
            Assert.False(fallback.Layers[1].HasClippedCoverage);
            Assert.Equal(new[] { 255, 255, 0 }, ReadAlpha(fallback));
        }
        finally { File.Delete(ora); File.Delete(psd); }
    }

    [AvaloniaFact]
    public void MenuCreatesEditableStencilAndHeadlessPencilStrokeRevealsTheBackingLayer()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            var target = document.Active;
            var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
                AutomationProperties.GetName(item) == "New Clipped Stencil (8-bit)");
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(ClippedCoverage.Stencil, document.Active.Settings.ClippedCoverage);
            Assert.True(document.Active.Settings.Clipped);
            Assert.Equal(0, document.Composite().GetPixel(101, 101).A);

            int white = Array.FindIndex(window.PaletteSwatches.ToArray(), swatch => swatch.Argb == 0xFFFFFFFFu);
            Assert.True(white >= 0);
            window.UsePaletteSwatch(white, secondaryColor: false);
            var tools = window.FindControl<ListBox>("ToolBox")!;
            tools.SelectedItem = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Pencil");
            view.Fit();
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
            var point = view.TranslatePoint(new Point(view.PanX + 101.5 * view.Zoom, view.PanY + 101.5 * view.Zoom), window)!.Value;
            int history = document.HI;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(history + 1, document.HI);
            Assert.Equal(255, document.Active.Ink.CoverageAt(document.W * 101 + 101));
            Assert.Equal(target.Bmp.GetPixel(101, 101).ToArgb(), document.Composite().GetPixel(101, 101).ToArgb());
            Assert.Equal(0, document.Composite().GetPixel(100, 101).A);
            document.Undo();
            Assert.Equal(0, document.Composite().GetPixel(101, 101).A);
        }
        finally { document.MarkSaved(); window.Close(); }
    }

    private static Layer AddCoverage(Document doc, ClippedCoverage role, params (int X, SD.Color Color)[] samples)
    {
        doc.AddLayer(commit: false);
        var layer = doc.Active;
        layer.Settings = layer.Settings with { Clipped = true, ClippedCoverage = role };
        layer.Ink = CompactInkRaster.FromProjection(layer.Bmp, 8, 0xFFFFFF);
        foreach (var sample in samples) layer.Bmp.SetPixel(sample.X, 0, sample.Color);
        doc.Touch();
        doc.Commit(role.ToString(), pixels: false);
        return layer;
    }

    private static SD.Color Gray(int value) => SD.Color.FromArgb(value, value, value);
    private static int[] ReadAlpha(Document doc) => Enumerable.Range(0, doc.W)
        .Select(x => (int)doc.Composite().GetPixel(x, 0).A).ToArray();
}
