// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;

namespace PaintClone
{
    /// <summary>Encodes ordinary document files away from their final name and commits only complete output.</summary>
    internal static class AtomicDocumentWrite
    {
        internal static void Write(string path, Action<string> encode, bool overwrite = true, Action? verifyReplacement = null)
        {
            string destination = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(destination)
                ?? throw new IOException("Choose a file, not a filesystem root.");
            var existing = new FileInfo(destination);
            bool replace = existing.Exists;
            if (verifyReplacement != null && (!replace || !overwrite))
                throw new IOException("The saved file is no longer available for replacement. Use Save As to keep your edits.");
            // A create-only caller must never acquire replacement permission from current disk state.
            if (replace && !overwrite)
                throw new IOException("Destination already exists. Choose a new file or allow replacement.");
            if (existing.LinkTarget != null || (replace && (existing.Attributes & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Save to a regular file rather than a filesystem link.");
            if (Directory.Exists(destination))
                throw new IOException("Choose a file rather than a folder.");

            const UnixFileMode Permissions = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            UnixFileMode mode = 0;
            if (replace)
            {
                // Verify normal write access even when a directory rename could otherwise replace a read-only file.
                using var original = new FileStream(destination, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                if (!OperatingSystem.IsWindows()) mode = File.GetUnixFileMode(destination) & Permissions;
            }

            // A child directory keeps temporary encoder files out of the way and on the destination filesystem.
            // Restrict Unix permissions so an incomplete save is not visible to other local users.
            string staging = Path.Combine(directory, ".gmpdt-save-" + Guid.NewGuid().ToString("N"));
            string temporary = Path.Combine(staging, "image" + Path.GetExtension(destination));
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(staging);
            else Directory.CreateDirectory(staging, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            try
            {
                encode(temporary);
                using (var output = new FileStream(temporary, FileMode.Open, FileAccess.Write, FileShare.None))
                {
                    if (output.Length == 0) throw new IOException("The encoder produced an empty file.");
                    output.Flush(flushToDisk: true);
                }

                // Check the previously opened content after encoding and immediately before commit.
                verifyReplacement?.Invoke();

                // ReplaceFile preserves the destination's access rules on Windows. On Unix, keep the file mode.
                if (replace && OperatingSystem.IsWindows())
                    File.Replace(temporary, destination, destinationBackupFileName: null);
                else
                {
                    if (replace) File.SetUnixFileMode(temporary, mode);
                    File.Move(temporary, destination, overwrite: replace);
                }
            }
            finally
            {
                // Clean up only paths we created; never remove unknown contents recursively.
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                try { Directory.Delete(staging); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
