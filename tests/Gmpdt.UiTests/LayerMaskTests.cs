// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerMaskTests
{
    [AvaloniaFact]
    public void add_hide_reveal_undo_disable_and_remove_use_the_real_canvas()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            void ClickMenu(string name) => window.FindControl<MenuItem>(name)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var rect = view.ImageRect;
            var point = view.TranslatePoint(new Point(rect.X + 400.5 * view.Zoom, rect.Y + 300.5 * view.Zoom), window)!.Value;
            int position = 300 * doc.W + 400;
            ClickMenu("AddLayerMaskMenu");
            Assert.True(window.FindControl<MenuItem>("EditLayerMaskMenu")!.IsChecked);
            Assert.Equal((byte)255, doc.Active.RasterMask[position]);
            int before = doc.HI;
            window.MouseDown(point, MouseButton.Left);
            Assert.Equal((byte)0, doc.Active.RasterMask[position]);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(before, doc.HI);
            Assert.Equal((byte)255, doc.Active.RasterMask[position]);

            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before + 1, doc.HI);
            Assert.Equal("Paint Layer Mask", doc.Hist[doc.HI].Name);
            Assert.Equal((byte)0, doc.Active.RasterMask[position]);
            Assert.Equal(0, doc.Composite().GetPixel(400, 300).A);
            Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(400, 300).ToArgb());

            window.MouseDown(point, MouseButton.Right);
            window.MouseUp(point, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((byte)255, doc.Active.RasterMask[position]);
            doc.Undo();
            Assert.Equal((byte)0, doc.Active.RasterMask[position]);
            Assert.True(window.FindControl<MenuItem>("EditLayerMaskMenu")!.IsChecked);
            doc.Redo();
            Assert.Equal((byte)255, doc.Active.RasterMask[position]);
            doc.Undo();

            ClickMenu("EnableLayerMaskMenu");
            Assert.False(doc.Active.RasterMaskEnabled);
            Assert.Equal(255, doc.Composite().GetPixel(400, 300).A);
            ClickMenu("EnableLayerMaskMenu");
            Assert.True(doc.Active.RasterMaskEnabled);
            Assert.Equal(0, doc.Composite().GetPixel(400, 300).A);
            ClickMenu("RemoveLayerMaskMenu");
            Assert.Null(doc.Active.RasterMask);
            Assert.Equal(255, doc.Composite().GetPixel(400, 300).A);
            doc.Undo();
            Assert.Equal(0, doc.Composite().GetPixel(400, 300).A);
        }
        finally
        {
            doc.MarkSaved();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ora_retains_mask_source_and_uses_standard_fallback_for_other_readers(bool enabled)
    {
        using var doc = new Document(2, 1, true);
        doc.Active.RasterMask = new byte[] { 0, 127 };
        doc.Active.RasterMaskEnabled = enabled;
        doc.Commit("Fixture", pixels: false);
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-layer-mask-{Guid.NewGuid():N}.ora");
        try
        {
            Ora.Save(doc, path, includeTimelapse: false);
            using (var archive = ZipFile.OpenRead(path))
            {
                using var xml = archive.GetEntry("stack.xml")!.Open();
                XNamespace ns = "urn:paintclone:openraster";
                var layer = XDocument.Load(xml).Root!.Element("stack")!.Element("layer")!;
                using var imageStream = archive.GetEntry((string)layer.Attribute("src")!)!.Open();
                using var raw = new MemoryStream();
                imageStream.CopyTo(raw);
                raw.Position = 0;
                using var decoded = SD.Image.FromStream(raw);
                using var image = new SD.Bitmap(decoded);
                Assert.Equal(enabled ? 0 : 255, image.GetPixel(0, 0).A);
                Assert.Equal(enabled ? 127 : 255, image.GetPixel(1, 0).A);
                Assert.NotNull(layer.Attribute(ns + "mask"));
            }
            using var loaded = Ora.Load(path);
            Assert.Equal(doc.Active.RasterMask, loaded.Active.RasterMask);
            Assert.Equal(enabled, loaded.Active.RasterMaskEnabled);
            Assert.Equal(SD.Color.White.ToArgb(), loaded.Active.Bmp.GetPixel(0, 0).ToArgb());
            Assert.Equal(enabled ? 0 : 255, loaded.Composite().GetPixel(0, 0).A);
            if (enabled)
            {
                using (var damaged = ZipFile.Open(path, ZipArchiveMode.Update))
                    damaged.GetEntry("gmpdt/masks/layer0.bin")!.Delete();
                using var fallback = Ora.Load(path);
                Assert.Null(fallback.Active.RasterMask);
                Assert.Equal(0, fallback.Composite().GetPixel(0, 0).A);
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void mask_follows_canvas_and_image_geometry_and_history_without_touching_source_alpha()
    {
        using var doc = new Document(2, 3, true);
        doc.Active.RasterMask = new byte[] { 0, 255, 20, 30, 40, 50 };
        doc.Commit("Fixture", pixels: false);
        var initial = doc.Active.RasterMask;
        doc.FlipLayer(true);
        Assert.Equal(new byte[] { 255, 0, 30, 20, 50, 40 }, doc.Active.RasterMask);
        doc.Rotate(90);
        Assert.Equal(new byte[] { 50, 30, 255, 40, 20, 0 }, doc.Active.RasterMask);
        doc.CanvasSize(4, 2, 2, 0);
        Assert.Equal(new byte[] { 255, 50, 30, 255, 255, 40, 20, 0 }, doc.Active.RasterMask);
        doc.Undo(); doc.Undo(); doc.Undo();
        Assert.Same(initial, doc.Active.RasterMask);
        Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(0, 0).ToArgb());
    }

    [Fact]
    public void mesh_warp_moves_the_mask_with_the_raster_and_undo_restores_it()
    {
        using var doc = new Document(16, 16, true);
        var mask = new byte[16 * 16];
        Array.Fill(mask, (byte)255);
        for (int y = 2; y < 8; y++)
            for (int x = 2; x < 6; x++) mask[y * 16 + x] = 0;
        doc.Active.RasterMask = mask;
        doc.Commit("Fixture", pixels: false);
        using var warp = new WarpCanvasEdit(doc, perspective: false);
        warp.Move(-1, new SD.PointF(), new SD.PointF(4, 0));
        warp.Commit();
        doc.Commit(warp.Name);
        Assert.Equal((byte)0, doc.Active.RasterMask[3 * 16 + 7]);
        Assert.Equal((byte)255, doc.Active.RasterMask[3 * 16 + 3]);
        Assert.Equal(255, doc.Active.Bmp.GetPixel(7, 3).A);
        Assert.Equal(0, doc.Composite().GetPixel(7, 3).A);
        doc.Undo();
        Assert.Same(mask, doc.Active.RasterMask);
    }

    [Fact]
    public void mask_gates_clipped_layers_and_samples_a_preview_with_a_nonzero_origin()
    {
        using var doc = new Document(2, 1, true);
        doc.Active.RasterMask = new byte[] { 0, 255 };
        var basis = doc.Active;
        doc.AddLayer(false);
        using (var graphics = SD.Graphics.FromImage(doc.Active.Bmp)) graphics.Clear(SD.Color.Red);
        doc.Active.RasterMask = new byte[] { 255, 0 };
        doc.Active.Settings = doc.Active.Settings with { Clipped = true };
        doc.Commit("Fixture", pixels: false);
        Assert.Equal(0, doc.Composite().GetPixel(0, 0).A);
        Assert.Equal(SD.Color.White.ToArgb(), doc.Composite().GetPixel(1, 0).ToArgb());

        using var viewPixels = Px.Make(2, 1);
        var sample = basis.View(viewPixels, new SD.Rectangle(1, 0, 1, 1));
        Assert.Equal(new byte[] { 255, 255 }, sample.RasterMask);
    }
}
