// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ArtworkGalleryParityTests
{
    [AvaloniaFact]
    public void Scan_matches_original_formats_sorting_and_folder_boundary()
    {
        using var folder = new ArtworkFixture();
        foreach (var name in new[] { "z.ORA", "A.TIFF", "middle.JpEg", "not-art.txt", "other.webp" })
            File.WriteAllText(Path.Combine(folder.Path, name), "Contents must not be decoded during enumeration.");
        var nested = Directory.CreateDirectory(Path.Combine(folder.Path, "nested"));
        File.WriteAllText(Path.Combine(nested.FullName, "nested.png"), "Do not search subfolders.");
        Directory.CreateDirectory(Path.Combine(folder.Path, "fake-image.png"));
        string[] expected = DocumentIo.CanOpen("A.TIFF")
            ? new[] { "A.TIFF", "middle.JpEg", "z.ORA" }
            : new[] { "middle.JpEg", "z.ORA" };
        Assert.Equal(expected, MainWindow.ScanArtworkGallery(folder.Path, CancellationToken.None));
    }

    [AvaloniaFact]
    public void Scan_respects_cancellation_before_touching_the_filesystem()
    {
        using var folder = new ArtworkFixture();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => MainWindow.ScanArtworkGallery(
            Path.Combine(folder.Path, "nonexistent"), cancel.Token));
    }

    [AvaloniaFact]
    public async Task Search_is_case_insensitive_and_cancel_leaves_the_current_document_untouched()
    {
        using var folder = new ArtworkFixture();
        folder.WriteImage("B-Day.PNG", 5, 6);
        folder.WriteImage("A-Night.png", 8, 9);
        var owner = new MainWindow();
        owner.Show();
        try
        {
            var view = owner.FindControl<DocumentView>("View");
            var original = view.Document;
            int history = original.HI;
            var gallery = owner.ShowArtworkGalleryAsync(folder.Path);
            var dialog = await WaitForDialog(owner);
            var list = Assert.Single(dialog.GetVisualDescendants().OfType<ListBox>());
            var search = Assert.Single(dialog.GetVisualDescendants().OfType<TextBox>());
            var open = FindButton(dialog, "Open selected");
            await WaitUntil(() => list.Items.Count == 2);
            Assert.Equal("A-Night.png", list.SelectedItem);

            search.Text = "dAy";
            await WaitUntil(() => list.Items.Count == 1);
            Assert.Equal("B-Day.PNG", list.SelectedItem);
            search.Text = "missing";
            await WaitUntil(() => list.Items.Count == 0);
            Assert.False(open.IsEnabled);
            FindButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await gallery;
            Assert.Same(original, view.Document);
            Assert.Equal(history, original.HI);
            Assert.False(original.Dirty);
        }
        finally { if (owner.IsVisible) owner.Close(); }
    }

    [AvaloniaFact]
    public async Task Gallery_opens_only_the_selected_image_as_a_new_document()
    {
        using var folder = new ArtworkFixture();
        folder.WriteImage("A-first.png", 5, 6);
        folder.WriteImage("B-selected.png", 8, 9);
        var owner = new MainWindow();
        owner.Show();
        try
        {
            var view = owner.FindControl<DocumentView>("View");
            var original = view.Document;
            var gallery = owner.ShowArtworkGalleryAsync(folder.Path);
            var dialog = await WaitForDialog(owner);
            var list = Assert.Single(dialog.GetVisualDescendants().OfType<ListBox>());
            await WaitUntil(() => list.Items.Count == 2);
            list.SelectedIndex = 1;
            FindButton(dialog, "Open selected").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await gallery;

            Assert.NotSame(original, view.Document);
            Assert.Equal((8, 9), (view.Document.W, view.Document.H));
            Assert.Equal("B-selected.png", Path.GetFileName(view.Document.FilePath));
            Assert.Equal(2, owner.FindControl<StackPanel>("DocumentTabs").Children.Count);
            Assert.False(original.Dirty);
            Assert.False(view.Document.Dirty);
        }
        finally { if (owner.IsVisible) owner.Close(); }
    }

    private static Button FindButton(Window dialog, string label) =>
        Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, label));

    private static async Task<Window> WaitForDialog(Window owner)
    {
        Window found = null;
        await WaitUntil(() => (found = owner.OwnedWindows.FirstOrDefault(window => window.Title == "Local Artwork Gallery")) != null);
        return found;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class ArtworkFixture : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-artwork-");
        public string Path => directory.FullName;

        public void WriteImage(string name, int width, int height)
        {
            using var bitmap = Px.Make(width, height);
            DocumentIo.Export(bitmap, System.IO.Path.Combine(Path, name));
        }

        public void Dispose() => directory.Delete(recursive: true);
    }
}
