// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private const int MaxReferenceImages = 16;
    private const long MaxReferencePixels = 48_000_000;
    private ReferenceBoard referenceBoard;
    private bool openingReferenceImage;

    private async void OnOpenReferenceImage(object sender, RoutedEventArgs e) => await OpenReferenceImagesAsync();

    private async Task OpenReferenceImagesAsync(ReferenceBoard board = null)
    {
        if (openingReferenceImage || windowClosed) return;
        openingReferenceImage = true;
        try
        {
            Window owner = board?.Window ?? this;
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add Reference Images",
                AllowMultiple = true,
                FileTypeFilter = RasterImportTypes(),
            });
            var failures = new List<string>();
            try
            {
                for (int i = 0; i < Math.Min(MaxReferenceImages, files.Count); i++)
                {
                    if (windowClosed || (board != null && board != referenceBoard)) return;
                    string path = files[i].TryGetLocalPath();
                    if (string.IsNullOrEmpty(path))
                    {
                        failures.Add("Choose images stored on this computer.");
                        continue;
                    }
                    try
                    {
                        await AddReferenceImageAsync(path, board);
                        board ??= referenceBoard;
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
                        InvalidOperationException or ArgumentException or NotSupportedException)
                    {
                        failures.Add(Path.GetFileName(path) + ": " + error.Message);
                    }
                }
            }
            finally
            {
                foreach (var file in files) file.Dispose();
            }
            if (files.Count > MaxReferenceImages)
                failures.Add($"At most {MaxReferenceImages} references can be loaded at a time.");
            if (failures.Count > 0 && !windowClosed && (board == null || board == referenceBoard))
                await Dialogs.Info(referenceBoard?.Window ?? this, "Could not add some references", string.Join("\n", failures));
        }
        catch (Exception error)
        {
            if (!windowClosed && (board == null || board == referenceBoard))
                await Dialogs.Info(referenceBoard?.Window ?? this, "Could not open reference images", error.Message);
        }
        finally { openingReferenceImage = false; }
    }

    private static SD.Bitmap LoadReferenceBitmap(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 64 * 1024 * 1024)
                throw new InvalidDataException("That reference file exceeds the 64 MiB limit.");
            return DocumentIo.OpenLocalRaster(path);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("The selected file could not be decoded as an image.", error);
        }
    }

    internal Task ShowReferenceImageAsync(string path) => AddReferenceImageAsync(path, null);

    // A failed load leaves every already-open reference and its camera unchanged.
    private async Task AddReferenceImageAsync(string path, ReferenceBoard expectedBoard)
    {
        if (windowClosed) return;
        path = Path.GetFullPath(path);
        if (referenceBoard?.FocusExisting(path) == true) return;
        var before = referenceBoard;
        if (expectedBoard != null && expectedBoard != before) return;
        if (before?.Count >= MaxReferenceImages)
            throw new InvalidOperationException($"Remove a reference before adding more than {MaxReferenceImages}.");

        var source = await Task.Run(() => LoadReferenceBitmap(path));
        ReferenceEntry entry = null;
        try
        {
            if (windowClosed || (before != null && before != referenceBoard)) return;
            if (referenceBoard?.FocusExisting(path) == true) return;
            long pixels = (long)source.Width * source.Height;
            if (pixels > MaxReferencePixels - (referenceBoard?.PixelCount ?? 0))
                throw new InvalidDataException("The reference board exceeds its decoded image size limit. Remove a reference or choose a smaller image.");
            if (referenceBoard?.Count >= MaxReferenceImages)
                throw new InvalidOperationException($"Remove a reference before adding more than {MaxReferenceImages}.");

            entry = new ReferenceEntry(path, source, StudioImageViewport.MakePreview(source, 1600));
            source = null;
            if (referenceBoard != null)
            {
                referenceBoard.Add(entry);
                entry = null;
                return;
            }

            var next = new ReferenceBoard(this);
            next.Window.Closed += (_, _) =>
            {
                if (ReferenceEquals(referenceBoard, next)) referenceBoard = null;
                next.Dispose();
            };
            try
            {
                next.Add(entry);
                entry = null;
                referenceBoard = next;
                next.Window.Show(this);
            }
            catch
            {
                if (ReferenceEquals(referenceBoard, next)) referenceBoard = null;
                next.Dispose();
                throw;
            }
        }
        finally
        {
            source?.Dispose();
            entry?.Dispose();
        }
    }

    private sealed class ReferenceEntry(string path, SD.Bitmap source, Bitmap preview) : IDisposable
    {
        public string Path { get; } = path;
        public SD.Bitmap Source { get; } = source;
        public Bitmap Preview { get; } = preview;
        public StudioImageViewport.Camera Camera { get; set; } = StudioImageViewport.Camera.Default;

        public void Dispose()
        {
            Preview.Dispose();
            Source.Dispose();
        }
    }

    private sealed class ReferenceBoard : IDisposable
    {
        private readonly List<ReferenceEntry> entries = new();
        private readonly ComboBox picker = new() { Name = "ReferencePicker", MinWidth = 160, MaxWidth = 250 };
        private readonly Button remove;
        private readonly TextBlock sampled = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly StudioImageViewport viewport = new() { Name = "ReferenceViewport" };
        private ReferenceEntry selected;
        private bool disposed;

        public Window Window { get; }
        public int Count => entries.Count;
        public long PixelCount { get; private set; }

        public ReferenceBoard(MainWindow owner)
        {
            remove = ImageViewButton("Remove", RemoveSelected);
            var pick = new CheckBox { Content = "Pick color" };
            var topmost = new CheckBox { Content = "Always on top", IsChecked = true };
            pick.IsCheckedChanged += (_, _) => viewport.PixelClickEnabled = pick.IsChecked == true;
            picker.SelectionChanged += (_, _) => DisplaySelection();
            AutomationProperties.SetName(picker, "Reference image");
            AutomationProperties.SetName(viewport, "Reference image viewport");

            viewport.PixelClicked += (x, y) =>
            {
                if (selected == null) return;
                var color = selected.Source.GetPixel(x, y);
                owner.primary = color;
                owner.UpdateSwatches();
                sampled.Text = $"#{unchecked((uint)color.ToArgb()):X8}";
            };

            var images = new WrapPanel
            {
                ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(6, 6, 6, 0),
                Children = { picker, ImageViewButton("Add…", async () => await owner.OpenReferenceImagesAsync(this)), remove },
            };
            var actions = ImageViewToolbar(viewport);
            actions.Children.Add(pick);
            actions.Children.Add(topmost);
            actions.Children.Add(sampled);
            var panel = ImageViewPanel(viewport, images, actions);
            Window = new Window
            {
                Title = "Reference Board",
                Width = 560, Height = 500, MinWidth = 355, MinHeight = 235,
                ShowInTaskbar = false, Topmost = true, Content = panel,
            };
            topmost.IsCheckedChanged += (_, _) => Window.Topmost = topmost.IsChecked == true;
        }

        public bool FocusExisting(string path)
        {
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            int index = entries.FindIndex(entry => comparer.Equals(entry.Path, path));
            if (index < 0) return false;
            picker.SelectedIndex = index;
            Window.Activate();
            return true;
        }

        public void Add(ReferenceEntry entry)
        {
            entries.Add(entry);
            PixelCount += (long)entry.Source.Width * entry.Source.Height;
            var item = new ComboBoxItem { Content = Path.GetFileName(entry.Path), Tag = entry };
            ToolTip.SetTip(item, entry.Path);
            picker.Items.Add(item);
            picker.SelectedItem = item;
        }

        private void DisplaySelection()
        {
            if (selected != null) selected.Camera = viewport.ViewCamera;
            selected = (picker.SelectedItem as ComboBoxItem)?.Tag as ReferenceEntry;
            viewport.ShowImage(selected?.Preview, selected?.Source.Width ?? 0, selected?.Source.Height ?? 0);
            viewport.ViewCamera = selected?.Camera ?? StudioImageViewport.Camera.Default;
            remove.IsEnabled = selected != null;
            sampled.Text = null;
            Window.Title = selected == null ? "Reference Board" : "Reference Board • " + Path.GetFileName(selected.Path);
        }

        private void RemoveSelected()
        {
            var entry = selected;
            int i = picker.SelectedIndex;
            if (entry == null || i < 0) return;
            picker.SelectedIndex = -1;
            entries.RemoveAt(i);
            picker.Items.RemoveAt(i);
            PixelCount -= (long)entry.Source.Width * entry.Source.Height;
            entry.Dispose();
            if (entries.Count > 0) picker.SelectedIndex = Math.Min(i, entries.Count - 1);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            picker.SelectedIndex = -1;
            viewport.ShowImage(null, 0, 0);
            foreach (var entry in entries) entry.Dispose();
            entries.Clear();
            picker.Items.Clear();
            PixelCount = 0;
        }
    }
}
