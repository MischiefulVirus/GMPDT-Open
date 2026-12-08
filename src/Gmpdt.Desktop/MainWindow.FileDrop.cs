// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// The only destination exposed by the Linux drag/drop lane. The Avalonia port has no
        /// equivalent of the WinForms <c>PlaceBitmap</c> canvas-edit placement surface, so the
        /// honest behavior is to open each dropped document in its own image tab instead of
        /// offering "new layer" or "active layer" choices that could not be completed safely.
        /// </summary>
        internal const string FileDropDestinationLabel = "New image tab";

        private bool fileDropEnabled;

        /// <summary>
        /// Installs local file drag/drop on the window and canvas. Called once from the desktop
        /// lifetime hook in <see cref="App"/> before the window is shown.
        /// </summary>
        internal void EnableLocalFileDrop()
        {
            if (fileDropEnabled) return;
            fileDropEnabled = true;

            // Match the WinForms window, which set AllowDrop on both the form and the canvas.
            // No plugin-folder or remote-URL intake is installed here.
            DragDrop.SetAllowDrop(this, true);
            DragDrop.SetAllowDrop(view, true);
            AddHandler(DragDrop.DragOverEvent, OnFileDragOver);
            AddHandler(DragDrop.DragLeaveEvent, OnFileDragLeave);
            AddHandler(DragDrop.DropEvent, OnFileDrop);
        }

        private void OnFileDragOver(object sender, DragEventArgs e)
        {
            var accepted = FilterDroppedLocalFiles(GetLocalDropPaths(e.Data));
            e.DragEffects = accepted.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            if (accepted.Length > 0 && doc != null)
                this.FindControl<TextBlock>("StatusLeft").Text = $"Drop to open in a {FileDropDestinationLabel.ToLowerInvariant()}.";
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
            if (windowClosed) return;

            var paths = FilterDroppedLocalFiles(GetLocalDropPaths(e.Data));
            if (paths.Length == 0)
            {
                e.DragEffects = DragDropEffects.None;
                return;
            }

            e.DragEffects = DragDropEffects.Copy;
            await OpenDroppedFilesAsync(paths);
        }

        /// <summary>
        /// Extracts the local filesystem paths from Avalonia's file-drop data. Items without a
        /// local path (remote downloads, virtual storage items, URLs) are skipped.
        /// </summary>
        internal static string[] GetLocalDropPaths(IDataObject data)
        {
            if (data == null) return Array.Empty<string>();

            var paths = new List<string>();
            try
            {
                var files = data.GetFiles();
                if (files == null) return Array.Empty<string>();
                foreach (var file in files)
                {
                    if (file == null) continue;
                    string path = file.TryGetLocalPath();
                    if (!string.IsNullOrEmpty(path)) paths.Add(path);
                }
            }
            catch (Exception)
            {
                // Malformed or platform-specific drag data must never produce an intake attempt.
                return Array.Empty<string>();
            }
            return paths.ToArray();
        }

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
                }
            }
        }
    }
}
