// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private bool startupIntakeStarted;

        /// <summary>
        /// Starts the startup-file intake from the classic desktop lifetime argument vector.
        /// This mirrors the WinForms <c>Program.Main</c> plus <c>MainForm.Shown</c> handoff:
        /// recognized startup switches are consumed, every remaining argument is treated as a
        /// single path (the OS already removed quoting, so paths with spaces arrive intact),
        /// and each supported file is opened sequentially. Precision files open in their own
        /// 16-bit editor window without replacing the regular editor's blank document.
        /// </summary>
        /// <remarks>
        /// <c>--enable-mcp</c> is handled by desktop startup; plugin switches are still
        /// ignored by file intake. <c>--plugins-dir</c> and <c>--enable-plugin</c> values are consumed so
        /// plugin identifiers and plugin folders can never be mistaken for documents. Unlike
        /// WinForms, failures are summarized in the status bar instead of shown one modal at a time.
        /// Folders/unsupported paths are never handed to the plugin loader.
        /// </remarks>
        internal void BeginStartupFileIntake(IReadOnlyList<string> args)
        {
            if (startupIntakeStarted) return;
            startupIntakeStarted = true;
            _ = IntakeStartupFilesAsync(args);
        }

        /// <summary>
        /// Splits the process arguments into document paths using the exact WinForms switch map.
        /// </summary>
        public static string[] ParseStartupFileArguments(IReadOnlyList<string> args)
        {
            if (args == null || args.Count == 0) return Array.Empty<string>();

            var paths = new List<string>();
            for (int index = 0; index < args.Count; index++)
            {
                string argument = args[index];
                switch (argument?.ToLowerInvariant())
                {
                    case "--enable-mcp":
                    case "--no-plugins":
                        break;
                    case "--plugins-dir":
                    case "--enable-plugin":
                        // Consume the switch value only when it is present and is not another
                        // switch, matching the WinForms parser and keeping the value out of the
                        // document list. There is no plugin host on Linux, so it is otherwise ignored.
                        if (index + 1 < args.Count && args[index + 1] is string value &&
                            !value.StartsWith("--", StringComparison.Ordinal))
                            index++;
                        break;
                    default:
                        if (!string.IsNullOrWhiteSpace(argument)) paths.Add(argument);
                        break;
                }
            }
            return paths.ToArray();
        }

        /// <summary>
        /// Opens the given startup arguments one at a time. Only a successful regular document
        /// replaces the initial blank tab; precision documents open in a separate workspace.
        /// </summary>
        public async Task IntakeStartupFilesAsync(IReadOnlyList<string> args)
        {
            string[] paths = ParseStartupFileArguments(args);
            if (paths.Length == 0) return;

            // The constructor supplies a single blank document. WinForms only creates that
            // fallback when no startup argument opened, so remember it and drop it after the
            // first successful open.
            var initialTab = documents.Count == 1 ? documents[0] : null;
            int failureCount = 0;
            string firstFailure = null;
            foreach (string path in paths)
            {
                if (windowClosed) return;
                try
                {
                    // Never route folders or unsupported extensions anywhere (in particular,
                    // not to the WinForms drop handler's plugin-folder path).
                    if (Directory.Exists(path)) continue;
                    if (!File.Exists(path))
                    {
                        // Keep ignoring unrecognized switches, but don't hide a missing image.
                        if (!path.StartsWith("--", StringComparison.Ordinal))
                            RecordFailure(path, "file not found");
                        continue;
                    }
                    if (await TryOpenPrecisionPathAsync(path)) continue;
                    if (windowClosed) return;
                    if (!DocumentIo.CanOpen(path))
                    {
                        RecordFailure(path, "unsupported format");
                        continue;
                    }

                    var document = await Task.Run(() => DocumentIo.Open(path));
                    if (windowClosed)
                    {
                        // The window closed while the file was decoding; AddDocument would
                        // dispose it too, but bail out without touching the cleared tab list.
                        document.Dispose();
                        return;
                    }
                    AddDocument(document);
                    if (windowClosed) return;
                    if (initialTab != null)
                    {
                        // Replace only an untouched tab. A selection or an edit undone
                        // back to the savepoint can leave useful history without setting Dirty.
                        if (documents.Contains(initialTab) && !initialTab.Document.Dirty
                            && initialTab.Document.Hist.Count == 1
                            && string.IsNullOrEmpty(initialTab.Document.FilePath))
                            RemoveDocument(initialTab);
                        initialTab = null;
                    }
                }
                catch (Exception error)
                {
                    // WinForms raised one modal dialog per failure; startup must not block on
                    // unbounded prompts, so record the failure and continue with the next path.
                    Trace.WriteLine($"Startup file '{path}' could not be opened: {error}");
                    RecordFailure(path, "could not read file");
                }
            }

            if (!windowClosed && failureCount > 0 && this.FindControl<TextBlock>("StatusLeft") is { } status)
            {
                string remaining = failureCount switch
                {
                    1 => "",
                    2 => ", plus 1 other file",
                    _ => $", plus {failureCount - 1} other files",
                };
                status.Text = $"Could not open at startup: {firstFailure}{remaining}.";
            }

            void RecordFailure(string path, string reason)
            {
                if (++failureCount != 1) return;
                string name = Path.GetFileName(path);
                firstFailure = $"{(string.IsNullOrEmpty(name) ? "unnamed file" : name)} ({reason})";
            }
        }
    }
}
