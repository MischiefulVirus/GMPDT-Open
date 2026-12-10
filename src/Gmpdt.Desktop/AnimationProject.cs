// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Xml.Linq;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

public sealed partial class AnimationTimeline
{
    private const long MaximumProjectBytes = 256L * 1024 * 1024;
    private const long MaximumCelBytes = 128L * 1024 * 1024;
    private const long MaximumCelLayerPixels = 40_000_000;
    private const int MaximumCelLayers = 128;
    internal const int MaxOraLayersPerEntryBudget = 4;
    internal const int MaxOraSharedEntries = 4;
    private const int MaximumXmlBytes = 4 * 1024 * 1024;
    private static readonly XNamespace EditorNamespace = "urn:paintclone:openraster";
    private static readonly byte[] PngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    private sealed record ProjectManifest(int Version, int Width, int Height, ProjectFrame[] Frames,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        ProjectTween[] Tweens = null);
    private sealed record ProjectTween(int FirstFrame, EffectTweenSettings Settings);
    private sealed record ProjectFrame(int Delay, bool Layered);

    private void CheckCelBytes(long addition, int replacing = -1)
    {
        if (addition > MaximumCelBytes) throw new InvalidOperationException("This cel exceeds the layered frame size limit.");
        long bytes = frames.Select((frame, i) => i == replacing ? 0 : (long)(frame.Cel?.Length ?? 0)).Sum();
        if (bytes + addition > MaximumProjectBytes)
            throw new InvalidOperationException("The layered animation exceeds the animation project storage limit.");
    }

    internal int CaptureCel(Document document, int delay = DefaultDelay, int index = -1)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (index != -1) CheckIndex(index);
        if (index < 0 && frames.Count >= MaxFrames)
            throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
        ValidateCanvas(document.W, document.H, Count + (index < 0 ? 1 : 0));
        if (Count > 0 && frames[0].Image.Size != new SD.Size(document.W, document.H))
            throw new InvalidOperationException("All frames must have the same canvas size.");
        ValidateLayerBudget(document.W, document.H, document.Layers.Count);

