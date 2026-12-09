// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType ComicProjectFileType =
        new("GMPDT comic project") { Patterns = new[] { "*.gmpcomic" } };

    private IReadOnlyList<Document> comicProjectPages = Array.Empty<Document>();

    private async void OnSaveComicProject(object sender, RoutedEventArgs e)
    {
        if (windowClosed || comicDialogOpen || documents.Count == 0) return;
        comicDialogOpen = true;
        try
        {
            var pages = await OrganizeComicProjectAsync();
            if (pages == null || windowClosed) return;
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Comic Project",
                SuggestedFileName = "Comic project",
                DefaultExtension = "gmpcomic",
                FileTypeChoices = new[] { ComicProjectFileType },
            });
            if (file == null || windowClosed) return;
            string path = file.TryGetLocalPath() ?? throw new InvalidOperationException("Choose a local file.");
            if (!Path.GetExtension(path).Equals(".gmpcomic", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use the .gmpcomic extension.");

            // The save is a project snapshot. It does not change any tab's own Save target.
            if (pages.Any(page => !documents.Any(tab => ReferenceEquals(tab.Document, page))))
                throw new InvalidOperationException("One or more selected pages were closed. Choose the pages again.");
            EndInteractions();
            FinishCanvasDraft();
            ComicProject.Save(path, pages);
            comicProjectPages = pages;
            this.FindControl<TextBlock>("StatusLeft").Text = $"Saved {pages.Count} comic pages";
        }
        catch (Exception ex)
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not save comic project", ex.Message);
        }
        finally { comicDialogOpen = false; }
    }

    private async void OnOpenComicProject(object sender, RoutedEventArgs e)
    {
        if (windowClosed || comicDialogOpen) return;
        comicDialogOpen = true;
        IReadOnlyList<Document> pages = null;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Comic Project", AllowMultiple = false, FileTypeFilter = new[] { ComicProjectFileType },
            });
            if (files.Count == 0 || windowClosed) return;
            using var file = files[0];
            string path = file.TryGetLocalPath() ?? throw new InvalidOperationException("Choose a local file.");
            pages = await Task.Run(() => ComicProject.Load(path));
            if (windowClosed) return;
            foreach (var page in pages) AddDocument(page);
            comicProjectPages = pages;
            ActivateDocument(documents.First(tab => ReferenceEquals(tab.Document, comicProjectPages[0])));
            this.FindControl<TextBlock>("StatusLeft").Text = $"Opened {pages.Count} comic pages";
        }
        catch (Exception ex)
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not open comic project", ex.Message);
        }
        finally
        {
            if (pages != null)
                foreach (var page in pages)
                    if (!documents.Any(tab => ReferenceEquals(tab.Document, page))) page.Dispose();
            comicDialogOpen = false;
        }
    }

    internal async Task<IReadOnlyList<Document>> OrganizeComicProjectAsync()
    {
        var all = documents.Select(tab => tab.Document).ToArray();
        var ordered = comicProjectPages.Where(all.Contains).ToList();
        if (ordered.Count == 0) ordered.AddRange(all);
        var list = new ListBox { Height = 244, SelectionMode = Avalonia.Controls.SelectionMode.Single };
        var available = new ComboBox { MinWidth = 180 };
        AutomationProperties.SetName(list, "Comic page order");
        AutomationProperties.SetName(available, "Open tabs not in project");
        var add = new Button { Content = "Add Tab" };
        var up = new Button { Content = "Move Up" };
        var down = new Button { Content = "Move Down" };
        var remove = new Button { Content = "Remove" };
        var confirm = new Button { Content = "Save As…", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var unlisted = Array.Empty<Document>();
        var dialog = new Window
        {
            Title = "Organize comic project", Width = 440, CanResize = false, ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 9,
                Children =
                {
                    new TextBlock { Text = "Choose which open tabs to include and arrange them in reading order.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    list,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { up, down, remove } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { available, add } },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 6, Children = { confirm, cancel } },
                },
            },
        };

        void SyncButtons()
        {
            int index = list.SelectedIndex;
            up.IsEnabled = index > 0;
            down.IsEnabled = index >= 0 && index + 1 < ordered.Count;
            remove.IsEnabled = index >= 0;
            add.IsEnabled = available.SelectedIndex >= 0 && ordered.Count < ComicProject.MaximumPages;
            confirm.IsEnabled = ordered.Count is > 0 and <= ComicProject.MaximumPages;
        }

        void Refresh(int selected)
        {
            list.ItemsSource = ordered.Select((page, i) => $"{i + 1}. {page.Name}").ToArray();
            list.SelectedIndex = ordered.Count == 0 ? -1 : Math.Clamp(selected, 0, ordered.Count - 1);
            unlisted = all.Where(page => !ordered.Contains(page)).ToArray();
            available.ItemsSource = unlisted.Select(page => $"Tab {Array.IndexOf(all, page) + 1}: {page.Name}").ToArray();
            available.SelectedIndex = unlisted.Length == 0 ? -1 : 0;
            SyncButtons();
        }

        void Move(int delta)
        {
            int old = list.SelectedIndex, selected = old + delta;
            if (old < 0 || selected < 0 || selected >= ordered.Count) return;
            (ordered[old], ordered[selected]) = (ordered[selected], ordered[old]);
            Refresh(selected);
        }

        list.SelectionChanged += (_, _) => SyncButtons();
        available.SelectionChanged += (_, _) => SyncButtons();
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        remove.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (index < 0) return;
            ordered.RemoveAt(index);
            Refresh(index);
        };
        add.Click += (_, _) =>
        {
            if (available.SelectedIndex < 0 || ordered.Count >= ComicProject.MaximumPages) return;
            ordered.Add(unlisted[available.SelectedIndex]);
            Refresh(ordered.Count - 1);
        };
        bool accepted = false;
        confirm.Click += (_, _) => { accepted = confirm.IsEnabled; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        Refresh(0);
        await dialog.ShowDialog(this);
        return accepted ? ordered.ToArray() : null;
    }
}
