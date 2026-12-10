// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AutomationWritePolicyTests
{
    [Theory]
    [InlineData(".ora")]
    [InlineData(".psd")]
    [InlineData(".png")]
    public void CreateOnlySavePreservesExistingDestinationAndUnsavedDocument(string extension)
    {
        using var scratch = new Scratch();
        string path = Path.Combine(scratch.Directory.FullName, "drawing" + extension);
        using var original = new Document(4, 4, white: true);
        DocumentIo.Save(original, path, overwrite: false);
        byte[] previous = File.ReadAllBytes(path);
        using var edited = new Document(4, 4, white: false);
        edited.Active.Bmp.SetPixel(1, 1, SD.Color.Blue);
        edited.Commit("Blue detail");
        string oldName = edited.Name;
        string oldPath = edited.FilePath;

        Assert.ThrowsAny<IOException>(() => DocumentIo.Save(edited, path, overwrite: false));
        Assert.Equal(previous, File.ReadAllBytes(path));
        Assert.Equal(oldName, edited.Name);
        Assert.Equal(oldPath, edited.FilePath);
        Assert.True(edited.Dirty);
        Assert.Equal(path, Assert.Single(System.IO.Directory.EnumerateFileSystemEntries(scratch.Directory.FullName)));

        DocumentIo.Save(edited, path, overwrite: true);
        Assert.False(edited.Dirty);
        using var reopened = DocumentIo.Open(path);
        Assert.Equal(SD.Color.Blue.ToArgb(), reopened.Active.Bmp.GetPixel(1, 1).ToArgb());
    }

    [Fact]
    public void CreateOnlyRasterExportPreservesExistingDestination()
    {
        using var scratch = new Scratch();
        string path = Path.Combine(scratch.Directory.FullName, "delivery.png");
        using var doc = new Document(4, 4, white: true);
        using var raster = doc.CopyExportComposite();
        DocumentIo.Export(doc, raster, path, overwrite: false);
        byte[] previous = File.ReadAllBytes(path);
        raster.SetPixel(1, 1, SD.Color.Green);
        Assert.ThrowsAny<IOException>(() => DocumentIo.Export(doc, raster, path, overwrite: false));
        Assert.Equal(previous, File.ReadAllBytes(path));
        DocumentIo.Export(doc, raster, path, overwrite: true);
        using var reopened = DocumentIo.Open(path);
        Assert.Equal(SD.Color.Green.ToArgb(), reopened.Active.Bmp.GetPixel(1, 1).ToArgb());
    }

    private sealed class Scratch : IDisposable
    {
        internal DirectoryInfo Directory { get; } = System.IO.Directory.CreateTempSubdirectory("gmpdt-write-contract-");
        public void Dispose() => Directory.Delete(recursive: true); // Exclusive test-owned scratch.
    }
}
