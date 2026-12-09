// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class ReferenceImageTests
{
    [AvaloniaFact]
    public async Task Reference_opens_modeless_replaces_on_success_and_never_edits_the_document()
    {
        var owner = new MainWindow();
        owner.Show();
        var document = owner.FindControl<DocumentView>("View").Document;
        int history = document.HI;
        var folder = Directory.CreateTempSubdirectory("gmpdt-reference-");
        string firstPath = Path.Combine(folder.FullName, "first reference.png");
        string secondPath = Path.Combine(folder.FullName, "second reference.png");
        string invalidPath = Path.Combine(folder.FullName, "broken reference.png");
        try
        {
            WriteImage(firstPath, 12, 7);
            WriteImage(secondPath, 9, 13);
            File.WriteAllText(invalidPath, "not an image");

            await owner.ShowReferenceImageAsync(firstPath);
            var first = Assert.Single(owner.OwnedWindows);
            Assert.Equal("Reference • first reference.png", first.Title);
            Assert.True(first.IsVisible);
            Assert.True(first.Topmost);
            Assert.False(first.ShowInTaskbar);
            Assert.True(owner.IsEnabled);
            var firstPicture = Assert.IsType<Image>(first.Content);
            Assert.Equal(Stretch.Uniform, firstPicture.Stretch);
            Assert.Equal(new PixelSize(12, 7), Assert.IsType<Bitmap>(firstPicture.Source).PixelSize);

            await Assert.ThrowsAsync<InvalidDataException>(() => owner.ShowReferenceImageAsync(invalidPath));
            Assert.Same(first, Assert.Single(owner.OwnedWindows));
            Assert.NotNull(firstPicture.Source);

            await owner.ShowReferenceImageAsync(secondPath);
            var second = Assert.Single(owner.OwnedWindows);
            Assert.NotSame(first, second);
            Assert.False(first.IsVisible);
            Assert.Null(firstPicture.Source);
            Assert.Equal("Reference • second reference.png", second.Title);
            var secondPicture = Assert.IsType<Image>(second.Content);
            Assert.Equal(new PixelSize(9, 13), Assert.IsType<Bitmap>(secondPicture.Source).PixelSize);
            Assert.Same(document, owner.FindControl<DocumentView>("View").Document);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);

            owner.Close();
            Assert.False(second.IsVisible);
            Assert.Null(secondPicture.Source);
        }
        finally
        {
            if (owner.IsVisible) owner.Close();
            folder.Delete(recursive: true);
        }
    }

    private static void WriteImage(string path, int width, int height)
    {
        using var bitmap = Px.Make(width, height);
        DocumentIo.Export(bitmap, path);
    }
}
