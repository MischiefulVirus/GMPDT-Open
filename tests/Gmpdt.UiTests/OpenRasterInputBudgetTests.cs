// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Xml.Linq;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class OpenRasterInputBudgetTests
{
    private static readonly XNamespace Pc = "urn:paintclone:openraster";
    private static readonly Ora.ImportLimits Normal = Ora.ImportLimits.Default;

    private static byte[] Png(int w, int h, SD.Color color)
    {
        using var b = Px.Make(w, h);
        using (var g = SD.Graphics.FromImage(b)) g.Clear(color);
        using var encoded = new MemoryStream();
        b.Save(encoded, SD.Imaging.ImageFormat.Png);
        return encoded.ToArray();
    }

    // All samples are ordinary tiny PNG layers (and optional masks) in a normal ZIP.
    private static void WithArchive(int w, int h, XElement[] layers,
        IDictionary<string, byte[]> files, Action<string> test)
    {
        var path = Path.Combine(Path.GetTempPath(), "gmpdt-ora-policy-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                archive.Comment = "Ordinary OpenRaster test document.";
                var stack = new XElement("image", new XAttribute("w",w), new XAttribute("h",h),
                    new XElement("stack", layers));
                using (var xml = archive.CreateEntry("stack.xml").Open()) stack.Save(xml);
                foreach (var file in files)
                {
                    using var output = archive.CreateEntry(file.Key).Open();
                    output.Write(file.Value);
                }
            }
            test(path);
        }
        finally { File.Delete(path); }
    }

    private static XElement Layer(string name, string src) =>
        new("layer", new XAttribute("name", name), new XAttribute("src", src));

    private static void CheckRejectedBeforeDecode(string path, Ora.ImportLimits limits, string description)
    {
        int calls = 0;
        var error = Assert.Throws<InvalidDataException>(() =>
        {
            using var ignored = Ora.Load(path, limits, s => { calls++; return SD.Image.FromStream(s); });
        });
        Assert.Contains(description, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("layers")]
    [InlineData("expanded")]
    [InlineData("encoded")]
    [InlineData("total")]
    [InlineData("sources")]
    [InlineData("directory")]
    [InlineData("entries")]
    [InlineData("file")]
    [InlineData("side")]
    public void All_required_layers_are_admitted_before_any_pixel_decode(string setting)
    {
        var green = Png(2,2,SD.Color.Green);
        var blue = Png(4,2,SD.Color.Blue);
        WithArchive(2,2, [Layer("green","data/green.png"), Layer("blue","data/blue.png")],
            new Dictionary<string, byte[]> { ["data/green.png"] = green, ["data/blue.png"] = blue }, path =>
            {
                var (limits, reason) = setting switch
                {
                    "layers" => (Normal with { MaxLayers = 1 }, "layer stack"),
                    "expanded" => (Normal with { MaxExpandedPixels = 7 }, "layer stack"),
                    "encoded" => (Normal with { MaxPngBytes = Math.Min(green.Length, blue.Length)-1 }, "input size"),
                    "total" => (Normal with { MaxDecodedEntryBytes = green.Length + blue.Length - 1 }, "entry bytes"),
                    "sources" => (Normal with { MaxSourcePixels = 11 }, "source pixels"),
                    "directory" => (Normal with { MaxDirectoryBytes = 1 }, "central directory"),
                    "entries" => (Normal with { MaxEntries = 2 }, "archive entries"),
                    "file" => (Normal with { MaxFileBytes = new FileInfo(path).Length-1 }, "file"),
                    _ => (Normal with { MaxSide = 3 }, "source PNG dimensions"),
                };
                CheckRejectedBeforeDecode(path, limits, reason);
            });
    }

    [Fact]
    public void Repeated_normal_source_reference_is_charged_per_layer()
    {
        WithArchive(2,2, [Layer("first","data/a.png"), Layer("second","data/a.png")],
            new Dictionary<string, byte[]> { ["data/a.png"] = Png(2,2,SD.Color.Red) }, path =>
            {
                CheckRejectedBeforeDecode(path, Normal with { MaxSourcePixels = 7 }, "source pixels");
                using var doc = Ora.Load(path, Normal with { MaxSourcePixels = 8 }, SD.Image.FromStream);
                Assert.Equal(2, doc.Layers.Count);
            });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Optional_masks_and_originals_are_admitted_and_survive_round_trip(bool enabled)
    {
        var layer = Layer("mask","data/visible.png");
        layer.SetAttributeValue(Pc + "mask", "data/mask.bin");
        if (enabled) layer.SetAttributeValue(Pc + "unmasked-src","data/original.png");
        else layer.SetAttributeValue(Pc + "mask-disabled","true");
        var files = new Dictionary<string,byte[]> { ["data/visible.png"] = Png(2,2,SD.Color.Blue),
            ["data/mask.bin"] = [255, 128, 64, 0] };
        if (enabled) files["data/original.png"] = Png(2,2,SD.Color.Red);
        WithArchive(2,2,[layer], files, path =>
        {
            CheckRejectedBeforeDecode(path, Normal with { MaxLayerStorageBytes = 19 }, "layer storage");
            if (enabled) CheckRejectedBeforeDecode(path, Normal with { MaxSourcePixels = 7 }, "source pixels");
            using var doc = Ora.Load(path, Normal with { MaxLayerStorageBytes = 20, MaxSourcePixels = enabled ? 8 : 4 }, SD.Image.FromStream);
            Assert.Equal(enabled, doc.Active.RasterMaskEnabled);
            Assert.Equal(files["data/mask.bin"], doc.Active.RasterMask);
            Assert.Equal((enabled ? SD.Color.Red : SD.Color.Blue).ToArgb(), doc.Active.Bmp.GetPixel(0,0).ToArgb());
            Assert.Throws<InvalidDataException>(() => Ora.ValidateExportLayers(doc, Normal with { MaxLayerStorageBytes = 19 }));
            Ora.ValidateExportLayers(doc, Normal with { MaxLayerStorageBytes = 20 });
        });
    }

    [Fact]
    public void Public_open_preserves_partly_off_canvas_translucent_layer()
    {
        var layer = Layer("cropped","data/offset.png");
        layer.SetAttributeValue("x",-1); layer.SetAttributeValue("y",1);
        var ink = SD.Color.FromArgb(128,255,0,0);
        WithArchive(3,3,[layer],new Dictionary<string,byte[]> { ["data/offset.png"] = Png(3,1,ink) }, path =>
        {
            using var doc = DocumentIo.Open(path);
            Assert.Equal(3,doc.W);
            Assert.Equal("cropped", doc.Active.Name);
            Assert.Equal(ink.ToArgb(), doc.Active.Bmp.GetPixel(0,1).ToArgb());
            Assert.Equal(ink.ToArgb(), doc.Active.Bmp.GetPixel(1,1).ToArgb());
            Assert.Equal(0, doc.Active.Bmp.GetPixel(2,1).A);
            Assert.Equal(0, doc.Active.Bmp.GetPixel(0,0).A);
        });
    }

    [Fact]
    public void Standard_zip64_writer_with_an_archive_comment_opens()
    {
        // Python stdlib zipfile.ZipFile with ZIP64_LIMIT=1, using a real one-pixel RGBA PNG.
        // The low writer threshold requests a normal ZIP64 envelope without a large fixture.
        const string data =
            "UEsDBC0AAAAAAAAAIVDHmvCM//////////8IABQAbWltZXR5cGUBABAAEAAAAAAAAAAQAAAAAAAAAGltYWdlL29wZW5y" +
            "YXN0ZXJQSwMELQAAAAAAAAAhUFwM1tf//////////wkAFABzdGFjay54bWwBABAAVAAAAAAAAABUAAAAAAAAADxpbWFn" +
            "ZSB3PSIxIiBoPSIxIj48c3RhY2s+PGxheWVyIG5hbWU9ImdyZWVuIiBzcmM9ImRhdGEvZ3JlZW4ucG5nIi8+PC9zdGFj" +
            "az48L2ltYWdlPlBLAwQtAAAAAAAAACFQiLPal///////////DgAUAGRhdGEvZ3JlZW4ucG5nAQAQAEYAAAAAAAAARgAA" +
            "AAAAAACJUE5HDQoaCgAAAA1JSERSAAAAAQAAAAEIBgAAAB8VxIkAAAANSURBVHicY2D4z/AfAAQBAf9x60flAAAAAElF" +
            "TkSuQmCCUEsBAi0ALQAAAAAAAAAhUMea8Iz//////////wgAFAAAAAAAAAAAAIABAAAAAG1pbWV0eXBlAQAQABAAAAAA" +
            "AAAAEAAAAAAAAABQSwECLQAtAAAAAAAAACFQXAzW1///////////CQAcAAAAAAAAAAAAgAH/////c3RhY2sueG1sAQAY" +
            "AFQAAAAAAAAAVAAAAAAAAABKAAAAAAAAAFBLAQItAC0AAAAAAAAAIVCIs9qX//////////8OABwAAAAAAAAAAACAAf//" +
            "//9kYXRhL2dyZWVuLnBuZwEAGABGAAAAAAAAAEYAAAAAAAAA2QAAAAAAAABQSwYGLAAAAAAAAAAtAC0AAAAAAAAAAAAD" +
            "AAAAAAAAAAMAAAAAAAAA9QAAAAAAAABfAQAAAAAAAFBLBgcAAAAAVAIAAAAAAAABAAAAUEsFBgAAAAADAAMA9QAAAF8B" +
            "AAAwAE9wZW5SYXN0ZXIgYXJjaGl2ZSB3aXRoIGEgbm9ybWFsIFpJUDY0IGRpcmVjdG9yeQ==";
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-ora-zip64-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            File.WriteAllBytes(path, Convert.FromBase64String(data));
            using var doc = DocumentIo.Open(path);
            Assert.Equal("green", doc.Active.Name);
            Assert.Equal(SD.Color.Lime.ToArgb(), doc.Active.Bmp.GetPixel(0, 0).ToArgb());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Empty_supported_stack_keeps_blank_background_and_counts_it()
    {
        WithArchive(3,3,[],new Dictionary<string,byte[]>(),path =>
        {
            CheckRejectedBeforeDecode(path, Normal with { MaxLayerStorageBytes = 35 }, "layer storage");
            using var doc = DocumentIo.Open(path);
            Assert.Single(doc.Layers);
            Assert.Equal("Background", doc.Active.Name);
        });
    }
}
