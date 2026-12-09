// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaintClone;

internal sealed partial class HighDepthProject
{
    public enum Blend { Normal, Multiply, Screen, Overlay, Darken, Lighten }
    internal sealed record Layer(string Name, HighDepthPng Image, bool Visible = true,
        ushort Opacity = ushort.MaxValue, Blend Mode = Blend.Normal,
        PrecisionTileRaster? Mask = null, bool MaskEnabled = true, bool Clipped = false)
    {
        internal bool HasEnabledMask => MaskEnabled && Mask != null;
    }

    private const int MaxLayers = 12;
    private const int MaxTotalPixels = 16_777_216;
    private const int MaxEncodedImageBytes = 96 * 1024 * 1024;
    private const long MaxZipBytes = 160L * 1024 * 1024;
    private const string ManifestName = "gmpdt-precision.json";
    private readonly Layer[] layers;

    internal int Count => layers.Length;
    internal bool LinearLight { get; }
    internal bool CanUseLinearLight => layers[0].Image.SupportsLinearSrgb;
    internal int Width => layers[0].Image.Width;
    internal int Height => layers[0].Image.Height;
    internal Layer this[int index] => layers[index];

    internal HighDepthProject(HighDepthPng image, string name) : this(new[] { new Layer(CheckName(name), image) }) { }
    private HighDepthProject(Layer[] layers, bool linearLight = false)
    {
        this.layers = layers;
        CheckBudget(Width, Height, Count, layers.Count(layer => layer.Mask != null));
        LinearLight = linearLight;
        if (linearLight && !CanUseLinearLight)
            throw new ArgumentException("Linear sRGB is unavailable for this color profile or encoding.");
    }

    internal HighDepthProject WithLinearLight(bool enabled) => enabled == LinearLight ? this : new(layers, enabled);

    internal HighDepthProject Add(HighDepthPng image, string name)
    {
        CheckImage(image, Count + 1);
        return new HighDepthProject(layers.Append(new Layer(CheckName(name), image)).ToArray(), LinearLight);
    }

    internal HighDepthProject Remove(int index)
    {
        if (Count == 1) throw new ArgumentException("Keep at least one layer in the precision project.");
        _ = layers[index];
        return new HighDepthProject(layers.Where((_, i) => i != index).ToArray(), LinearLight);
    }

    internal HighDepthProject Move(int index, int destination)
    {
        if (index == destination) return this;
        var copy = layers.ToArray();
        var layer = copy[index];
        if (index < destination) Array.Copy(copy, index + 1, copy, index, destination - index);
        else Array.Copy(copy, destination, copy, destination + 1, index - destination);
        copy[destination] = layer;
        return new HighDepthProject(copy, LinearLight);
    }

    internal HighDepthProject Update(int index, Layer layer)
    {
        if (!Enum.IsDefined(layer.Mode)) throw new ArgumentException("Unsupported precision blend mode.");
        CheckImage(layer.Image, Count);
        CheckMask(layer.Mask, Width, Height);
        var copy = layers.ToArray();
        copy[index] = layer with { Name = CheckName(layer.Name) };
        return new HighDepthProject(copy, LinearLight);
    }

    internal HighDepthProject ReplaceImage(int index, HighDepthPng image)
    {
        var layer = layers[index];
        CheckMask(layer.Mask, image.Width, image.Height);
        return Count == 1 ? new HighDepthProject(new[] { layer with { Image = image } }, LinearLight)
            : Update(index, layer with { Image = image });
    }

    internal HighDepthProject TransformSingleLayer(Action<HighDepthPng> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        if (Count != 1) throw new InvalidOperationException("Precision geometry requires a single layer.");
        return TransformCanvas(transform);
    }

    internal HighDepthProject TransformCanvas(Action<HighDepthPng> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        var transformed = new Layer[Count];
        for (int i = 0; i < Count; i++)
        {
            var layer = layers[i];
            var image = layer.Image.Snapshot();
            transform(image);
            var mask = layer.Mask is { } original ? HighDepthPng.TransformMaskRaster(original, transform) : null;
            CheckMask(mask, image.Width, image.Height);
            if (i > 0 && (image.Width != transformed[0].Image.Width || image.Height != transformed[0].Image.Height))
                throw new ArgumentException("A precision transform must produce the same canvas dimensions for every layer.", nameof(transform));
            transformed[i] = layer with { Image = image, Mask = mask };
        }
        return new HighDepthProject(transformed, LinearLight);
    }

