// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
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
        private const string DropTraceVariable = "GMPDT_DROP_TRACE";

        private static readonly string LocalMachineName = ReadLocalMachineName();

        /// <summary>
        /// Opt-in transport/validation diagnostics. Set GMPDT_DROP_TRACE=1 before launching to
        /// print offered format names, returned value kinds, candidate counts and rejection
        /// reasons to stderr. File names, paths, and URI contents are never emitted.
        /// </summary>
        internal static Action<string> DropTraceSink { get; set; }

        private static bool DropTraceEnabled =>
            string.Equals(Environment.GetEnvironmentVariable(DropTraceVariable), "1", StringComparison.Ordinal);

        private static void DropTrace(string message)
        {
            if (!DropTraceEnabled) return;
            string line = "GMPDT drop trace: " + message;
            try
            {
                var sink = DropTraceSink;
                if (sink != null) sink(line);
                else Console.Error.WriteLine(line);
            }
            catch (Exception)
            {
                // Diagnostics must never change drop behavior.
            }
        }

        private static string ReadLocalMachineName()
        {
            try { return Environment.MachineName; }
            catch (Exception) { return null; }
        }

        private static string FormatIdentifier(DataFormat format) => format.Identifier switch
        {
            "File" or "Text" or "Bitmap" or "file" or "text" or "bitmap" or "text/uri-list" or
            "text/plain" or "text/x-moz-url" or "x-special/gnome-copied-files" or
            "application/vnd.portal.filetransfer" or
            "application/vnd.portal.files" or "image/png" or "image/jpeg" => format.Identifier,
            _ => "(other format)",
        };

        private static string DescribeOfferedFormats(IDataTransfer data)
        {
            try
            {
                var names = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var format in data.Formats) names.Add(FormatIdentifier(format));
                return names.Count == 0 ? "(none)" : string.Join(",", names);
            }
            catch (Exception) { return "(unavailable)"; }
        }

        private static string DescribeValueType(object value) =>
            value == null ? "null" : value.GetType().Name;

        // Desktop file managers advertise local files through the typed File format, the freedesktop
        // text/uri-list MIME type, or the GNOME copy/cut variant. Some backends expose the same MIME
        // type as text while others expose it as bytes, so both shape are registered for each name.
        private static readonly DataFormat<string> UriListText = DataFormat.CreateStringPlatformFormat("text/uri-list");
        private static readonly DataFormat<byte[]> UriListBytes = DataFormat.CreateBytesPlatformFormat("text/uri-list");
        private static readonly DataFormat<string> GnomeCopiedFilesText =
            DataFormat.CreateStringPlatformFormat("x-special/gnome-copied-files");
        private static readonly DataFormat<byte[]> GnomeCopiedFilesBytes =
            DataFormat.CreateBytesPlatformFormat("x-special/gnome-copied-files");
        private static readonly DataFormat<string> PlainText = DataFormat.CreateStringPlatformFormat("text/plain");
        private static readonly DataFormat<byte[]> PlainTextBytes = DataFormat.CreateBytesPlatformFormat("text/plain");
        private static readonly DataFormat<string> MozUrlText = DataFormat.CreateStringPlatformFormat("text/x-moz-url");
        private static readonly DataFormat<byte[]> MozUrlBytes = DataFormat.CreateBytesPlatformFormat("text/x-moz-url");

        private bool fileDropEnabled;
        private CancellationTokenSource webImageCancellation;

        /// <summary>Test seam: replaces the per-file destination window. Null keeps the real dialog.</summary>
        internal Func<string, Task<string>> DropDestinationOverride { get; set; }

        /// <summary>
        /// Test seam: replaces the downloader. Null delegates to <c>WebImageImport.DownloadAsync</c>.
        /// </summary>
        internal Func<Uri, CancellationToken, Task<SD.Bitmap>> WebImageDownloadOverride { get; set; }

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
            if (this.FindControl<ContentControl>("PrecisionTabHost") is { } precisionHost)
                DragDrop.SetAllowDrop(precisionHost, true);
            AddHandler(DragDrop.DragEnterEvent, OnFileDragOver);
            AddHandler(DragDrop.DragOverEvent, OnFileDragOver);
            AddHandler(DragDrop.DragLeaveEvent, OnFileDragLeave);
            AddHandler(DragDrop.DropEvent, OnFileDrop);

            // Cancel any in-flight web download when the window goes away. The post-await checks
            // still guard against late completions that ignore the token.
            Closed += (_, _) =>
            {
                try { webImageCancellation?.Cancel(); }
                catch (ObjectDisposedException) { }
            };
        }

        internal static bool HasFileDropPayload(IDataTransfer data)
        {
            if (data == null) return false;
            return data.Contains(DataFormat.File)
                || data.Contains(UriListText) || data.Contains(UriListBytes)
                || data.Contains(GnomeCopiedFilesText) || data.Contains(GnomeCopiedFilesBytes);
        }

        private static bool HasImagePayload(IDataTransfer data)
        {
            if (data == null) return false;
            // Metadata only: no payload is requested until the drop completes. Browser drags
            // advertise a link as plain text, text/uri-list or the Mozilla URL format; those are
            // negotiated here but only read and validated after release.
            return HasFileDropPayload(data) || data.Contains(DataFormat.Bitmap)
                || data.Contains(DataFormat.Text) || data.Contains(PlainText) || data.Contains(PlainTextBytes)
                || data.Contains(MozUrlText) || data.Contains(MozUrlBytes);
        }

        private void OnFileDragOver(object sender, DragEventArgs e)
        {
            // Negotiate formats and the copy action only. Reading the payload while the source
            // still owns the drag can stall the live session, so it happens exclusively in drop.
            bool accepted = HasImagePayload(e.DataTransfer);
            e.DragEffects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            if (accepted && doc != null)
                ShowDropStatus("Drop to place the image or install a dropped package.");
            else if (accepted)
                ShowDropStatus("Drop to open the image or install a dropped package.");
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
                    AddDocument(new Document(bitmap, "Dropped Image", initialEdit: "Drop Image"));
                    ShowDropStatus("Dropped image opened in a new tab.");
                    return;
                }

                // Local files take precedence over pixels, and both take precedence over a web
                // image; only one authorized URL is ever downloaded.
                if (capture.WebImageUri != null)
                {
                    await RouteDroppedWebImageAsync(capture.WebImageUri, capture.WebImageName, capture.Position);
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
            if (data == null) { DropTrace("transfer=null"); return capture; }

            if (DropTraceEnabled) DropTrace("formats=" + DescribeOfferedFormats(data));

            var paths = new List<string>();
            var remoteUris = new List<Uri>();
            bool sawFileData = false;

            if (data.Contains(DataFormat.File))
            {
                sawFileData = true;
                try
                {
                    var files = data.TryGetFiles();
                    DropTrace($"typed-file=present type={DescribeValueType(files)} count={(files == null ? 0 : files.Length)}");
                    if (files != null)
                    {
                        foreach (var file in files)
                        {
                            string path = LocalPathFromStorageItem(file, out string outcome);
                            DropTrace($"typed-file item type={DescribeValueType(file)} outcome={outcome}");
                            if (!string.IsNullOrEmpty(path))
                            {
                                paths.Add(path);
                                continue;
                            }

                            // A storage item may carry an http(s) URI for a browser link even
                            // though it has no local path. It is only a candidate, validated below.
                            try
                            {
                                Uri itemUri = file?.Path;
                                if (IsHttpUri(itemUri)) remoteUris.Add(itemUri);
                            }
                            catch (Exception) { }
                        }
                    }
                }
                catch (Exception error)
                {
                    DropTrace("typed-file=threw");
                    capture.Failure = "Could not read the dropped file list.";
                    Trace.WriteLine($"Dropped file list could not be read: {error}");
                }
            }
            else
            {
                DropTrace("typed-file=absent");
            }

            string uriList = TryReadText(data, UriListText, UriListBytes)
                ?? TryReadText(data, GnomeCopiedFilesText, GnomeCopiedFilesBytes);
            if (uriList != null)
            {
                sawFileData = true;
                string[] uriPaths = ParseDropUriList(uriList, out string uriError);
                DropTrace($"uri-list=parsed candidates={uriPaths.Length}"
                    + (string.IsNullOrEmpty(uriError) ? "" : " error=" + uriError));
                paths.AddRange(uriPaths);
                if (uriPaths.Length == 0 && !string.IsNullOrEmpty(uriError))
                    capture.Failure ??= uriError;
            }
            else
            {
                DropTrace("uri-list=absent");
            }

            capture.Paths = FilterDroppedLocalFiles(paths, out string[] rejections);
            DropTrace($"candidates={paths.Count} accepted={capture.Paths.Length}");
            if (rejections.Length > 0) DropTrace("rejected=" + SummarizeRejections(rejections));
            if (capture.Paths.Length == 0 && sawFileData)
                capture.Failure ??= paths.Count == 0
                    ? "The drag source did not provide a readable local file. Try the native Wayland backend or File → Open."
                    : "The dropped location is not a supported local image file.";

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

            // A web image is authorized only when nothing local was usable. Validation reads the
            // already-offered text and filename metadata; it performs no network access.
            if (capture.Paths.Length == 0 && capture.Bitmap == null)
            {
                Uri webUri = null;
                string webName = null;
                bool sawWebIntent = false;

                foreach (var candidate in remoteUris)
                {
                    sawWebIntent = true;
                    if (TryAuthorizeWebImageUri(candidate, out webUri, out webName)) break;
                }

                if (webUri == null && uriList != null)
                {
                    // Only an http(s) line makes this a web drop; a local-only uri-list keeps the
                    // existing local-file failure message.
                    if (ContainsHttpUriLine(uriList)) sawWebIntent = true;
                    TryWebImageFromText(uriList, out webUri, out webName, firstLineOnly: false);
                }

                if (webUri == null)
                {
                    string mozUrl = TryReadText(data, MozUrlText, MozUrlBytes);
                    if (mozUrl != null)
                    {
                        sawWebIntent = true;
                        TryWebImageFromText(mozUrl, out webUri, out webName, firstLineOnly: true);
                    }
                }

                if (webUri == null)
                {
                    string plain = TryReadText(data, PlainText, PlainTextBytes)
                        ?? TryReadStringFormat(data, DataFormat.Text);
                    if (plain != null)
                    {
                        sawWebIntent = true;
                        TryWebImageFromText(plain, out webUri, out webName, firstLineOnly: false);
                    }
                }

                capture.WebImageUri = webUri;
                capture.WebImageName = webName;
                DropTrace("web=" + (webUri != null ? "authorized" : sawWebIntent ? "none" : "absent"));
                if (webUri == null && sawWebIntent)
                    capture.Failure = "The dropped link does not point to a supported web image.";
            }

            return capture;
        }

        private static string LocalPathFromStorageItem(IStorageItem item) =>
            LocalPathFromStorageItem(item, out _);

        /// <summary>
        /// Resolves a dropped storage item to a local path. A non-local file URI (remote share) is
        /// always rejected. When Path is null, virtual, or cannot be normalized, the storage
        /// provider's own local-path view is used, but only when it is an absolute local path.
        /// <paramref name="outcome"/> is a fixed vocabulary word suitable for diagnostics.
        /// </summary>
        private static string LocalPathFromStorageItem(IStorageItem item, out string outcome)
        {
            outcome = "unavailable";
            if (item == null) { outcome = "null-item"; return null; }

            Uri uri = null;
            try { uri = item.Path; }
            catch (Exception) { outcome = "path-threw"; }

            if (uri != null)
            {
                if (uri.IsFile)
                {
                    // Remote shares and other hosts are never opened, even if a provider offers
                    // a local mirror, because that would silently import remote data.
                    if (!IsLocalFileHost(uri))
                    {
                        outcome = "remote-host";
                        return null;
                    }
                    try
                    {
                        string path = TryNormalizeLocalPath(LocalFileUriPath(uri));
                        if (!string.IsNullOrEmpty(path)) { outcome = "local"; return path; }
                        outcome = "path-unreadable";
                    }
                    catch (Exception) { outcome = "path-threw"; }
                }
                else
                {
                    outcome = "non-file-uri";
                }
            }
            else if (outcome == "unavailable")
            {
                outcome = "path-null";
            }

            try
            {
                string fallback = TryNormalizeLocalPath(item.TryGetLocalPath());
                if (!string.IsNullOrEmpty(fallback)) { outcome = "local-fallback"; return fallback; }
            }
            catch (Exception) { }

            return null;
        }

        private static string TryNormalizeLocalPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (path.Contains("://", StringComparison.Ordinal)) return null;
            try { return Path.IsPathRooted(path) ? path : null; }
            catch (Exception) { return null; }
        }

        // Only an empty host, a loopback address, or this machine's exact hostname denotes a
        // local file. No DNS lookup and no path guessing happens here.
        private static bool IsLocalFileHost(Uri uri)
        {
            if (uri == null) return false;
            if (uri.Host.Length == 0 || uri.IsLoopback) return true;
            string machine = LocalMachineName;
            return !string.IsNullOrEmpty(machine)
                && uri.Host.Equals(machine, StringComparison.OrdinalIgnoreCase);
        }

        private static string TryReadText(IDataTransfer data, DataFormat<string> stringFormat, DataFormat<byte[]> bytesFormat)
        {
            if (data.Contains(stringFormat))
            {
                try
                {
                    object raw = data.TryGetValue(stringFormat);
                    DropTrace($"read {FormatIdentifier(stringFormat)} type={DescribeValueType(raw)}");
                    if (raw is string value && value.Length > 0 && value.Length <= MaxUriListBytes) return value;
                    // Some backends deliver the advertised text format as raw UTF-8 bytes.
                    if (raw is byte[] bytes && bytes.Length > 0 && bytes.Length <= MaxUriListBytes)
                        return DecodeDropText(bytes, stringFormat);
                }
                catch (Exception) { DropTrace($"read {FormatIdentifier(stringFormat)} threw"); }
            }
            if (data.Contains(bytesFormat))
            {
                try
                {
                    object raw = data.TryGetValue(bytesFormat);
                    DropTrace($"read {FormatIdentifier(bytesFormat)} type={DescribeValueType(raw)}");
                    if (raw is byte[] bytes && bytes.Length > 0 && bytes.Length <= MaxUriListBytes)
                        return DecodeDropText(bytes, stringFormat);
                    if (raw is string value && value.Length > 0 && value.Length <= MaxUriListBytes) return value;
                }
                catch (Exception) { DropTrace($"read {FormatIdentifier(bytesFormat)} threw"); }
            }
            return null;
        }

        private static string DecodeDropText(byte[] bytes, DataFormat format)
        {
            if (bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2).TrimEnd('\0');
            if (bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2).TrimEnd('\0');
            if (format.Identifier == "text/x-moz-url" && bytes.Length >= 4 &&
                bytes[1] == 0 && bytes[3] == 0)
                return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
            return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').TrimEnd('\0');
        }

        private static string TryReadStringFormat(IDataTransfer data, DataFormat<string> format)
        {
            if (data == null || !data.Contains(format)) return null;
            try
            {
                object raw = data.TryGetValue(format);
                DropTrace($"read {FormatIdentifier(format)} type={DescribeValueType(raw)}");
                if (raw is string value && value.Length > 0 && value.Length <= MaxUriListBytes) return value;
                if (raw is byte[] bytes && bytes.Length > 0 && bytes.Length <= MaxUriListBytes)
                    return DecodeDropText(bytes, format);
            }
            catch (Exception) { DropTrace($"read {FormatIdentifier(format)} threw"); }
            return null;
        }

        private static bool IsHttpUri(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri) return false;
            return uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Authorizes a candidate link as a downloadable web image. Only an absolute http(s) URI
        /// accepted by <c>WebImageImport.TryGetFileName</c> qualifies; the URL is never fetched and
        /// its text is never included in diagnostics.
        /// </summary>
        internal static bool TryAuthorizeWebImageUri(string candidate, out Uri uri, out string fileName)
        {
            uri = null;
            fileName = null;
            if (string.IsNullOrWhiteSpace(candidate)) return false;

            string text = candidate.Trim();
            Uri parsed;
            try
            {
                if (!Uri.TryCreate(text, UriKind.Absolute, out parsed) || parsed == null) return false;
            }
            catch (UriFormatException) { return false; }

            return TryAuthorizeWebImageUri(parsed, out uri, out fileName);
        }

        internal static bool TryAuthorizeWebImageUri(Uri candidate, out Uri uri, out string fileName)
        {
            uri = null;
            fileName = null;
            if (!IsHttpUri(candidate)) return false;

            string name;
            try
            {
                if (!WebImageImport.TryGetFileName(candidate, out name) || string.IsNullOrEmpty(name))
                    return false;
            }
            catch (Exception) { return false; }

            uri = candidate;
            fileName = name;
            return true;
        }

        /// <summary>
        /// Scans an offered text payload for one accepted http(s) image link. Line-oriented
        /// formats skip comments and copy/cut operation words; <paramref name="firstLineOnly"/>
        /// implements the Mozilla <c>text/x-moz-url</c> shape, whose first line is the URL and
        /// whose second line is a title.
        /// </summary>
        internal static bool TryWebImageFromText(string text, out Uri uri, out string fileName, bool firstLineOnly)
        {
            uri = null;
            fileName = null;
            if (string.IsNullOrEmpty(text)) return false;

            if (firstLineOnly)
            {
                int end = text.IndexOfAny(new[] { '\r', '\n' });
                string first = (end >= 0 ? text.Substring(0, end) : text).Trim();
                return TryAuthorizeWebImageUri(first, out uri, out fileName);
            }

            foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (IsUriListOperation(line)) continue;
                if (TryAuthorizeWebImageUri(line, out uri, out fileName)) return true;
            }
            return false;
        }

        private static bool ContainsHttpUriLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (IsUriListOperation(line)) continue;
                try
                {
                    if (Uri.TryCreate(line, UriKind.Absolute, out var parsed) && IsHttpUri(parsed))
                        return true;
                }
                catch (UriFormatException) { }
            }
            return false;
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
        /// file URIs naming another host are rejected. The GNOME copy/cut operation line is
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
                if (!IsLocalFileHost(uri))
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

        // System.Uri treats file://localhost/path as UNC on Linux too. Normalize a local
        // file URI to the no-host form before extracting the filesystem path.
        internal static string LocalFileUriPath(Uri uri) =>
            uri.Host.Length == 0 ? uri.LocalPath : new UriBuilder(uri) { Host = "", Port = -1 }.Uri.LocalPath;

        private static bool IsUriListOperation(string line) =>
            line.Equals("copy", StringComparison.OrdinalIgnoreCase)
            || line.Equals("cut", StringComparison.OrdinalIgnoreCase)
            || line.Equals("move", StringComparison.OrdinalIgnoreCase)
            || line.Equals("link", StringComparison.OrdinalIgnoreCase);

        private static readonly string[] DroppedPaletteExtensions =
        {
            ".gpl", ".pal", ".ase", ".aco", ".act", ".kpl", ".swatches",
        };

        internal static bool IsDroppedPluginFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try { return Directory.Exists(path) && File.Exists(Path.Combine(path, "plugin.json")); }
            catch (Exception) { return false; }
        }

        internal static bool IsDroppedCodecPack(string path) =>
            !string.IsNullOrWhiteSpace(path) &&
            path.EndsWith(CodecPackageIO.Extension, StringComparison.OrdinalIgnoreCase);

        internal static bool IsDroppedBrushPack(string path) =>
            !string.IsNullOrWhiteSpace(path) &&
            path.EndsWith(".gmpbrushes", StringComparison.OrdinalIgnoreCase);

        internal static bool IsDroppedPaletteFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string ext = Path.GetExtension(path);
            foreach (string candidate in DroppedPaletteExtensions)
                if (ext.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        internal static bool IsInstallableDropFile(string path) =>
            IsDroppedCodecPack(path) || IsDroppedBrushPack(path) || IsAbrBrushFile(path) || IsDroppedPaletteFile(path);

        /// <summary>
        /// Keeps supported local images, projects, plugin folders (containing <c>plugin.json</c>),
        /// codec packs, brush packs, ABR brushes, and palette files. Plain folders, missing files,
        /// URL-like strings and unsupported extensions are rejected.
        /// </summary>
        internal static string[] FilterDroppedLocalFiles(IEnumerable<string> paths) =>
            FilterDroppedLocalFiles(paths, out _);

        internal static string[] FilterDroppedLocalFiles(IEnumerable<string> paths, out string[] rejectionReasons)
        {
            var accepted = new List<string>();
            var rejected = new List<string>();

            if (paths != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string candidate in paths)
                {
                    if (string.IsNullOrWhiteSpace(candidate)) { rejected.Add("empty"); continue; }
                    // Storage items normally resolve to local paths, but reject URL-shaped input
                    // defensively so a remote download or web location can never be opened.
                    if (candidate.Contains("://", StringComparison.Ordinal)) { rejected.Add("url"); continue; }

                    string path;
                    try
                    {
                        path = Path.GetFullPath(candidate);
                    }
                    catch (Exception)
                    {
                        rejected.Add("invalid-path");
                        continue;
                    }

                    if (Directory.Exists(path))
                    {
                        if (!IsDroppedPluginFolder(path)) { rejected.Add("directory"); continue; }
                        if (!seen.Add(path)) { rejected.Add("duplicate"); continue; }
                        accepted.Add(path);
                        continue;
                    }
                    if (!File.Exists(path)) { rejected.Add("not-found"); continue; }
                    // PNG/APNG already pass CanOpen. Among the remaining formats,
                    // precision project recognition is only an extension check.
                    if (!IsInstallableDropFile(path) && !DocumentIo.CanOpen(path) && !DocumentIo.IsPrecisionPath(path))
                    { rejected.Add("unsupported"); continue; }
                    if (!seen.Add(path)) { rejected.Add("duplicate"); continue; }
                    accepted.Add(path);
                }
            }

            rejectionReasons = rejected.ToArray();
            return accepted.ToArray();
        }

        private static string SummarizeRejections(string[] reasons)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (string reason in reasons)
            {
                counts.TryGetValue(reason, out int count);
                counts[reason] = count + 1;
            }
            var parts = new List<string>(counts.Count);
            foreach (var pair in counts) parts.Add(pair.Key + ":" + pair.Value);
            return string.Join(",", parts);
        }

        /// <summary>Layered documents default to a new tab; ordinary images default to placement on a layer.</summary>
        internal static string DefaultDropDestination(string path) =>
            path != null && DocumentIo.IsLayeredFormat(path)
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

            bool openRemainingInTabs = false;
            foreach (string path in paths)
            {
                if (windowClosed) return;
                if (await TryHandleDroppedInstallableAsync(path)) continue;
                if (windowClosed) return;
                if (!File.Exists(path) || Directory.Exists(path)) continue;
                if (await TryOpenDroppedPrecisionAsync(path))
                {
                    // A successful precision open activates its own tab with no
                    // ordinary raster target. Do not let later files acquire a
                    // placement target merely because an ordinary tab then opens.
                    openRemainingInTabs |= doc == null;
                    continue;
                }
                if (windowClosed) return;
                if (!DocumentIo.CanOpen(path)) continue;

                var target = doc;
                openRemainingInTabs |= target == null;
                if (openRemainingInTabs)
                {
                    await OpenDroppedFilesAsync(new[] { path });
                    continue;
                }

                // Active-layer placement must not silently retarget while the picker or
                // decoder is waiting. Keep the source available in its own tab instead.
                var targetLayer = target.Active;
                var targetSnapshot = target.Hist[target.HI];
                string destination = await ChooseDropDestinationAsync(path);
                // A cancel (null) stops the whole batch, matching the WinForms dialog loop.
                if (destination == null || windowClosed) return;

                bool TargetsChangedLayer() => destination == FileDropActiveLayer && (doc != target ||
                    target.Active != targetLayer || target.Hist[target.HI] != targetSnapshot);
                bool changedLayer = TargetsChangedLayer();
                if (destination == FileDropNewImageTab || doc != target || changedLayer)
                {
                    openRemainingInTabs |= doc == null || changedLayer;
                    await OpenDroppedFilesAsync(new[] { path });
                    continue;
                }

                bool newLayer = destination == FileDropNewLayer;
                string name = Path.GetFileNameWithoutExtension(path);
                try
                {
                    // Layer placement uses the composited pixels of a layered file; the new-tab
                    // path above keeps the OpenRaster or PSD layers intact instead.
                    SD.Bitmap bitmap = await Task.Run(() => LoadDropPlacementBitmap(path));
                    if (windowClosed)
                    {
                        bitmap.Dispose();
                        return;
                    }
                    changedLayer = TargetsChangedLayer();
                    if (doc != target || changedLayer)
                    {
                        bitmap.Dispose();
                        openRemainingInTabs |= doc == null || changedLayer;
                        await OpenDroppedFilesAsync(new[] { path });
                        continue;
                    }

                    // WinForms finished an in-progress canvas edit before placing the next image.
                    if (HasCanvasDraft) FinishCanvasDraft();
                    if (!newLayer && target.Active != targetLayer)
                    {
                        bitmap.Dispose();
                        openRemainingInTabs = true;
                        await OpenDroppedFilesAsync(new[] { path });
                        continue;
                    }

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
            // This runs off the UI thread after the chooser. Recheck a path that
            // could have been replaced since the initial native-depth routing.
            if (DocumentIo.IsPrecisionPath(path))
                throw new NotSupportedException("Open the file in the 16-bit precision workspace rather than placing it on an 8-bit layer.");
            if (DocumentIo.IsLayeredFormat(path))
            {
                using var layered = DocumentIo.Open(path);
                return Px.Clone(layered.Composite());
            }
            return DocumentIo.OpenLocalRaster(path);
        }

        /// <summary>
        /// Routes one authorized web image through the same destination chooser and placement
        /// staging used by local files. The destination is chosen before any network access, and
        /// a window close or tab switch during the download discards the result.
        /// </summary>
        private async Task RouteDroppedWebImageAsync(Uri uri, string fileName, SD.PointF position)
        {
            if (uri == null || windowClosed) return;

            string displayName = string.IsNullOrEmpty(fileName) ? "Web image" : fileName;
            string layerName = Path.GetFileNameWithoutExtension(displayName);
            if (string.IsNullOrEmpty(layerName)) layerName = "Web image";

            // Pin the target before the first await, including the destination dialog.
            var document = doc;
            var layer = document?.Active;
            var snapshot = document?.Hist[document.HI];
            bool StillApplicable() => !windowClosed && doc == document &&
                (document == null || document.Active == layer && document.Hist[document.HI] == snapshot);

            string destination = document == null ? FileDropNewImageTab : await ChooseDropDestinationAsync(displayName);
            if (destination == null || !StillApplicable()) return;
            var downloaded = await DownloadWebImageAsync(uri);
            if (downloaded == null) return;
            if (!StillApplicable())
            {
                downloaded.Dispose();
                return;
            }

            if (destination == FileDropNewImageTab)
            {
                AddDocument(new Document(downloaded, displayName, initialEdit: "Drop Web Image"));
                ShowDropStatus("Web image opened in a new tab.");
                return;
            }

            bool newLayer = destination == FileDropNewLayer;
            try
            {
                if (HasCanvasDraft) FinishCanvasDraft();
                // Ownership of the bitmap transfers to the staging seam; it disposes on failure.
                bool staged = await StagePlacedBitmapAsync(downloaded, layerName, newLayer, position);
                if (!staged && !windowClosed) UpdateStatus();
            }
            catch (Exception error)
            {
                Trace.WriteLine("Dropped web image could not be placed: " + error.GetType().Name);
                if (!windowClosed) ShowDropStatus("The dropped web image could not be placed.");
            }
        }

        private async Task<SD.Bitmap> DownloadWebImageAsync(Uri uri)
        {
            if (uri == null || windowClosed) return null;

            var cancellation = new CancellationTokenSource();
            webImageCancellation?.Cancel();
            webImageCancellation = cancellation;
            ShowDropStatus("Downloading web image…");
            try
            {
                var overridden = WebImageDownloadOverride;
                try
                {
                    var bitmap = overridden != null
                        ? await overridden(uri, cancellation.Token)
                        : await WebImageImport.DownloadAsync(uri, cancellation.Token);

                    if (bitmap == null) return null;
                    if (windowClosed || cancellation.IsCancellationRequested)
                    {
                        bitmap.Dispose();
                        return null;
                    }
                    return bitmap;
                }
                catch (OperationCanceledException)
                {
                    if (!windowClosed && !cancellation.IsCancellationRequested)
                        ShowDropStatus("The web image download timed out.");
                    return null;
                }
                catch (WebImageImport.PrecisionPsdRequiresLocalFileException error)
                {
                    if (!windowClosed && !cancellation.IsCancellationRequested) ShowDropStatus(error.Message);
                    return null;
                }
                catch (Exception error)
                {
                    // Never include the URL or destination path in diagnostics.
                    Trace.WriteLine("Dropped web image download failed: " + error.GetType().Name);
                    if (!windowClosed) ShowDropStatus("The dropped web image could not be downloaded.");
                    return null;
                }
            }
            finally
            {
                if (ReferenceEquals(webImageCancellation, cancellation)) webImageCancellation = null;
                cancellation.Dispose();
            }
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
        /// Opens dropped files sequentially into new image tabs or separate 16-bit workspaces.
        /// Decoding runs off the UI thread and the same <see cref="windowClosed"/> and <see cref="AddDocument(Document)"/>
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
                    if (await TryHandleDroppedInstallableAsync(path)) continue;
                    if (windowClosed) return;
                    if (!File.Exists(path) || Directory.Exists(path)) continue;
                    if (await TryOpenDroppedPrecisionAsync(path)) continue;
                    if (windowClosed) return;
                    if (!DocumentIo.CanOpen(path)) continue;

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

        private async Task<bool> TryHandleDroppedInstallableAsync(string path)
        {
            if (windowClosed || string.IsNullOrWhiteSpace(path)) return false;

            if (IsDroppedPluginFolder(path))
            {
                await InstallPluginFolderAsync(path, this);
                return true;
            }

            if (!File.Exists(path)) return false;

            if (IsDroppedCodecPack(path))
            {
                if (await InstallDroppedCodecPackAsync(this, CodecPluginRegistry.Default, path) && !windowClosed)
                    ShowDropStatus($"Installed codec pack {Path.GetFileNameWithoutExtension(path)}.");
                return true;
            }

            if (IsDroppedBrushPack(path))
            {
                try
                {
                    int count = ImportBrushPack(path);
                    if (!windowClosed)
                        ShowDropStatus($"Imported {count} brush(es) from {Path.GetFileName(path)}.");
                }
                catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
                {
                    if (!windowClosed) await Dialogs.Info(this, "Brush library", error.Message);
                }
                return true;
            }

            if (IsAbrBrushFile(path))
            {
                await ImportPickedAbrFileAsync(path);
                return true;
            }

            if (IsDroppedPaletteFile(path))
            {
                if (TryImportPaletteFile(path, append: false, out string error))
                {
                    if (!windowClosed)
                        ShowDropStatus($"Imported palette {Path.GetFileNameWithoutExtension(path)}.");
                }
                else if (!windowClosed)
                {
                    await Dialogs.Info(this, "Could not import palette", error);
                }
                return true;
            }

            return false;
        }

        // A recognized precision file never enters the normal 8-bit destination chooser,
        // even if decoding fails. The original file remains untouched.
        private async Task<bool> TryOpenDroppedPrecisionAsync(string path)
        {
            try
            {
                if (!await TryOpenPrecisionPathAsync(path)) return false;
            }
            catch (Exception error)
            {
                Trace.WriteLine($"Dropped file '{path}' could not be opened in the precision workspace: {error}");
                if (!windowClosed) ShowDropStatus($"Could not open {Path.GetFileName(path)}: {error.Message}");
            }
            return true;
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
            public Uri WebImageUri { get; set; }
            public string WebImageName { get; set; }
            public SD.PointF Position { get; set; }
            public string Failure { get; set; }

            public bool HasUsableData => Paths.Length > 0 || Bitmap != null || WebImageUri != null;

            public void Dispose()
            {
                Bitmap?.Dispose();
                Bitmap = null;
            }
        }
    }
}
