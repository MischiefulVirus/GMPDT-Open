// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace PaintClone;

/// <summary>Bounded, local copies of committed document revisions; never writes a document's Save target.</summary>
internal sealed partial class RecoveryStore
{
    internal const int MaxCopies = 12;
    internal const long MaxAggregateBytes = 160L * 1024 * 1024;
    internal const long MaxCopyBytes = 64L * 1024 * 1024;
    internal const long MaxLayerPixels = 24_000_000;
    private const int MaxLayers = 128;
    private const int MaxXmlBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(14);
    private const string Prefix = "gmpdt-";
    private const string Suffix = ".recovery.ora";
    private const string TempSuffix = ".recovery.tmp";

    private readonly string directory;
    private string Preferences => Path.Combine(directory, "autosave.enabled");

    internal RecoveryStore(string directory) =>
        this.directory = Path.GetFullPath(directory ?? throw new ArgumentNullException(nameof(directory)));

    internal record Entry(string FileName, string Name, DateTime LastWriteUtc, long Bytes)
    {
        public override string ToString() => $"{Name}   ·   {LastWriteUtc.ToLocalTime():g}   ·   {Math.Max(1, Bytes / 1024):N0} KB";
    }

    internal static RecoveryStore CreateDefault()
    {
        try
        {
            string state = OperatingSystem.IsWindows() ? null : Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            if (string.IsNullOrWhiteSpace(state) || !Path.IsPathFullyQualified(state))
                state = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(state) ? null : new RecoveryStore(Path.Combine(state, "GMPDT", "Recovery"));
        }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    internal bool Enabled => File.Exists(Preferences);

    internal void SetEnabled(bool enabled)
    {
        if (!enabled && !Directory.Exists(directory)) return;
        using var guard = Lock();
        if (enabled)
        {
            if (File.Exists(Preferences)) CheckOrdinaryFile(Preferences);
            using var preference = new FileStream(Preferences, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        else File.Delete(Preferences);
    }

    private void EnsureDirectory()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        CheckOrdinaryFile(directory);
    }

    private FileStream Lock()
    {
        EnsureDirectory();
        string path = Path.Combine(directory, ".recovery.lock");
        if (File.Exists(path)) CheckOrdinaryFile(path);
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static void CheckOrdinaryFile(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("GMPDT does not use linked recovery files or folders.");
    }

    private static string CleanName(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Untitled";
        var safe = new string(title.Trim().Take(48).Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_').ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "Untitled" : safe;
    }

    internal static string NewFileName(string title) => $"{Prefix}{Guid.NewGuid():N}-{CleanName(title)}{Suffix}";

    private static bool TryGetName(string fileName, out string name)
    {
        name = null;
        if (fileName == null || !fileName.StartsWith(Prefix, StringComparison.Ordinal) ||
            !fileName.EndsWith(Suffix, StringComparison.Ordinal) || fileName.Length <= Prefix.Length + 33 + Suffix.Length ||
            !Guid.TryParseExact(fileName.AsSpan(Prefix.Length, 32), "N", out _) || fileName[Prefix.Length + 32] != '-')
            return false;
        string label = fileName[(Prefix.Length + 33)..^Suffix.Length];
        if (label != CleanName(label)) return false;
        name = label;
        return true;
    }

    private string Resolve(string fileName)
    {
        if (!TryGetName(fileName, out _)) throw new ArgumentException("Invalid recovery file identifier.", nameof(fileName));
        return Path.Combine(directory, fileName);
    }

    internal IReadOnlyList<Entry> List()
    {
        if (!Directory.Exists(directory)) return Array.Empty<Entry>();
        CheckOrdinaryFile(directory);
        var entries = new List<Entry>();
        foreach (var info in new DirectoryInfo(directory).EnumerateFiles(Prefix + "*" + Suffix))
        {
            if (!TryGetName(info.Name, out string name)) continue;
            try
            {
                if ((info.Attributes & FileAttributes.ReparsePoint) == 0)
                {
                    long bytes = info.Length;
                    var time = info.LastWriteTimeUtc;
                    var delta = new FileInfo(info.FullName + DeltaSuffix);
                    if (delta.Exists && (delta.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        bytes += Math.Min(delta.Length, MaxAggregateBytes);
                        if (delta.LastWriteTimeUtc > time) time = delta.LastWriteTimeUtc;
                    }
                    entries.Add(new Entry(info.Name, name, time, bytes));
                }
            }
            catch (FileNotFoundException) { } // An adjacent editor may have pruned it.
        }
        return entries.OrderByDescending(e => e.LastWriteUtc).ThenBy(e => e.FileName, StringComparer.Ordinal).ToArray();
    }

    internal void Delete(string fileName)
    {
        string path = Resolve(fileName);
        using var guard = Lock();
        string delta = path + DeltaSuffix;
        CheckDeletableRecoveryPath(path);
        CheckDeletableRecoveryPath(delta);

        // Removing the base is the commit point. If it fails (for example,
        // Windows denies deletion while another process is reading), the
        // sidecar must still be there to restore the latest checkpoint.
        File.Delete(path);
        // A sidecar without a base cannot be restored. If it is temporarily
        // in use, normal recovery pruning can retry the cleanup later.
        TryDeleteOrdinary(delta);
    }

    private static void CheckDeletableRecoveryPath(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("GMPDT only deletes ordinary recovery files.");
        }
        catch (FileNotFoundException) { }
    }

    private static void ValidateBudget(int width, int height, int layerCount)
    {
        if (width < 1 || height < 1 || layerCount is < 1 or > MaxLayers ||
            (long)width * height > MaxLayerPixels / layerCount)
            throw new InvalidDataException("The image exceeds the recovery canvas or layer limit. Save this image normally instead.");
    }

    /// <summary>Copy only the current committed revision on the editor thread. I/O runs on this separate document.</summary>
    internal static Document CopyCommitted(Document source)
    {
        if (source.HI < 0) throw new InvalidOperationException("The document has no committed edits.");
        Snapshot snapshot = source.Hist[source.HI];
        ValidateBudget(snapshot.W, snapshot.H, snapshot.Ls.Count);
        var copy = new Document(snapshot.W, snapshot.H) { Name = source.Name, Cur = snapshot.Cur, PrintProfile = snapshot.PrintProfile };
        try
        {
            foreach (var layer in snapshot.Ls)
            {
                copy.Layers.Add(new Layer(layer.Ink?.Project() ?? Px.Clone(layer.Img), layer.Name)
                {
                    Ink = layer.Ink, Visible = layer.Vis, Opacity = layer.Op, Blend = layer.Bl,
                    Settings = layer.Settings ?? new LayerSettings(),
                    RasterMask = layer.RasterMask?.ToArray(), RasterMaskEnabled = layer.RasterMaskEnabled,
                });
            }
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    internal void Save(Document copy, string fileName)
    {
        string path = Resolve(fileName);
        ValidateBudget(copy.W, copy.H, copy.Layers.Count);
        using var guard = Lock();
        if (File.Exists(path)) CheckOrdinaryFile(path);
        string temp = Path.Combine(directory, Prefix + Guid.NewGuid().ToString("N") + TempSuffix);
        try
        {
            Ora.Save(copy, temp, includeTimelapse: false, includeMergedImage: false);
            long size = new FileInfo(temp).Length;
            if (size > MaxCopyBytes)
                throw new InvalidDataException("The recovery copy is over 64 MiB. Save this image normally instead.");
            using (var saved = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                saved.Flush(flushToDisk: true);
            PrepareCheckpointCommit(fileName);
            File.Move(temp, path, overwrite: true);
            TryDeleteOrdinary(path + DeltaSuffix);
            FinishCheckpointCommit(fileName);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Do not evict a good copy to reserve space for an uncommitted checkpoint.
    // If an earlier successful save left cleanup pending (for example, because a
    // file was open), reconcile that existing overflow before adding more data.
    private void PrepareCheckpointCommit(string keep)
    {
        var entries = List();
        long available = MaxAggregateBytes;
        if (entries.Count <= MaxCopies)
        {
            bool withinBudget = true;
            foreach (var entry in entries)
            {
                if (entry.Bytes > available)
                {
                    withinBudget = false;
                    break;
                }
                available -= entry.Bytes;
            }
            if (withinBudget) return;
        }
        Prune(entries, keep);
    }

    private void FinishCheckpointCommit(string keep)
    {
        // A housekeeping error must not turn a successful atomic replacement
        // into a reported failed save or prevent reopening the new checkpoint.
        try { Prune(List(), keep); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void Prune(IReadOnlyList<Entry> all, string keep)
    {
        var retained = all.FirstOrDefault(entry => entry.FileName == keep);
        long bytes = retained?.Bytes ?? 0;
        int count = retained == null ? 0 : 1;
        var cutoff = DateTime.UtcNow - Retention;
        foreach (var entry in all)
        {
            if (entry.FileName == keep) continue;
            if (entry.LastWriteUtc >= cutoff && count < MaxCopies && entry.Bytes <= MaxAggregateBytes - bytes)
            {
                count++;
                bytes += entry.Bytes;
                continue;
            }
            string path = Path.Combine(directory, entry.FileName);
            // If another reader still holds the base open, leave its newest
            // sidecar alone. A sidecar without a base is cleaned up below.
            if (TryDeleteOrdinary(path))
                TryDeleteOrdinary(path + DeltaSuffix);
            else
            {
                count++;
                bytes = Math.Min(MaxAggregateBytes + 1, bytes + Math.Min(entry.Bytes, MaxAggregateBytes));
            }
        }
        if (count > MaxCopies || bytes > MaxAggregateBytes)
            throw new IOException("The recovery folder is full and older copies could not be removed.");
        foreach (var delta in new DirectoryInfo(directory).EnumerateFiles(Prefix + "*" + Suffix + DeltaSuffix))
        {
            string baseName = delta.Name[..^DeltaSuffix.Length];
            if (TryGetName(baseName, out _) && !File.Exists(Path.Combine(directory, baseName)))
                TryDeleteOrdinary(delta.FullName);
        }
        foreach (var temp in new DirectoryInfo(directory).EnumerateFiles(Prefix + "*" + TempSuffix))
        {
            string token = temp.Name[Prefix.Length..^TempSuffix.Length];
            if (Guid.TryParseExact(token, "N", out _) && temp.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
                TryDeleteOrdinary(temp.FullName);
        }
    }

    private static bool TryDeleteOrdinary(string path)
    {
        try
        {
            CheckOrdinaryFile(path);
            File.Delete(path);
            return true;
        }
        catch (FileNotFoundException) { return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static byte[] ReadRecoveryBytes(string path, long limit)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length <= 0 || input.Length > limit)
            throw new InvalidDataException("This recovery file has an invalid size.");
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("The recovery file changed while reading.");
        return bytes;
    }

    private static XElement ReadRecoveryStack(ZipArchive archive, out int w, out int h, out int layers)
    {
        if (archive.Entries.Count > MaxLayers * AnimationTimeline.MaxOraLayersPerEntryBudget + AnimationTimeline.MaxOraSharedEntries)
            throw new InvalidDataException("This recovery file contains too many entries.");
        var stack = archive.GetEntry("stack.xml") ?? throw new InvalidDataException("This recovery file has no layer stack.");
        if (stack.Length <= 0 || stack.Length > MaxXmlBytes)
            throw new InvalidDataException("This recovery file has an invalid layer stack.");
        var xml = new byte[(int)stack.Length];
        using (var entry = stack.Open())
        {
            entry.ReadExactly(xml);
            if (entry.ReadByte() != -1) throw new InvalidDataException("The recovery stack exceeds its declared length.");
        }
        using var reader = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var image = XDocument.Load(reader).Root;
        if (image?.Name != "image" ||
            !int.TryParse((string)image.Attribute("w"), NumberStyles.None, CultureInfo.InvariantCulture, out w) ||
            !int.TryParse((string)image.Attribute("h"), NumberStyles.None, CultureInfo.InvariantCulture, out h))
            throw new InvalidDataException("This recovery file has invalid dimensions.");
        layers = image.Descendants("layer").Count();
        ValidateBudget(w, h, layers);
        return image;
    }

    internal Document Restore(string fileName)
    {
        string path = Resolve(fileName);
        CheckOrdinaryFile(directory);
        CheckOrdinaryFile(path);
        byte[] bytes = ReadRecoveryBytes(path, MaxCopyBytes);
        int w, h, layers;
        using (var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read))
            ReadRecoveryStack(archive, out w, out h, out layers);

        byte[] delta = TryReadDelta(path, bytes, w, h, layers);
        Document document = null;
        if (delta != null)
        {
            try { document = AnimationTimeline.DecodeCel(bytes, w, h, expectedLayers: layers, recoveryOverride: delta); }
            catch (Exception error) when (DeltaFailure(error)) { }
        }
        // An incomplete or corrupt sidecar must not prevent opening the independent base copy.
        document ??= AnimationTimeline.DecodeCel(bytes, w, h, expectedLayers: layers);
        try
        {
            TryGetName(fileName, out string name);
            document.Name = name + " (Recovered)";
            document.FilePath = null;
            document.Commit("Recovered copy", pixels: false);
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }
}
