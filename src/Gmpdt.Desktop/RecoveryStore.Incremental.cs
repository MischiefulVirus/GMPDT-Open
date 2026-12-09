// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace PaintClone;

internal sealed partial class RecoveryStore
{
    private const string DeltaSuffix = ".delta";
    private const string BaseMarker = "gmpdt/recovery/base";
    private const string DeltaMarker = "gmpdt/recovery/delta";
    private const long MaxDeltaBytes = MaxCopyBytes / 2;
    private static readonly XNamespace OraExtension = "urn:paintclone:openraster";
    private static readonly ConditionalWeakTable<object, ResourceVersion> Versions = new();
    private static long nextResourceVersion;

    private sealed record ResourceVersion(long Number);
    internal record LayerStamp(long Identity, long Pixels, long Mask, bool MaskEnabled);
    internal sealed record FrameStamp(int Width, int Height, long Profile, LayerStamp[] Layers);
    internal sealed record BaseRevision(Guid Generation, FrameStamp Frame);

    internal static FrameStamp GetFrameStamp(Document document)
    {
        var snapshot = document.Hist[document.HI];
        return new FrameStamp(snapshot.W, snapshot.H, Version(snapshot.PrintProfile),
            snapshot.Ls.Select(layer => new LayerStamp(layer.EditIdentity, Version((object)layer.Ink ?? layer.Img),
                Version(layer.RasterMask), layer.RasterMask != null && layer.RasterMaskEnabled)).ToArray());
    }

    private static long Version(object value) => value == null ? 0 : Versions.GetValue(value,
        _ => new ResourceVersion(Interlocked.Increment(ref nextResourceVersion))).Number;

    internal BaseRevision SaveIncremental(Document copy, string fileName, FrameStamp frame, BaseRevision baseline)
    {
        var path = Resolve(fileName);
        ValidateBudget(copy.W, copy.H, copy.Layers.Count);
        using var guard = Lock();
        string deltaPath = path + DeltaSuffix;
        if (File.Exists(path)) CheckOrdinaryFile(path);
        if (File.Exists(deltaPath)) CheckOrdinaryFile(deltaPath);

        string temp = Path.Combine(directory, Prefix + Guid.NewGuid().ToString("N") + TempSuffix);
        try
        {
            var changed = ChangedResources(frame, baseline?.Frame);
            if (changed != null && changed.Count(change => change) * 2 <= changed.Length &&
                TryReadGeneration(path, out Guid existing) && existing == baseline.Generation)
            {
                byte[] marker = new byte[16 + changed.Length];
                existing.TryWriteBytes(marker);
                for (int i = 0; i < changed.Length; i++) marker[16 + i] = changed[i] ? (byte)1 : (byte)0;
                Ora.WriteRecoveryArchive(copy, temp, DeltaMarker, marker, changed);
                long candidate = new FileInfo(temp).Length, baseBytes = new FileInfo(path).Length;
                if (candidate <= MaxDeltaBytes && candidate < baseBytes / 2 && candidate <= MaxCopyBytes - baseBytes)
                {
                    SyncRecoveryFile(temp);
                    PrepareCheckpointCommit(fileName);
                    File.Move(temp, deltaPath, overwrite: true);
                    FinishCheckpointCommit(fileName);
                    return baseline;
                }
            }

            Guid generation = Guid.NewGuid();
            Ora.WriteRecoveryArchive(copy, temp, BaseMarker, generation.ToByteArray(), changedLayers: null);
            long bytes = new FileInfo(temp).Length;
            if (bytes > MaxCopyBytes)
                throw new InvalidDataException("The recovery copy is over 64 MiB. Save this image normally instead.");
            SyncRecoveryFile(temp);
            PrepareCheckpointCommit(fileName);
            // If a crash happens before the old delta is removed, its generation no longer matches.
            File.Move(temp, path, overwrite: true);
            TryDeleteOrdinary(deltaPath);
            FinishCheckpointCommit(fileName);
            return new BaseRevision(generation, frame);
        }
        finally { TryDeleteOrdinary(temp); }
    }

