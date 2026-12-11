// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class FileSaveDestinationTests
{
    [AvaloniaFact]
    public async Task SaveAsConfirmsTheFinalOraNameAndHonorsCancelOrReplace()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-save-name-");
        var window = new MainWindow();
        window.Show();
        try
        {
            var doc = window.FindControl<DocumentView>("View")!.Document;
            string stem = Path.Combine(folder.FullName, "cover"), path = stem + ".ora";
            byte[] old = "previous artwork"u8.ToArray();
            File.WriteAllBytes(path, old);
            foreach (var (chosen, accept) in new[] { (stem, false), (path, false), (stem, true) })
            {
                var save = window.SavePickedDocumentAsync(doc, chosen);
                Dispatcher.UIThread.RunJobs();
                var prompt = Assert.Single(window.OwnedWindows);
                Assert.Equal("Replace existing image?", prompt.Title);
                Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("cover.ora") == true);
                Assert.Equal(old, File.ReadAllBytes(path));
                var button = Assert.Single(prompt.GetVisualDescendants().OfType<Button>(),
                    b => Equals(b.Content, accept ? "OK" : "Cancel"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(accept, await save);
                Assert.Empty(window.OwnedWindows);
                if (!accept)
                {
                    Assert.Equal(old, File.ReadAllBytes(path));
                    Assert.True(string.IsNullOrEmpty(doc.FilePath));
                }
            }
            Assert.False(File.Exists(stem));
            Assert.Equal(path, doc.FilePath);
            using var saved = DocumentIo.Open(path);
            Assert.Equal((doc.W, doc.H), (saved.W, saved.H));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task SaveAsCreatesANewProjectWithoutAReplacePrompt()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-new-save-");
        var window = new MainWindow();
        window.Show();
        try
        {
            var doc = window.FindControl<DocumentView>("View")!.Document;
            string stem = Path.Combine(folder.FullName, "fresh");
            Assert.True(await window.SavePickedDocumentAsync(doc, stem));
            Assert.Empty(window.OwnedWindows);
            Assert.Equal(stem + ".ora", doc.FilePath);
            Assert.Equal(doc.FilePath, Assert.Single(Directory.GetFiles(folder.FullName)));
        }
        finally
        {
            window.Close();
            folder.Delete(recursive: true);
        }
    }
}