    internal HighDepthProject UpdateMask(int index, PrecisionTileRaster? mask, bool enabled = true)
    {
        var layer = layers[index];
        CheckMask(mask, Width, Height);
        if (mask == null) enabled = true;
        return ReferenceEquals(mask, layer.Mask) && enabled == layer.MaskEnabled
            ? this : Update(index, layer with { Mask = mask, MaskEnabled = enabled });
    }

    internal HighDepthProject SetClipping(int index, bool clipped)
    {
        var layer = layers[index];
        return layer.Clipped == clipped ? this : Update(index, layer with { Clipped = clipped });
    }

    internal Layer[] PreviewLayers(int activeIndex, HighDepthPng? overrideImage, PrecisionTileRaster? overrideMask = null)
    {
        if (overrideImage == null && overrideMask == null) return layers;
        CheckMask(overrideMask, Width, Height);
        var copy = layers.ToArray();
        var layer = copy[activeIndex];
        copy[activeIndex] = layer with { Image = overrideImage ?? layer.Image, Mask = overrideMask ?? layer.Mask };
        return copy;
    }

    internal long CountNewTileBytes(HashSet<object> seen)
    {
        long bytes = 0;
        foreach (var layer in layers)
        {
            bytes += layer.Image.CountNewTileBytes(seen);
            if (layer.Mask is { } mask) bytes += mask.CountNewTileBytes(seen);
        }
        return bytes;
    }

    internal HighDepthPng Composite() => HighDepthPng.Composite(layers, LinearLight);

    private static string CheckName(string? name)
    {
        string result = name?.Trim() ?? "";
        if (result.Length is 0 or > 160 || result.Any(char.IsControl))
            throw new ArgumentException("Precision layer names must contain 1–160 printable characters.");
        return result;
    }

    private void CheckImage(HighDepthPng image, int count)
    {
        CheckBudget(Width, Height, count, 0);
        if (Width != image.Width || Height != image.Height)
            throw new ArgumentException("A precision layer must match the project’s pixel dimensions.");
        if (!layers[0].Image.SameColorEncoding(image))
            throw new ArgumentException("A precision layer must match the project’s channel family and color metadata.");
    }

    private static void CheckMask(PrecisionTileRaster? mask, int width, int height)
    {
        if (mask != null && (mask.Channels != 1 || mask.Width != width || mask.Height != height))
            throw new ArgumentException("A precision mask must have one channel and match its layer dimensions.", nameof(mask));
    }

    private static void CheckBudget(int width, int height, int count, int masks)
    {
        if (count is < 1 or > MaxLayers || masks < 0 || masks > count ||
            (long)width * height * (count + masks) > MaxTotalPixels)
            throw new ArgumentException("This precision project exceeds its layer or pixel limit, including masks.");
    }

    public sealed record LayerInfo(string Name, bool Visible, ushort Opacity, Blend Mode = Blend.Normal,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HasMask = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool MaskDisabled = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Clipped = false);
    public sealed record Manifest(int Version, LayerInfo[] Layers, bool LinearLight = false);

    internal void Write(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        using var capped = new CappedArchiveStream(destination);
        using var zip = new ZipArchive(capped, ZipArchiveMode.Create, leaveOpen: true);
        // Older readers don't understand clipping and must not flatten these layers
        // as ordinary source-over. Version 3 deliberately fails closed in those readers.
        int version = layers.Any(layer => layer.Clipped) ? 3 : LinearLight || layers.Any(layer => layer.Mask != null) ? 2 : 1;
        var manifest = new Manifest(version,
            layers.Select(layer => new LayerInfo(layer.Name, layer.Visible, layer.Opacity, layer.Mode,
                layer.Mask != null, layer.Mask != null && !layer.MaskEnabled, layer.Clipped)).ToArray(), LinearLight);
        using (var info = zip.CreateEntry(ManifestName).Open()) JsonSerializer.Serialize(info, manifest);
        for (int i = 0; i < Count; i++)
        {
            using (var entry = zip.CreateEntry($"layer-{i}.png", CompressionLevel.NoCompression).Open())
                layers[i].Image.Write(entry);
            if (layers[i].Mask is { } mask)
            {
                using var entry = zip.CreateEntry($"mask-{i}.png", CompressionLevel.NoCompression).Open();
                HighDepthPng.FromMaskRaster(mask).Write(entry);
            }
        }
    }

