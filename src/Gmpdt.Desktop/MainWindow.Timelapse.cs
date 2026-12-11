// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone
{
    /// <summary>
    /// Timelapse commands for the active document. Recording itself lives on
    /// <see cref="Document.Timelapse"/> (shared with the WinForms build); this surface
    /// toggles the existing record flag, seeds the initial frame, and exports the
    /// captured PNG frames through the same GIF codec with an optional summary card.
    /// </summary>
    public sealed partial class MainWindow
    {
        public bool TimelapseRecording => doc?.Timelapse.Recording ?? false;

        public int TimelapseFrameCount => doc?.Timelapse.Count ?? 0;

        public bool CanExportTimelapse => doc != null && doc.Timelapse.Count >= 2;

        /// <summary>
        /// Flips the document's existing record flag. Turning recording on immediately
        /// captures the current canvas as the initial frame, matching the WinForms menu.
        /// </summary>
        public void ToggleTimelapseRecording()
        {
            var document = doc;
            if (document == null) return;
            document.Timelapse.Recording = !document.Timelapse.Recording;
            if (document.Timelapse.Recording) document.Timelapse.Capture(document);
        }

        /// <summary>
        /// Exports the current timelapse to <paramref name="path"/>. The encode runs off
        /// the UI thread into a sibling temp file and only moves into place on success,
        /// so a cancelled or failed export never leaves a truncated GIF behind.
        /// </summary>
        public Task<bool> ExportTimelapseAsync(int framesPerSecond, bool includeProjectSummary,
            string path, CancellationToken cancellationToken = default) =>
            ExportDocumentTimelapseAsync(doc, framesPerSecond, includeProjectSummary, path, cancellationToken);

        private static async Task<bool> ExportDocumentTimelapseAsync(Document document, int framesPerSecond,
            bool includeProjectSummary, string path, CancellationToken cancellationToken = default)
        {
            if (document == null)
                throw new InvalidOperationException("Open an image before exporting a timelapse.");
            if (document.Timelapse.Count < 2)
                throw new InvalidOperationException(
                    "Make at least one recorded image edit before exporting a timelapse.");
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Choose a GIF destination.", nameof(path));
            if (cancellationToken.IsCancellationRequested) return false;

            int fps = Math.Clamp(framesPerSecond, 1, 30);
            var frames = document.Timelapse.Snapshot();
            var size = EditTimelapse.FrameSize(document.W, document.H);
            var card = includeProjectSummary ? EditTimelapse.ProjectCard.From(document) : null;

            string fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory)) directory = Directory.GetCurrentDirectory();
            string temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EditTimelapse.SaveGif(temp, frames, size, fps, card);
                    cancellationToken.ThrowIfCancellationRequested();
                }, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temp, fullPath, true);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        internal Task<bool> ExportPickedTimelapseAsync(Document document, int framesPerSecond,
            bool includeProjectSummary, string path)
        {
            if (windowClosed) return Task.FromResult(false);
            if (!documents.Exists(tab => ReferenceEquals(tab.Document, document)))
                return Task.FromException<bool>(new InvalidOperationException(
                    "The document for this timelapse was closed. No GIF was saved."));

            return ExportDocumentTimelapseAsync(document, framesPerSecond, includeProjectSummary, path);
        }

        /// <summary>Shows the export options, picks a destination and writes the GIF.</summary>
        public async Task ExportTimelapseInteractiveAsync()
        {
            var document = doc;
            if (document == null) return;
            EndInteractions();
            FinishCanvasDraft();
            CommitLayerOpacity();
            if (document.Timelapse.Count < 2)
            {
                await Dialogs.Info(this, "Export Timelapse",
                    "Make at least one recorded image edit before exporting a timelapse.");
                return;
            }

            var options = await ShowTimelapseExportDialog(document);
            if (options == null || windowClosed) return;
            var settings = options.Value;

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Timelapse",
                SuggestedFileName = SafeFileName(Path.GetFileNameWithoutExtension(document.Name)) + " Timelapse",
                DefaultExtension = "gif",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Animated GIF") { Patterns = new[] { "*.gif" } },
                },
            });
            if (file == null) return;
            string path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                bool saved = await ExportPickedTimelapseAsync(document, settings.Fps, settings.IncludeCard, path);
                if (saved && !windowClosed) await Dialogs.Info(this, "Timelapse exported", path);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not export timelapse", error.Message);
            }
        }

        private async Task<(int Fps, bool IncludeCard)?> ShowTimelapseExportDialog(Document document)
        {
            var window = new Window
            {
                Title = "Export Timelapse",
                Width = 400,
                Height = 250,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };

            var fps = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 30,
                Value = 12,
                Increment = 1,
                FormatString = "0",
                Width = 90,
                ClipValueToMinMax = true,
            };
            AutomationProperties.SetName(fps, "Frames per second");
            var include = new CheckBox { Content = "Include project summary", IsChecked = true };
            AutomationProperties.SetName(include, "Include project summary");
            string countText = $"{document.Timelapse.Count} frames" +
                (document.Timelapse.CaptureFailed ? " · some captures failed" : "");

            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 84 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84 };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { cancel, ok },
            };

            var panel = new StackPanel { Spacing = 10, Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = "Frames per second" });
            panel.Children.Add(fps);
            panel.Children.Add(new TextBlock { Text = "Recording" });
            panel.Children.Add(new TextBlock { Text = countText, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(include);
            panel.Children.Add(buttons);
            window.Content = panel;

            (int, bool)? result = null;
            ok.Click += (_, _) =>
            {
                result = ((int)(fps.Value ?? 12), include.IsChecked == true);
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(this);
            return result;
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Animation";
            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(name.Length);
            foreach (char character in name)
                builder.Append(Array.IndexOf(invalid, character) >= 0 ? '_' : character);
            string trimmed = builder.ToString().Trim();
            return trimmed.Length == 0 ? "Animation" : trimmed;
        }
    }
}
