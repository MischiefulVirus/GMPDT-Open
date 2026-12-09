// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private const string ArtworkGalleryTitle = "Local Artwork Gallery";
        private const int ArtworkGalleryLimit = 5000;

        // Use the original Gallery formats plus layered PSD; keep this narrower than File > Open.
        private static readonly HashSet<string> ArtworkGalleryExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".ora", ".psd", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff",
        };

        private bool artworkFolderPickerOpen;

        private async void OnBrowseArtwork(object sender, RoutedEventArgs e)
        {
            if (artworkFolderPickerOpen || windowClosed) return;
            artworkFolderPickerOpen = true;
            try
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = ArtworkGalleryTitle,
                    AllowMultiple = false,
                });
                if (folders.Count == 0) return;
                using var folder = folders[0];
                if (windowClosed) return;
                var directory = folder.TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(directory))
                    throw new IOException("Choose an artwork folder stored on this computer.");
                await ShowArtworkGalleryAsync(directory);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, ArtworkGalleryTitle, error.Message);
            }
            finally { artworkFolderPickerOpen = false; }
        }

        internal static string[] ScanArtworkGallery(string directory, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            // Retain only the first 5,000 alphabetically, even when filesystem enumeration
            // is unordered. Bound memory without changing which entries the gallery offers.
            var sorted = new SortedSet<string>(Comparer<string>.Create((left, right) =>
            {
                int compare = StringComparer.OrdinalIgnoreCase.Compare(left, right);
                return compare != 0 ? compare : StringComparer.Ordinal.Compare(left, right);
            }));
            foreach (var path in Directory.EnumerateFiles(directory, "*", options))
            {
                cancellation.ThrowIfCancellationRequested();
                if (!ArtworkGalleryExtensions.Contains(Path.GetExtension(path)) || !DocumentIo.CanOpen(path)) continue;
                sorted.Add(Path.GetFileName(path));
                if (sorted.Count > ArtworkGalleryLimit) sorted.Remove(sorted.Max);
            }
            cancellation.ThrowIfCancellationRequested();
            return sorted.ToArray();
        }

        internal async Task ShowArtworkGalleryAsync(string directory)
        {
            if (windowClosed) return;
            directory = Path.GetFullPath(directory);
            var dialog = new Window
            {
                Title = ArtworkGalleryTitle,
                Width = 590,
                Height = 500,
                MinWidth = 320,
                MinHeight = 240,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
            var search = new TextBox { Watermark = "Search this folder" };
            var list = new ListBox();
            var status = new TextBlock { Text = "Scanning this folder…", TextWrapping = TextWrapping.Wrap };
            var open = new Button
            {
                Content = "Open selected",
                IsEnabled = false,
                IsDefault = true,
                MinWidth = 96,
            };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 76 };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { open, cancel },
            };
            AutomationProperties.SetName(search, "Search this folder");
            AutomationProperties.SetName(list, "Matching files");
            var layout = new Grid
            {
                Margin = new Thickness(12),
                RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"),
                RowSpacing = 8,
                Children = { search, list, status, buttons },
            };
            Grid.SetRow(list, 1);
            Grid.SetRow(status, 2);
            Grid.SetRow(buttons, 3);
            dialog.Content = layout;

            string[] files = null;
            void Filter()
            {
                if (files == null) return;
                string query = search.Text ?? string.Empty;
                var matches = files.Where(file => file.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
                list.ItemsSource = matches;
                list.SelectedIndex = matches.Length == 0 ? -1 : 0;
                open.IsEnabled = matches.Length > 0;
                status.Text = files.Length == 0 ? "No supported artwork in this folder."
                    : matches.Length == 0 ? "No matching files." : null;
                status.IsVisible = status.Text != null;
            }

            void Pick()
            {
                if (list.SelectedItem is string name) dialog.Close(name);
            }

            search.TextChanged += (_, _) => Filter();
            list.SelectionChanged += (_, _) => open.IsEnabled = list.SelectedIndex >= 0;
            // Only activate a double-click on a row, not on the scrollbar or empty list space.
            list.DoubleTapped += (_, e) =>
            {
                for (var item = e.Source as Visual; item != null && item != list; item = item.GetVisualParent())
                {
                    if (item is not ListBoxItem) continue;
                    Pick();
                    e.Handled = true;
                    break;
                }
            };
            open.Click += (_, _) => Pick();
            cancel.Click += (_, _) => dialog.Close();
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                dialog.Close();
                e.Handled = true;
            };

            using var scanning = new CancellationTokenSource();
            var token = scanning.Token;
            dialog.Closed += (_, _) => scanning.Cancel();
            dialog.Opened += async (_, _) =>
            {
                search.Focus();
                try
                {
                    files = await Task.Run(() => ScanArtworkGallery(directory, token), token);
                    if (!token.IsCancellationRequested) Filter();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception error)
                {
                    if (!token.IsCancellationRequested)
                        status.Text = $"Could not scan this folder: {error.Message}";
                }
            };

            string selection = await dialog.ShowDialog<string>(this);
            if (windowClosed || selection == null) return;

            try
            {
                string path = Path.Combine(directory, selection);
                // An entry may have disappeared or changed while the window was open.
                await Task.Run(() =>
                {
                    if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                        throw new IOException("The selected artwork is no longer a file in this folder.");
                });
                if (windowClosed || await TryOpenPrecisionPathAsync(path)) return;
                var document = await Task.Run(() => DocumentIo.Open(path));
                if (windowClosed)
                {
                    document.Dispose();
                    return;
                }
                try { FinishCanvasDraft(); }
                catch { document.Dispose(); throw; }
                AddDocument(document);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Open Failed", error.Message);
            }
        }
    }
}