    internal static HighDepthProject Read(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek || source.Length - source.Position > MaxZipBytes)
            throw new InvalidDataException("This precision project exceeds its archive size limit.");
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is < 2 or > MaxLayers * 2 + 1 ||
            archive.Entries.Select(e => e.FullName).Distinct(StringComparer.Ordinal).Count() != archive.Entries.Count)
            throw new InvalidDataException("Unexpected or duplicated precision project entries.");
        var manifestEntry = archive.GetEntry(ManifestName);
        if (manifestEntry == null || manifestEntry.Length is < 1 or > 16 * 1024)
            throw new InvalidDataException("Invalid precision project manifest.");
        Manifest? info;
        try
        {
            long manifestBytes = 0;
            using var stream = ReadEntry(manifestEntry, 16 * 1024, ref manifestBytes, minimum: 1);
            info = JsonSerializer.Deserialize<Manifest>(stream);
        }
        catch (JsonException error) { throw new InvalidDataException("Cannot read precision project manifest.", error); }
        if (info is not { Version: 1 or 2 or 3, Layers.Length: >= 1 and <= MaxLayers } ||
            info.Layers.Any(l => l == null || string.IsNullOrWhiteSpace(l.Name) || l.MaskDisabled && !l.HasMask))
            throw new InvalidDataException("Unsupported precision project layer manifest.");

        if (info.Version < 3 && info.Layers.Any(l => l.Clipped))
            throw new InvalidDataException("Precision layer clipping requires project version 3.");
        int masks = info.Layers.Count(l => l.HasMask);
        if ((info.Version == 1 && masks != 0) || info.Layers.Length + masks + 1 != archive.Entries.Count)
            throw new InvalidDataException("Unexpected precision mask entries.");
        HighDepthProject? result = null;
        long total = manifestEntry.Length;
        try
        {
            for (int i = 0; i < info.Layers.Length; i++)
            {
                using var imageStream = ReadEntry(archive.GetEntry($"layer-{i}.png"), MaxEncodedImageBytes, ref total);
                var layer = info.Layers[i];
                var image = HighDepthPng.Read(imageStream);
                if (i == 0) CheckBudget(image.Width, image.Height, info.Layers.Length, masks);
                result = result == null ? new HighDepthProject(image, layer.Name) : result.Add(image, layer.Name);
                PrecisionTileRaster? mask = null;
                if (layer.HasMask)
                {
                    // The maximum additionally caps decoded ZIP entry sizes for masks independently of PNG's chunk limits.
                    long maskLimit = Math.Min(MaxEncodedImageBytes, 2L * image.Width * image.Height + 4L * 1024 * 1024);
                    using var maskStream = ReadEntry(archive.GetEntry($"mask-{i}.png"), maskLimit, ref total);
                    mask = HighDepthPng.ReadMaskRaster(maskStream, image.Width, image.Height);
                }
                result = result.Update(i, new Layer(layer.Name, image, layer.Visible, layer.Opacity, layer.Mode,
                    mask, !layer.MaskDisabled, layer.Clipped));
            }
            return result!.WithLinearLight(info.LinearLight);
        }
        catch (ArgumentException error) { throw new InvalidDataException("Invalid precision project layer or mask.", error); }
    }

    private static MemoryStream ReadEntry(ZipArchiveEntry? entry, long maximum, ref long total, int minimum = 8)
    {
        if (entry == null || entry.Length < minimum || entry.Length > maximum || entry.Length > MaxZipBytes - total)
            throw new InvalidDataException("Unexpected precision project entry size.");
        total += entry.Length;
        var destination = new MemoryStream((int)entry.Length);
        try
        {
            using var source = entry.Open();
            byte[] buffer = new byte[64 * 1024];
            long remaining = entry.Length;
            while (remaining > 0)
            {
                int size = (int)Math.Min(remaining, buffer.Length);
                source.ReadExactly(buffer.AsSpan(0, size));
                destination.Write(buffer, 0, size);
                remaining -= size;
            }
            if (source.ReadByte() != -1) throw new InvalidDataException("A precision entry exceeded its declared length.");
            destination.Position = 0;
            return destination;
        }
        catch
        {
            destination.Dispose();
            throw;
        }
    }

    // Counting a forward-only ZIP stream includes its directory and prevents even
    // scratch files from growing beyond the readable archive bound.
    private sealed class CappedArchiveStream(Stream destination) : Stream
    {
        private long written;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => destination.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => written; set => throw new NotSupportedException(); }
        public override void Flush() => destination.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length > MaxZipBytes - written)
                throw new InvalidDataException("This precision project exceeds its archive size limit.");
            destination.Write(bytes);
            written += bytes.Length;
        }
    }

    internal void SaveNewFile(string path)
    {
        string destination = Path.GetFullPath(path);
        string staged = Path.Combine(Path.GetDirectoryName(destination)!, ".gmpdt-precision-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { created = true; Write(stream); }
            File.Move(staged, destination, overwrite: false);
            created = false;
        }
        finally
        {
            if (created)
                try { File.Delete(staged); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }
}
