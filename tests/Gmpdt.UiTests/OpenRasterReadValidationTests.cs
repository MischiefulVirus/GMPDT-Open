// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class OpenRasterReadValidationTests
{
    [Fact]
    public void SavedOpenRasterRetainsLayerPixelsAndDimensions()
    {
        using var scratch = new Scratch();
        using var original = new Document(8, 6, white: false);
        original.Layers.Add(new Layer(8, 6, "Ink"));
        original.Cur = 1;
        original.Active.Bmp.SetPixel(2, 3, SD.Color.Blue);
        original.Commit("Ink");

        DocumentIo.Save(original, scratch.Path);

        using var reopened = DocumentIo.Open(scratch.Path);
        Assert.Equal((8, 6), (reopened.W, reopened.H));
        Assert.Equal(2, reopened.Layers.Count);
        Assert.Equal("Ink", reopened.Active.Name);
        Assert.Equal(SD.Color.Blue.ToArgb(), reopened.Active.Bmp.GetPixel(2, 3).ToArgb());
    }

    [Fact]
    public void MissingStackIsReportedAsInvalidOpenRaster()
    {
        using var scratch = new Scratch();
        using (ZipFile.Open(scratch.Path, ZipArchiveMode.Create)) { }

        var error = Assert.Throws<InvalidDataException>(() => DocumentIo.Open(scratch.Path));

        Assert.Contains("Missing OpenRaster stack metadata", error.Message);
    }

    [Theory]
    [InlineData("<image h=\"6\"><stack/></image>")]
    [InlineData("<image w=\"8\" h=\"0\"><stack/></image>")]
    public void MissingOrEmptyCanvasDimensionsAreRejectedBeforeOpeningLayers(string metadata)
    {
        using var scratch = new Scratch();
        using (var archive = ZipFile.Open(scratch.Path, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("stack.xml").Open(), Encoding.UTF8))
            writer.Write(metadata);

        var error = Assert.Throws<InvalidDataException>(() => DocumentIo.Open(scratch.Path));

        Assert.Contains("canvas dimensions", error.Message);
    }

    [Fact]
    public void StackParserEnforcesItsCharacterBudgetOnOrdinaryMetadata()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("<image w=\"8\" h=\"6\"><stack/></image>");
        using var admitted = new MemoryStream(bytes);
        Assert.Equal("image", Ora.ReadStackMetadata(admitted).Name.LocalName);

        using var overBudget = new MemoryStream(bytes);
        var error = Assert.Throws<InvalidDataException>(() => Ora.ReadStackMetadata(overBudget, maxCharacters: 16));

        Assert.Contains("invalid or too large", error.Message);
    }

    private sealed class Scratch : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-ora-read-tests-");
        internal string Path => System.IO.Path.Combine(directory.FullName, "document.ora");
        public void Dispose() => directory.Delete(recursive: true);
    }
}
