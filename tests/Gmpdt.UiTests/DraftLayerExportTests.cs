// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class DraftLayerExportTests
{
    [Fact]
    public void DraftStaysVisibleInGmpdtButIsHiddenInOrasStandardStackAndMergedImage()
    {
        using var document = new Document(10, 10, true);
        document.AddLayer();
        document.Active.Bmp.SetPixel(2, 3, SD.Color.Magenta);
        document.Active.Settings = document.Active.Settings with { Draft = true };
        document.Touch();
        document.Commit("Sketch");
        document.MarkSaved();
        Assert.Equal(SD.Color.Magenta.ToArgb(), document.Composite().GetPixel(2, 3).ToArgb());
        using var output = document.CopyExportComposite();
        Assert.Equal(SD.Color.White.ToArgb(), output.GetPixel(2, 3).ToArgb());

        string path = Path.Combine(Path.GetTempPath(), "gmpdt-draft-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            Ora.Save(document, path, includeTimelapse: false);
            using (var zip = ZipFile.OpenRead(path))
            {
                using var stack = zip.GetEntry("stack.xml")!.Open();
                var xml = XDocument.Load(stack);
                Assert.Equal("hidden", (string)xml.Descendants("layer").First().Attribute("visibility"));
                using var merged = zip.GetEntry("mergedimage.png")!.Open();
                using var bytes = new MemoryStream();
                merged.CopyTo(bytes);
                bytes.Position = 0;
                using var source = SD.Image.FromStream(bytes);
                using var bitmap = new SD.Bitmap(source);
                Assert.Equal(SD.Color.White.ToArgb(), bitmap.GetPixel(2, 3).ToArgb());
            }
            using var reopened = Ora.Load(path);
            Assert.True(reopened.Active.Settings.Draft);
            Assert.True(reopened.Active.Visible);
            Assert.Equal(SD.Color.Magenta.ToArgb(), reopened.Composite().GetPixel(2, 3).ToArgb());
            Assert.False(document.Dirty);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void HiddenDraftBasisDoesNotRetargetItsClippingGroupOntoOtherArt()
    {
        using var doc = new Document(4, 4, true);
        doc.AddLayer();
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Magenta);
        doc.Active.Settings = doc.Active.Settings with { Draft = true };
        doc.Touch();
        doc.AddLayer();
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Red);
        doc.Active.Settings = doc.Active.Settings with { Clipped = true };
        doc.Touch();
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Composite().GetPixel(0, 0).ToArgb());
        using var flat = doc.CopyExportComposite();
        Assert.Equal(SD.Color.White.ToArgb(), flat.GetPixel(0, 0).ToArgb());
    }

    [Fact]
    public void DraftCannotAccidentallyMergeIntoArtAndDoesNotAppearInAnimation()
    {
        using var document = new Document(10, 10, true);
        document.AddLayer();
        document.Active.Bmp.SetPixel(2, 3, SD.Color.Magenta);
        document.Active.Settings = document.Active.Settings with { Draft = true };
        document.Touch();
        document.Commit("Sketch");
        document.MergeDown();
        Assert.Equal(2, document.Layers.Count);
        using var timeline = new AnimationTimeline();
        timeline.CaptureCel(document, 100);
        Assert.Equal(SD.Color.White.ToArgb(), timeline[0].Image.GetPixel(2, 3).ToArgb());
        using var staged = timeline.OpenCel(0);
        Assert.True(staged.Active.Settings.Draft);
        Assert.Equal(SD.Color.Magenta.ToArgb(), staged.Composite().GetPixel(2, 3).ToArgb());
        document.Flatten();
        Assert.Equal(SD.Color.White.ToArgb(), document.Composite().GetPixel(2, 3).ToArgb());
        document.Undo();
        Assert.True(document.Active.Settings.Draft);
    }
}
