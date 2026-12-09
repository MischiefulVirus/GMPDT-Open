// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class PortableCodecTests
{
    [AvaloniaFact]
    public void ReleaseCodecRoundTripsPngLayeredOraAndGifThenChecksTiffAvailability()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var image = new SD.Bitmap(512, 2);
            image.SetPixel(0, 0, SD.Color.Red);
            image.SetPixel(511, 1, SD.Color.Blue);

            foreach (string extension in new[] { ".png", ".gif" })
            {
                string path = Path.Combine(root, "still" + extension);
                DocumentIo.Export(image, path);
                using var read = DocumentIo.Open(path);
                Assert.Equal(512, read.W);
                Assert.Equal(2, read.H);
                Assert.Equal(SD.Color.Red.ToArgb(), read.Active.Bmp.GetPixel(0, 0).ToArgb());
                Assert.Equal(0, read.Active.Bmp.GetPixel(300, 0).A);
                Assert.Equal(SD.Color.Blue.ToArgb(), read.Active.Bmp.GetPixel(511, 1).ToArgb());
            }

            using var layered = new Document(5, 3);
            layered.Layers.Add(new Layer(new SD.Bitmap(5, 3), "Background"));
            layered.Layers.Add(new Layer(new SD.Bitmap(5, 3), "Artwork"));
            layered.Cur = 1;
            layered.Active.Bmp.SetPixel(4, 1, SD.Color.Blue);
            layered.Commit("Paint");
            string ora = Path.Combine(root, "layers.ora");
            DocumentIo.Save(layered, ora);
            using var reopened = DocumentIo.Open(ora);
            Assert.Equal(2, reopened.Layers.Count);
            Assert.Equal("Artwork", reopened.Layers[1].Name);
            Assert.Equal(SD.Color.Blue.ToArgb(), reopened.Layers[1].Bmp.GetPixel(4, 1).ToArgb());

            bool regularTiff = DocumentIo.CanSave(".tif");
            Assert.Equal(regularTiff, DocumentIo.CanOpen("image.tiff"));
            if (Environment.GetEnvironmentVariable("GMPDT_EXPECT_PORTABLE_CODECS") == "1")
                Assert.False(regularTiff);
            if (!regularTiff)
            {
                Assert.DoesNotContain("*.tif", DocumentIo.SavePatterns.Split(';'));
                Assert.DoesNotContain("*.tiff", DocumentIo.OpenPatterns.Split(';'));
                Assert.Throws<ArgumentException>(() => DocumentIo.Export(image, Path.Combine(root, "rgb.tif")));
            }
            // This separate Studio exporter uses no optional codec.
            string cmyk = Path.Combine(root, "cmyk.tif");
            MainWindow.CmykTiffWriter.Save(cmyk, image);
            Assert.Equal(new byte[] { (byte)'I', (byte)'I', 42, 0 }, File.ReadAllBytes(cmyk)[..4]);
        }
        finally { Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public void AnimatedGifWithTransparencyRetainsPixelsAndTimingAcrossMultipleCodeResets()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-animation-" + Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            using var first = new SD.Bitmap(341, 2);
            using var second = new SD.Bitmap(341, 2);
            first.SetPixel(0, 1, SD.Color.Red);
            second.SetPixel(340, 0, SD.Color.Lime);
            using var source = new AnimationTimeline();
            source.Add(first, 120);
            source.Add(second, 240);
            AnimationTimeline.ExportGif(path, source);

            using var imported = new AnimationTimeline();
            Assert.Equal(2, AnimationTimeline.ImportGif(path, imported));
            Assert.Equal(120, imported[0].Delay);
            Assert.Equal(240, imported[1].Delay);
            Assert.Equal(SD.Color.Red.ToArgb(), imported[0].Image.GetPixel(0, 1).ToArgb());
            Assert.Equal(SD.Color.Lime.ToArgb(), imported[1].Image.GetPixel(340, 0).ToArgb());
            Assert.Equal(0, imported[1].Image.GetPixel(0, 1).A);
        }
        finally { File.Delete(path); }
    }
}