    private static bool[] ChangedResources(FrameStamp frame, FrameStamp baseline)
    {
        if (baseline == null || frame.Width != baseline.Width || frame.Height != baseline.Height ||
            frame.Profile != baseline.Profile || frame.Layers.Length != baseline.Layers.Length)
            return null;
        var changed = new bool[frame.Layers.Length];
        for (int i = 0; i < changed.Length; i++)
        {
            if (frame.Layers[i].Identity != baseline.Layers[i].Identity) return null;
            changed[i] = frame.Layers[i] != baseline.Layers[i];
        }
        return changed;
    }

    private static void SyncRecoveryFile(string path)
    {
        using var saved = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        saved.Flush(flushToDisk: true);
    }

    private static bool TryReadGeneration(string path, out Guid generation)
    {
        generation = default;
        if (!File.Exists(path)) return false;
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length <= 0 || input.Length > MaxCopyBytes) return false;
            using var archive = new ZipArchive(input, ZipArchiveMode.Read);
            return TryReadGeneration(archive, out generation);
        }
        catch (Exception error) when (error is IOException or InvalidDataException) { return false; }
    }

    private static bool TryReadGeneration(ZipArchive archive, out Guid generation)
    {
        generation = default;
        var entry = archive.GetEntry(BaseMarker);
        if (entry?.Length != 16) return false;
        Span<byte> bytes = stackalloc byte[16];
        using var input = entry.Open();
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) return false;
        generation = new Guid(bytes);
        return generation != Guid.Empty;
    }

    private static bool DeltaFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or FormatException or
        ArgumentException or OverflowException or System.Runtime.InteropServices.ExternalException;

    private static byte[] TryReadDelta(string path, byte[] basis, int width, int height, int layerCount)
    {
        string deltaPath = path + DeltaSuffix;
        if (!File.Exists(deltaPath)) return null;
        try
        {
            using var archive = new ZipArchive(new MemoryStream(basis, writable: false), ZipArchiveMode.Read);
            if (!TryReadGeneration(archive, out Guid generation)) return null;

            CheckOrdinaryFile(deltaPath);
            long cap = Math.Min(MaxDeltaBytes, MaxCopyBytes - basis.LongLength);
            byte[] bytes = ReadRecoveryBytes(deltaPath, cap);
            using var overlay = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            const int maxEntries = MaxLayers * AnimationTimeline.MaxOraLayersPerEntryBudget + AnimationTimeline.MaxOraSharedEntries;
            if (overlay.Entries.Count > maxEntries) return null;
            var entries = overlay.Entries.ToDictionary(entry => entry.FullName, StringComparer.Ordinal);
            if (!entries.TryGetValue(DeltaMarker, out var marker) || marker.Length != 16 + layerCount) return null;
            Span<byte> flags = stackalloc byte[16 + layerCount];
            using (var input = marker.Open())
            {
                input.ReadExactly(flags);
                if (input.ReadByte() != -1) return null;
            }
            if (new Guid(flags[..16]) != generation) return null;

            var stack = ReadRecoveryStack(overlay, out int nextWidth, out int nextHeight, out int nextCount);
            if (nextWidth != width || nextHeight != height || nextCount != layerCount) return null;
            var expected = new HashSet<string>(StringComparer.Ordinal) { "mimetype", "stack.xml", DeltaMarker };
            int index = layerCount - 1;
            foreach (var layer in stack.Descendants("layer"))
            {
                byte changed = flags[16 + index--];
                if (changed > 1) return null;
                if (changed == 0) continue;
                if (!Expect("src", null) || !Expect("mask", OraExtension) || !Expect("unmasked-src", OraExtension) ||
                    !Expect("ink", OraExtension)) return null;

                bool Expect(string attribute, XNamespace ns)
                {
                    var value = (string)layer.Attribute(ns == null ? attribute : ns + attribute);
                    return value == null ? ns != null : expected.Add(value) && entries.ContainsKey(value);
                }
            }
            return expected.SetEquals(entries.Keys) ? bytes : null;
        }
        catch (Exception error) when (DeltaFailure(error)) { return null; }
    }
}