        byte[] cel = WithScratch(path =>
        {
            Ora.Save(document, path, includeTimelapse: false);
            long size = new FileInfo(path).Length;
            CheckCelBytes(size, index);
            return File.ReadAllBytes(path);
        });
        SD.Bitmap image = document.CopyExportComposite();
        if (index < 0)
        {
            frames.Add(NewFrame(image, delay, cel));
            index = frames.Count - 1;
        }
        else
        {
            var previous = frames[index];
            DetachTween(previous.Tween);
            frames[index] = previous with { Image = image, Cel = cel, Tween = null, TweenIndex = 0 };
            previous.Image.Dispose();
        }
        IsModified = true;
        return index;
    }

    internal Document OpenCel(int index)
    {
        CheckIndex(index);
        var frame = frames[index];
        var document = frame.Cel == null
            ? new Document(Px.Clone(frame.Image), $"Frame {index + 1}")
            : DecodeCel(frame.Cel, frame.Image.Width, frame.Image.Height);
        document.Name = $"Frame {index + 1}";
        return document;
    }

    internal static void SaveProject(string path, AnimationTimeline timeline, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        if (timeline.Count == 0) throw new InvalidOperationException("Create at least one frame.");
        string temporary = SiblingTemp(path);
        try
        {
            var tweens = Enumerable.Range(0, timeline.Count)
                .Select(i => timeline.EditableTweenAt(i))
                .Where((entry, i) => entry.HasValue && entry.Value.Start == i)
                .Select(entry => entry.Value).ToArray();
            var manifest = new ProjectManifest(tweens.Length == 0 ? 1 : 2,
                timeline[0].Image.Width, timeline[0].Image.Height,
                timeline.frames.Select(frame => new ProjectFrame(frame.Delay, frame.Cel != null)).ToArray(),
                tweens.Length == 0 ? null : tweens.Select(tween => new ProjectTween(tween.Start, tween.Segment.Settings)).ToArray());
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var header = archive.CreateEntry("manifest.json").Open()) JsonSerializer.Serialize(header, manifest);
                for (int index = 0; index < timeline.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var frame = timeline[index];
                    using var entry = archive.CreateEntry(FrameName(index, frame.Cel != null), CompressionLevel.NoCompression).Open();
                    if (frame.Cel != null) entry.Write(frame.Cel);
                    else frame.Image.Save(entry, SDI.ImageFormat.Png);
                }
                foreach (var tween in tweens)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var entry = archive.CreateEntry(TweenSourceName(tween.Start), CompressionLevel.NoCompression).Open();
                    entry.Write(tween.Segment.SourcePng);
                }
            }
            if (new FileInfo(temporary).Length > MaximumProjectBytes)
                throw new InvalidOperationException("This animation exceeds the project file size limit.");
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, Path.GetFullPath(path), overwrite: true);
            timeline.MarkSaved();
        }
        finally { File.Delete(temporary); }
    }

    // Decode into a separate model. A malformed project cannot replace the currently open timeline.
    internal static AnimationTimeline LoadProject(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > MaximumProjectBytes) throw new InvalidDataException("The animation project is too large.");
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        var entries = EntryMap(archive, MaxFrames + MaxFrames / 2 + 1);
        if (!entries.TryGetValue("manifest.json", out var header)) throw new InvalidDataException("Missing animation manifest.");

        var manifest = JsonSerializer.Deserialize<ProjectManifest>(ReadEntry(header, 64 * 1024));
        int tweenCount = manifest?.Tweens?.Length ?? 0;
        if (manifest?.Version is not (1 or 2) || manifest.Frames == null ||
            (manifest.Version == 1 && tweenCount != 0) || (manifest.Version == 2 && tweenCount == 0) ||
            tweenCount > manifest.Frames.Length / 2 ||
            entries.Count != manifest.Frames.Length + 1 + tweenCount ||
            manifest.Frames.Any(frame => frame == null))
            throw new InvalidDataException("Unrecognized or invalid animation project.");
        ValidateCanvas(manifest.Width, manifest.Height, manifest.Frames.Length);
        if (entries.Values.Sum(entry => entry.Length) > MaximumProjectBytes)
            throw new InvalidDataException("The animation project's decoded size is too large.");

        var timeline = new AnimationTimeline();
        try
        {
            for (int index = 0; index < manifest.Frames.Length; index++)
            {
                var frame = manifest.Frames[index];
                if (frame.Delay is < MinimumDelay or > MaximumDelay ||
                    !entries.TryGetValue(FrameName(index, frame.Layered), out var entry))
                    throw new InvalidDataException($"Invalid animation frame {index + 1}.");
                byte[] data = ReadEntry(entry, MaximumCelBytes);
                if (frame.Layered)
                {
                    using var document = DecodeCel(data, manifest.Width, manifest.Height);
                    timeline.frames.Add(NewFrame(document.CopyExportComposite(), frame.Delay, data));
                }
                else
                {
                    CheckPng(data, manifest.Width, manifest.Height);
                    using var png = new MemoryStream(data, writable: false);
                    timeline.frames.Add(NewFrame(new SD.Bitmap(png), frame.Delay));
                }
            }
            var reserved = new bool[timeline.Count];
            long totalSources = 0;
            foreach (var tween in manifest.Tweens ?? Array.Empty<ProjectTween>())
            {
                if (tween?.Settings == null)
                    throw new InvalidDataException("Missing effect keyframe settings.");
                tween.Settings.Validate();
                if (tween.FirstFrame < 0 || tween.FirstFrame > timeline.Count - tween.Settings.Count ||
                    !entries.TryGetValue(TweenSourceName(tween.FirstFrame), out var source))
                    throw new InvalidDataException("Invalid effect keyframe range or source.");
                totalSources += source.Length;
                if (totalSources > MaximumCelBytes)
                    throw new InvalidDataException("The animation's effect sources are too large.");
                byte[] png = ReadEntry(source, MaximumTweenSourceBytes);
                CheckPng(png, manifest.Width, manifest.Height);
                var segment = new EffectTweenSegment(tween.Settings, png);
                for (int i = 0; i < tween.Settings.Count; i++)
                {
                    int at = tween.FirstFrame + i;
                    if (reserved[at] || timeline.frames[at].Cel != null)
                        throw new InvalidDataException("Effect keyframe ranges overlap or contain an edited cel.");
                    reserved[at] = true;
                    timeline.frames[at] = timeline.frames[at] with { Tween = segment, TweenIndex = i };
                }
            }
            return timeline;
        }
        catch
        {
            timeline.Dispose();
            throw;
        }
    }

    internal void AdoptProject(AnimationTimeline project)
    {
        Clear();
        frames.AddRange(project.frames);
        project.frames.Clear();
        MarkSaved();
    }

    private static string FrameName(int index, bool layered) =>
        $"frames/{index + 1:000}.{(layered ? "ora" : "png")}";

    private static string TweenSourceName(int index) => $"keyframes/{index + 1:000}.png";

    private static void ValidateCanvas(int width, int height, int count)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide ||
            count is < 1 or > MaxFrames || (long)width * height * count > MaximumPixels)
            throw new InvalidDataException("The animation exceeds the frame count, canvas size, or memory limit.");
    }

    private static void ValidateLayerBudget(int width, int height, int count)
    {
        if (width < 1 || height < 1 || count is < 1 or > MaximumCelLayers ||
            (long)width * height > MaximumCelLayerPixels / count)
            throw new InvalidDataException("This cel exceeds the editable layer memory limit.");
    }

    private static Dictionary<string, ZipArchiveEntry> EntryMap(ZipArchive archive, int maximumEntries)
    {
        if (archive.Entries.Count > maximumEntries) throw new InvalidDataException("Too many animation project entries.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
            if (!entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("Duplicate animation project entries.");
        return entries;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, long limit)
    {
        if (entry.Length < 0 || entry.Length > limit)
            throw new InvalidDataException("An animation project entry is too large.");
        using var source = entry.Open();
        var bytes = new byte[(int)entry.Length];
        source.ReadExactly(bytes);
        if (source.ReadByte() != -1) throw new InvalidDataException("An animation project entry exceeds its declared size.");
        return bytes;
    }

    private static void CheckPng(ReadOnlySpan<byte> data, int width, int height)
    {
        if (data.Length < 33 || !data[..8].SequenceEqual(PngSignature) ||
            BinaryPrimitives.ReadInt32BigEndian(data[8..]) != 13 ||
            !data.Slice(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadInt32BigEndian(data[16..]) != width ||
            BinaryPrimitives.ReadInt32BigEndian(data[20..]) != height)
            throw new InvalidDataException("A frame PNG has invalid dimensions.");
    }

    internal static Document DecodeCel(byte[] bytes, int width, int height, int? expectedLayers = null,
        byte[] recoveryOverride = null)
    {
        ValidateLayerBudget(width, height, 1);
        if (bytes.LongLength > MaximumCelBytes) throw new InvalidDataException("The frame exceeds the cel size limit.");
        using var source = new MemoryStream(bytes, writable: false);
        using var archive = new ZipArchive(source, ZipArchiveMode.Read);
        const int entryLimit = MaximumCelLayers * MaxOraLayersPerEntryBudget + MaxOraSharedEntries;
        var entries = EntryMap(archive, entryLimit);
        using var deltaInput = recoveryOverride == null ? null : new MemoryStream(recoveryOverride, writable: false);
        using var delta = deltaInput == null ? null : new ZipArchive(deltaInput, ZipArchiveMode.Read);
        if (delta != null)
            foreach (var entry in EntryMap(delta, entryLimit))
                entries[entry.Key] = entry.Value;
        if (!entries.TryGetValue("stack.xml", out var stack))
            throw new InvalidDataException("A layered frame has no layer stack.");
        byte[] metadata = ReadEntry(stack, MaximumXmlBytes);
        using var xml = new MemoryStream(metadata, writable: false);
        using var reader = System.Xml.XmlReader.Create(xml, new() { DtdProcessing = System.Xml.DtdProcessing.Prohibit });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != "image" || (int?)root.Attribute("w") != width || (int?)root.Attribute("h") != height)
            throw new InvalidDataException("A layered frame has inconsistent canvas dimensions.");
        var layers = root.Descendants("layer").ToArray();
        if (expectedLayers.HasValue && layers.Length != expectedLayers)
            throw new InvalidDataException("The frame layer count differs from the project manifest.");
        ValidateLayerBudget(width, height, layers.Length);
        long decodedBytes = 0;

        // Repackage only the validated layer stack and raster entries. This avoids
        // loading nested timelapse data or feeding the ORA reader unchecked archives.
        return WithScratch(path =>
        {
            using (var output = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var header = output.CreateEntry("stack.xml").Open()) header.Write(metadata);
                var added = new HashSet<string>(StringComparer.Ordinal);
                foreach (var layer in layers)
                {
                    AddLayerEntry((string)layer.Attribute("src"), mask: false);
                    var mask = (string)layer.Attribute(EditorNamespace + "mask");
                    var original = (string)layer.Attribute(EditorNamespace + "unmasked-src");
                    if (mask != null) AddLayerEntry(mask, mask: true);
                    if (original != null) AddLayerEntry(original, mask: false);
                }
                // Optional extensions must not prevent ordinary PNG/mask recovery.
                foreach (var layer in layers)
                {
                    var ink = (string)layer.Attribute(EditorNamespace + "ink");
                    if (ink != null && ink.StartsWith("gmpdt/ink/", StringComparison.Ordinal) &&
                        ink.EndsWith(".ink", StringComparison.Ordinal))
                        AddOptionalEntry(ink, 21, (long)width * height + 20);
                }
                if (root.Attribute(EditorNamespace + "print-profile-name") != null)
                    AddOptionalEntry(Ora.PrintProfileEntry, 132, CmykPrintProfile.MaxBytes);

                void AddOptionalEntry(string name, long minimum, long maximum)
                {
                    if (added.Contains(name) || !entries.TryGetValue(name, out var entry) ||
                        entry.Length < minimum || entry.Length > maximum || entry.Length > MaximumCelBytes - decodedBytes)
                        return;
                    byte[] data;
                    try { data = ReadEntry(entry, maximum); }
                    catch (Exception error) when (error is InvalidDataException or IOException) { return; }
                    // Only ORA's bounded ink and CMYK readers interpret these bytes.
                    decodedBytes += data.LongLength;
                    added.Add(name);
                    using var destination = output.CreateEntry(name, CompressionLevel.NoCompression).Open();
                    destination.Write(data);
                }

                void AddLayerEntry(string name, bool mask)
                {
                    if (name == null || !(name.StartsWith("data/", StringComparison.Ordinal) ||
                        name.StartsWith("gmpdt/masks/", StringComparison.Ordinal)) ||
                        !name.EndsWith(mask ? ".bin" : ".png", StringComparison.Ordinal) ||
                        !entries.TryGetValue(name, out var entry))
                        throw new InvalidDataException("A layered frame references a missing layer image.");
                    if (!added.Add(name)) return;
                    decodedBytes += entry.Length;
                    if (decodedBytes > MaximumCelBytes) throw new InvalidDataException("The frame layers are too large.");
                    byte[] data = ReadEntry(entry, mask ? (long)width * height : (long)width * height * 5 + 32768);
                    if (mask)
                    {
                        if (data.Length != width * height) throw new InvalidDataException("A layer mask has invalid dimensions.");
                    }
                    else CheckPng(data, width, height);
                    using var destination = output.CreateEntry(name, CompressionLevel.NoCompression).Open();
                    destination.Write(data);
                }
            }
            return Ora.Load(path);
        });
    }

    private static T WithScratch<T>(Func<string, T> work)
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-animation-");
        try { return work(Path.Combine(directory.FullName, "frame.ora")); }
        finally { directory.Delete(recursive: true); }
    }

    private static string SiblingTemp(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string destination = Path.GetFullPath(path);
        return Path.Combine(Path.GetDirectoryName(destination)!, ".gmpdt-" + Guid.NewGuid().ToString("N") + ".tmp");
    }
}
