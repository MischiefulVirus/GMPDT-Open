// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AtomicDocumentSaveTests
{
    [Theory]
    [InlineData(".ora")]
    [InlineData(".png")]
    public void SavingOverAnExistingFilePublishesACompleteReplacementAndMarksTheDocumentSaved(string extension)
    {
        using var scratch = new Scratch();
        string path = scratch.At("image" + extension);
        using var doc = new Document(8, 6, white: false);
        doc.Active.Bmp.SetPixel(3, 2, SD.Color.Red);
        doc.Commit("First version");
        DocumentIo.Save(doc, path);
        doc.Active.Bmp.SetPixel(3, 2, SD.Color.Green);
        doc.Commit("Second version");
        Assert.True(doc.Dirty);

        DocumentIo.Save(doc, path);

        Assert.False(doc.Dirty);
        Assert.Equal(path, doc.FilePath);
        Assert.Equal("image" + extension, doc.Name);
        using var reopened = DocumentIo.Open(path);
        Assert.Equal(SD.Color.Green.ToArgb(), reopened.Active.Bmp.GetPixel(3, 2).ToArgb());
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(scratch.Path)));
    }

    [Fact]
    public void OpenRasterEncoderFailurePreservesExistingBytesAndUnsavedState()
    {
        using var scratch = new Scratch();
        string first = scratch.At("source.ora");
        string destination = scratch.At("existing.ora");
        using var doc = new Document(8, 6, white: true);
        DocumentIo.Save(doc, first);
        using (var other = new Document(3, 2, white: false))
            DocumentIo.Save(other, destination);
        byte[] previous = File.ReadAllBytes(destination);

        doc.Active.Bmp.SetPixel(2, 2, SD.Color.Blue);
        doc.Commit("Unsaved work");
        // ORA writes the layer PNG first, then encodes its blend mode. This invalid metadata
        // triggers a reproducible failure after that first resource was written to the archive.
        doc.Active.Blend = (BlendMode)(-1);
        Assert.Throws<IndexOutOfRangeException>(() => DocumentIo.Save(doc, destination));

        Assert.Equal(previous, File.ReadAllBytes(destination));
        Assert.Equal(first, doc.FilePath);
        Assert.Equal("source.ora", doc.Name);
        Assert.True(doc.Dirty);
        Assert.Empty(Directory.EnumerateDirectories(scratch.Path));
    }

    [Fact]
    public void RasterEncoderFailureDoesNotTruncateTheExistingFile()
    {
        using var scratch = new Scratch();
        string path = scratch.At("image.png");
        using var raster = new SD.Bitmap(8, 6);
        raster.SetPixel(4, 2, SD.Color.Blue);
        DocumentIo.Export(raster, path);
        byte[] previous = File.ReadAllBytes(path);
        raster.Dispose(); // PNG's path-based encoder opens its output before reading the bitmap.

        Assert.NotNull(Record.Exception(() => DocumentIo.Export(raster, path)));
        Assert.Equal(previous, File.ReadAllBytes(path));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(scratch.Path)));
    }

    [Fact]
    public void ANewFileAppearingDuringAnEncodeIsNotOverwritten()
    {
        using var scratch = new Scratch();
        string path = scratch.At("new.png");
        Assert.ThrowsAny<IOException>(() => AtomicDocumentWrite.Write(path, temporary =>
        {
            File.WriteAllText(temporary, "new encode");
            File.WriteAllText(path, "somebody else's file");
        }));
        Assert.Equal("somebody else's file", File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(scratch.Path)));
    }

    [Fact]
    public void ReplacementGuardRunsAfterEncodingAndLeavesAnExternalEditUntouched()
    {
        using var scratch = new Scratch();
        string path = scratch.At("existing.gmp16");
        File.WriteAllText(path, "original");
        Assert.Throws<IOException>(() => AtomicDocumentWrite.Write(path, temporary =>
        {
            File.WriteAllText(temporary, "staged edit");
            File.WriteAllText(path, "external edit");
        }, verifyReplacement: () =>
        {
            Assert.Equal("external edit", File.ReadAllText(path));
            throw new IOException("Conflict");
        }));
        Assert.Equal("external edit", File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(scratch.Path)));
    }

    private sealed class Scratch : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-save-tests-");
        internal string Path => directory.FullName;
        internal string At(string file) => System.IO.Path.Combine(Path, file);
        public void Dispose() => directory.Delete(recursive: true); // This test owns its exclusive temporary folder.
    }
}
