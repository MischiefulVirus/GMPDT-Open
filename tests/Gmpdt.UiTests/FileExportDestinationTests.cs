// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class FileExportDestinationTests
{
    [AvaloniaFact]
    public async Task ExportConfirmsTheActualPngNameAndHonorsCancelOrReplace()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-export-name-");
        var window = new MainWindow();
        window.Show();
        try
        {
            var doc = window.FindControl<DocumentView>("View")!.Document;
            string stem = Path.Combine(folder.FullName, "cover"), path = stem + ".png";
            byte[] old = "previous artwork"u8.ToArray();
            File.WriteAllBytes(path, old);
            foreach (var (chosen, accept) in new[] { (stem, false), (path, false), (stem, true) })
            {
                var export = window.ExportPickedImageAsync(doc, chosen, null);
                Dispatcher.UIThread.RunJobs();
                var prompt = Assert.Single(window.OwnedWindows);
                Assert.Equal("Replace existing export?", prompt.Title);
                Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("cover.png") == true);
                Assert.Equal(old, File.ReadAllBytes(path));
                var button = Assert.Single(prompt.GetVisualDescendants().OfType<Button>(),
                    b => Equals(b.Content, accept ? "OK" : "Cancel"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await export;
                Assert.Empty(window.OwnedWindows);
                if (!accept) Assert.Equal(old, File.ReadAllBytes(path));
            }
            Assert.False(File.Exists(stem));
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
}
