// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        internal const string FileDropNewLayer = "New layer";
        internal const string FileDropActiveLayer = "Active layer";
        internal const string FileDropNewImageTab = "New image tab";

        // Kept for the status text and for callers that referenced the old single destination.
        internal const string FileDropDestinationLabel = FileDropNewImageTab;

        private const long MaxUriListBytes = 1024 * 1024;

        // Desktop file managers advertise local files through the typed File format, the freedesktop
        // text/uri-list MIME type, or the GNOME copy/cut variant. Some backends expose the same MIME
        // type as text while others expose it as bytes, so both shape are registered for each name.
        private static readonly DataFormat<string> UriListText = DataFormat.CreateStringPlatformFormat("text/uri-list");
        private static readonly DataFormat<byte[]> UriListBytes = DataFormat.CreateBytesPlatformFormat("text/uri-list");
        private static readonly DataFormat<string> GnomeCopiedFilesText =
            DataFormat.CreateStringPlatformFormat("x-special/gnome-copied-files");
        private static readonly DataFormat<byte[]> GnomeCopiedFilesBytes =
            DataFormat.CreateBytesPlatformFormat("x-special/gnome-copied-files");

        private bool fileDropEnabled;

        /// <summary>Test seam: replaces the per-file destination window. Null keeps the real dialog.</summary>
        internal Func<string, Task<string>> DropDestinationOverride { get; set; }

        /// <summary>
        /// Installs local file drag/drop on the window and canvas. Called once from the desktop
        /// lifetime hook in <see cref="App"/> before the window is shown.
        /// </summary>
        internal void EnableLocalFileDrop()
        {
            if (fileDropEnabled) return;
            fileDropEnabled = true;

            // Match the WinForms window, which set AllowDrop on both the form and the canvas.
            // Plugin folders are deliberately not an intake lane in this image patch; the WinForms
            // DropPluginFolder path has no Linux-port equivalent.
            DragDrop.SetAllowDrop(this, true);
            DragDrop.SetAllowDrop(view, true);
            AddHandler(DragDrop.DragEnterEvent, OnFileDragOver);
            AddHandler(DragDrop.DragOverEvent, OnFileDragOver);
            AddHandler(DragDrop.DragLeaveEvent, OnFileDragLeave);
            AddHandler(DragDrop.DropEvent, OnFileDrop);
        }

        private static bool HasImagePayload(IDataTransfer data)
        {
            if (data == null) return false;
            // Metadata only: no payload is requested until the drop completes.
            return data.Contains(DataFormat.File) || data.Contains(DataFormat.Bitmap)
                || data.Contains(UriListText) || data.Contains(UriListBytes)
                || data.Contains(GnomeCopiedFilesText) || data.Contains(GnomeCopiedFilesBytes);
        }

        private void OnFileDragOver(object sender, DragEventArgs e)
        {
            // Negotiate formats and the copy action only. Reading the payload while the source
            // still owns the drag can stall the live session, so it happens exclusively in drop.
            bool accepted = HasImagePayload(e.DataTransfer);
            e.DragEffects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            if (accepted && doc != null)
                ShowDropStatus("Drop to choose a destination for the image.");
            else if (accepted)
                ShowDropStatus("Drop to open the image in a new tab.");
            else
                UpdateStatus();
            e.Handled = true;
        }

        private void OnFileDragLeave(object sender, DragEventArgs e)
        {
            UpdateStatus();
            e.Handled = true;
        }

        private async void OnFileDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;

            // Capture every readable value while the drop offer is still valid, before the first
            // await. The local copy of paths and pixels is then independent of the source process.
            DropCapture capture;
            try
            {
                capture = CaptureDrop(e.DataTransfer, DropPointerPosition(e));
            }
            catch (Exception error)
            {
                Trace.WriteLine($"Dropped data could not be read: {error}");
                e.DragEffects = DragDropEffects.None;
                ShowDropStatus("The dropped data could not be read.");
                return;
            }

            // The action advertised at release is not reliable across Linux toolkits: a source may
            // report Move (or None) even though the same data was offered as Copy during hover.
            // We copy the payload into our own objects above and never return Move, so the source
            // is never asked to delete the file.
            e.DragEffects = capture.HasUsableData ? DragDropEffects.Copy : DragDropEffects.None;

            try
            {
                // Let the platform send its drag-finished response before showing a modal
                // destination picker. The captured files/bitmap are no longer platform-owned.
                await Task.Yield();
                if (windowClosed) return;

                if (capture.Paths.Length > 0)
                {
                    await RouteDroppedFilesAsync(capture.Paths, capture.Position);
                    return;
                }

                if (capture.Bitmap != null)
                {
                    var bitmap = capture.Bitmap;
                    capture.Bitmap = null;
                    AddDocument(new Document(bitmap, "Dropped Image"));
                    ShowDropStatus("Dropped image opened in a new tab.");
                    return;
                }

                if (!string.IsNullOrEmpty(capture.Failure))
                    ShowDropStatus(capture.Failure);
                else
                    ShowDropStatus("This drop does not contain a supported local image.");
            }
            finally
            {
                capture.Dispose();
            }
        }

        private SD.PointF DropPointerPosition(DragEventArgs e)
        {
            try
            {
                var image = view.ToImage(e.GetPosition(view));
                return image.HasValue ? new SD.PointF(image.Value.X, image.Value.Y) : SD.PointF.Empty;
            }
            catch (Exception)
            {
                return SD.PointF.Empty;
            }
        }

        /// <summary>
        /// Synchronously copies the offered files and pixels out of the drag transfer. Nothing here
        /// awaits, so the data stays valid even if the platform tears the drop down immediately.
        /// </summary>
        private DropCapture CaptureDrop(IDataTransfer data, SD.PointF position)
        {
            var capture = new DropCapture { Position = position };
            if (data == null) return capture;

            var paths = new List<string>();
            bool sawFileData = false;

            if (data.Contains(DataFormat.File))
            {
                sawFileData = true;
                try
                {
                    var files = data.TryGetFiles();
                    if (files != null)
                    {
                        foreach (var file in files)
                        {
                            string path = LocalPathFromStorageItem(file);
                            if (!string.IsNullOrEmpty(path)) paths.Add(path);
                        }
                    }
                }
                catch (Exception error)
                {
                    capture.Failure = "Could not read the dropped file list.";
                    Trace.WriteLine($"Dropped file list could not be read: {error}");
                }
            }

            string uriList = TryReadText(data, UriListText, UriListBytes)
                ?? TryReadText(data, GnomeCopiedFilesText, GnomeCopiedFilesBytes);
            if (uriList != null)
            {
                sawFileData = true;
                string[] uriPaths = ParseDropUriList(uriList, out string uriError);
                paths.AddRange(uriPaths);
                if (uriPaths.Length == 0 && !string.IsNullOrEmpty(uriError))
                    capture.Failure ??= uriError;
            }

            capture.Paths = FilterDroppedLocalFiles(paths);
            if (capture.Paths.Length == 0 && sawFileData)
                capture.Failure ??= "The dropped location is not a supported local image file.";

            if (data.Contains(DataFormat.Bitmap))
            {
                try
                {
                    var bitmap = data.TryGetBitmap();
                    if (bitmap != null)
                    {
                        using var encoded = new MemoryStream();
                        bitmap.Save(encoded, PngBitmapEncoderOptions.Default);
                        encoded.Position = 0;
                        capture.Bitmap = new SD.Bitmap(encoded);
                    }
                }
                catch (Exception error)
                {
                    capture.Failure = "The dropped image could not be decoded.";
                    Trace.WriteLine($"Dropped bitmap could not be decoded: {error}");
                }
            }

            return capture;
        }

        private static string LocalPathFromStorageItem(IStorageItem item)
        {
            if (item == null) return null;
            try
            {
                var uri = item.Path;
                if (uri != null)
                {
                    // Remote downloads and web locations are never opened.
                    if (!uri.IsFile) return null;
                    if (uri.Host.Length != 0 && !uri.IsLoopback) return null;
                }
                return uri == null ? item.TryGetLocalPath() : LocalFileUriPath(uri);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string TryReadText(IDataTransfer data, DataFormat<string> stringFormat, DataFormat<byte[]> bytesFormat)
        {
            if (data.Contains(stringFormat))
            {
                try
                {
                    object raw = data.TryGetValue(stringFormat);
                    if (raw is string value && value.Length > 0) return value;
                }
                catch (Exception) { }
            }
            if (data.Contains(bytesFormat))
            {
                try
                {
                    object raw = data.TryGetValue(bytesFormat);
                    if (raw is byte[] bytes && bytes.Length > 0 && bytes.Length <= MaxUriListBytes)
                        return Encoding.UTF8.GetString(bytes);
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>
        /// Extracts the local filesystem paths from Avalonia's file-drop data. Items without a
        /// local path (remote downloads, virtual storage items, URLs) are skipped.
        /// </summary>
        internal static string[] GetLocalDropPaths(IDataTransfer data)
        {
            if (data == null) return Array.Empty<string>();

            var paths = new List<string>();
            try
            {
                var files = data.TryGetFiles();
                if (files != null)
                {
                    foreach (var file in files)
                    {
                        string path = LocalPathFromStorageItem(file);
                        if (!string.IsNullOrEmpty(path)) paths.Add(path);
                    }
                }
            }
            catch (Exception)
            {
                // A provider may expose only a URI list; fall through to that representation.
            }

            string uriList = TryReadText(data, UriListText, UriListBytes)
                ?? TryReadText(data, GnomeCopiedFilesText, GnomeCopiedFilesBytes);
            if (uriList != null) paths.AddRange(ParseDropUriList(uriList, out _));

            return paths.ToArray();
        }

        /// <summary>
        /// Parses a freedesktop URI list. Only local file URIs are accepted; network schemes and
        /// file URIs with a non-loopback host are rejected. The GNOME copy/cut operation line is
        /// ignored. Decode failures are surfaced through <paramref name="error"/> instead of being
        /// silently treated as an empty drop.
        /// </summary>
        internal static string[] ParseDropUriList(string text) => ParseDropUriList(text, out _);

        internal static string[] ParseDropUriList(string text, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();

            var paths = new List<string>();
            bool sawRemote = false;
            bool sawMalformed = false;

            foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (IsUriListOperation(line)) continue;
                bool malformedEscape = false;
                for (int index = line.IndexOf('%'); index >= 0; index = line.IndexOf('%', index + 1))
                {
                    if (index + 2 < line.Length && Uri.IsHexDigit(line[index + 1]) && Uri.IsHexDigit(line[index + 2]))
                        continue;
                    malformedEscape = true;
                    break;
                }
                if (malformedEscape) { sawMalformed = true; continue; }

                Uri uri;
                try
                {
                    if (!Uri.TryCreate(line, UriKind.Absolute, out uri) || uri == null)
                    {
                        sawMalformed = true;
                        continue;
                    }
                }
                catch (UriFormatException)
                {
                    sawMalformed = true;
                    continue;
                }

                if (!uri.IsFile)
                {
                    sawRemote = true;
                    continue;
                }
                if (uri.Host.Length != 0 && !uri.IsLoopback)
                {
                    sawRemote = true;
                    continue;
                }

                try
                {
                    string path = LocalFileUriPath(uri);
                    if (!string.IsNullOrEmpty(path)) paths.Add(path);
                }
                catch (Exception)
                {
                    sawMalformed = true;
                }
            }

            if (paths.Count == 0)
            {
                if (sawRemote) error = "Only local files can be dropped here.";
                else if (sawMalformed) error = "The dropped file location could not be read.";
            }
            return paths.ToArray();
        }

        // System.Uri treats file://localhost/path as UNC on Linux too. Normalize only local
        // loopback addresses to the no-host form before extracting the filesystem path.
        internal static string LocalFileUriPath(Uri uri) =>
            uri.Host.Length == 0 ? uri.LocalPath : new UriBuilder(uri) { Host = "", Port = -1 }.Uri.LocalPath;

        private static bool IsUriListOperation(string line) =>
            line.Equals("copy", StringComparison.OrdinalIgnoreCase)
            || line.Equals("cut", StringComparison.OrdinalIgnoreCase)
            || line.Equals("move", StringComparison.OrdinalIgnoreCase)
            || line.Equals("link", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Keeps only supported local image/OpenRaster files. Folders, missing files, plugin
        /// directories, URL-like strings and unsupported extensions are all rejected here, so
        /// the drop lane cannot reach any other file intake path.
        /// </summary>
        internal static string[] FilterDroppedLocalFiles(IEnumerable<string> paths)
        {
            if (paths == null) return Array.Empty<string>();

            var accepted = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string candidate in paths)
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                // Storage items normally resolve to local paths, but reject URL-shaped input
                // defensively so a remote download or web location can never be opened.
                if (candidate.Contains("://", StringComparison.Ordinal)) continue;

                string path;
                try
                {
                    path = Path.GetFullPath(candidate);
                }
                catch (Exception)
                {
                    continue;
                }

                if (Directory.Exists(path)) continue;
                if (!File.Exists(path)) continue;
                if (!DocumentIo.CanOpen(path)) continue;
                if (seen.Add(path)) accepted.Add(path);
            }
            return accepted.ToArray();
        }

        /// <summary>The WinForms default: OpenRaster keeps its layers in a new tab; everything else becomes a layer.</summary>
        internal static string DefaultDropDestination(string path) =>
            path != null && path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase)
                ? FileDropNewImageTab
                : FileDropNewLayer;

        private async Task RouteDroppedFilesAsync(string[] paths, SD.PointF position)
        {
            if (paths == null || paths.Length == 0 || windowClosed) return;

            // With no active document the WinForms handler opened every file directly, and that
            // path also preserves layered OpenRaster tabs.
            if (doc == null)
            {
                await OpenDroppedFilesAsync(paths);
                return;
            }

            foreach (string path in paths)
            {
                if (windowClosed) return;
                if (!File.Exists(path) || Directory.Exists(path) || !DocumentIo.CanOpen(path)) continue;

                string destination = await ChooseDropDestinationAsync(path);
                // A cancel (null) stops the whole batch, matching the WinForms dialog loop.
                if (destination == null) return;

                if (destination == FileDropNewImageTab)
                {
                    await OpenDroppedFilesAsync(new[] { path });
                    continue;
                }

                bool newLayer = destination == FileDropNewLayer;
                string name = Path.GetFileNameWithoutExtension(path);
                try
                {
                    // Layer placement uses the composited pixels of a layered file; the new-tab
                    // path above keeps the OpenRaster layers intact instead.
                    SD.Bitmap bitmap = await Task.Run(() => LoadDropPlacementBitmap(path));
                    if (windowClosed)
                    {
                        bitmap.Dispose();
                        return;
                    }

                    // WinForms finished an in-progress canvas edit before placing the next image.
                    if (HasCanvasDraft) FinishCanvasDraft();

                    // The staging seam owns the bitmap from this point on and exposes the movable
                    // pending draft the user can position before committing.
                    bool staged = await StagePlacedBitmapAsync(bitmap, name, newLayer, position);
                    if (!staged && !windowClosed)
                        UpdateStatus();
                }
                catch (Exception error)
                {
                    Trace.WriteLine($"Dropped file '{path}' could not be placed: {error}");
                    if (!windowClosed)
                        ShowDropStatus($"Could not place {Path.GetFileName(path)}: {error.Message}");
                }
            }
        }

        private static SD.Bitmap LoadDropPlacementBitmap(string path)
        {
            if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
            {
                using var layered = Ora.Load(path);
                return Px.Clone(layered.Composite());
            }
            return ImageCodecs.Load(path);
        }

        private async Task<string> ChooseDropDestinationAsync(string path)
        {
            var overridden = DropDestinationOverride;
            if (overridden != null)
                return NormalizeDropDestination(await overridden(path), path);

            return await ShowDropDestinationDialogAsync(path);
        }

        private static string NormalizeDropDestination(string choice, string path)
        {
            if (choice == null) return null;
            string text = choice.Trim();
            if (text.Length == 0) return null;
            if (text.Equals(FileDropNewLayer, StringComparison.OrdinalIgnoreCase)) return FileDropNewLayer;
            if (text.Equals(FileDropActiveLayer, StringComparison.OrdinalIgnoreCase)) return FileDropActiveLayer;
            if (text.Equals(FileDropNewImageTab, StringComparison.OrdinalIgnoreCase)) return FileDropNewImageTab;
            return DefaultDropDestination(path);
        }

        private async Task<string> ShowDropDestinationDialogAsync(string path)
        {
            var window = new Window
            {
                Title = "Place " + Path.GetFileName(path),
                Width = 360,
                Height = 190,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };

            var target = new ComboBox
            {
                ItemsSource = new[] { FileDropNewLayer, FileDropActiveLayer, FileDropNewImageTab },
                SelectedIndex = DefaultDropDestination(path) switch
                {
                    FileDropActiveLayer => 1,
                    FileDropNewImageTab => 2,
                    _ => 0,
                },
            };
            var ok = new Button { Content = "OK", MinWidth = 84, IsDefault = true };
            var cancel = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { cancel, ok },
            };
            window.Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(18),
                Children =
                {
                    new TextBlock { Text = "Destination" },
                    target,
                    buttons,
                },
            };

            string result = null;
            ok.Click += (_, _) =>
            {
                result = target.SelectedItem as string ?? FileDropNewLayer;
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();

            await window.ShowDialog(this);
            return NormalizeDropDestination(result, path);
        }

        /// <summary>
        /// Opens dropped files sequentially into new image tabs. Decoding runs off the UI
        /// thread and the same <see cref="windowClosed"/> and <see cref="AddDocument(Document)"/>
        /// protections used by startup intake prevent a late decode from touching a closed
        /// window. Unlike startup intake, an existing document is never replaced.
        /// </summary>
        internal async Task OpenDroppedFilesAsync(IReadOnlyList<string> paths)
        {
            if (paths == null || paths.Count == 0 || windowClosed) return;

            foreach (string path in paths)
            {
                if (windowClosed) return;
                try
                {
                    if (!File.Exists(path) || Directory.Exists(path) || !DocumentIo.CanOpen(path)) continue;

                    var document = await Task.Run(() => DocumentIo.Open(path));
                    if (windowClosed)
                    {
                        document.Dispose();
                        return;
                    }
                    AddDocument(document);
                }
                catch (Exception error)
                {
                    Trace.WriteLine($"Dropped file '{path}' could not be opened: {error}");
                    if (!windowClosed)
                        ShowDropStatus($"Could not open {Path.GetFileName(path)}: {error.Message}");
                }
            }
        }

        private void ShowDropStatus(string message)
        {
            var status = this.FindControl<TextBlock>("StatusLeft");
            if (status != null) status.Text = message;
        }

        private sealed class DropCapture : IDisposable
        {
            public string[] Paths { get; set; } = Array.Empty<string>();
            public SD.Bitmap Bitmap { get; set; }
            public SD.PointF Position { get; set; }
            public string Failure { get; set; }

            public bool HasUsableData => Paths.Length > 0 || Bitmap != null;

            public void Dispose()
            {
                Bitmap?.Dispose();
                Bitmap = null;
            }
        }
    }
}
