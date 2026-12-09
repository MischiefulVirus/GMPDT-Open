// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace PaintClone;

internal sealed class HighDepthProject
{
    public enum Blend { Normal, Multiply, Screen, Overlay, Darken, Lighten }
    internal sealed record Layer(string Name, HighDepthPng Image, bool Visible = true,
        ushort Opacity = ushort.MaxValue, Blend Mode = Blend.Normal);

    private const int MaxLayers = 12;
    private const int MaxTotalPixels = 16_777_216;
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
        var copy = layers.ToArray();
        copy[index] = layer with { Name = CheckName(layer.Name) };
        return new HighDepthProject(copy, LinearLight);
    }

    internal HighDepthProject ReplaceImage(int index, HighDepthPng image) =>
        Count == 1 ? new HighDepthProject(new[] { layers[0] with { Image = image } }, LinearLight)
            : Update(index, layers[index] with { Image = image });

    internal Layer[] PreviewLayers(int activeIndex, HighDepthPng? overrideImage)
    {
        if (overrideImage == null) return layers;
        var copy = layers.ToArray();
        copy[activeIndex] = copy[activeIndex] with { Image = overrideImage };
        return copy;
    }

    internal long CountNewTileBytes(HashSet<object> seen)
    {
        long bytes = 0;
        foreach (var layer in layers) bytes += layer.Image.CountNewTileBytes(seen);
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
        if (count > MaxLayers || (long)Width * Height * count > MaxTotalPixels)
            throw new ArgumentException("This precision project exceeds its layer or pixel limit.");
        if (Width != image.Width || Height != image.Height)
            throw new ArgumentException("A precision layer must match the project’s pixel dimensions.");
        if (!layers[0].Image.SameColorEncoding(image))
            throw new ArgumentException("A precision layer must match the project’s channel family and color metadata.");
    }

    public sealed record LayerInfo(string Name, bool Visible, ushort Opacity, Blend Mode = Blend.Normal);
    public sealed record Manifest(int Version, LayerInfo[] Layers, bool LinearLight = false);

    internal void Write(Stream destination)
    {
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        var manifest = new Manifest(1, layers.Select(layer => new LayerInfo(layer.Name, layer.Visible, layer.Opacity, layer.Mode)).ToArray(), LinearLight);
        using (var info = zip.CreateEntry(ManifestName).Open()) JsonSerializer.Serialize(info, manifest);
        for (int i = 0; i < Count; i++)
            using (var entry = zip.CreateEntry($"layer-{i}.png", CompressionLevel.NoCompression).Open())
                layers[i].Image.Write(entry);
    }

    internal static HighDepthProject Read(Stream source)
    {
        if (!source.CanSeek || source.Length - source.Position > MaxZipBytes)
            throw new InvalidDataException("This precision project exceeds its archive size limit.");
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is < 2 or > MaxLayers + 1 ||
            archive.Entries.Select(e => e.FullName).Distinct(StringComparer.Ordinal).Count() != archive.Entries.Count)
            throw new InvalidDataException("Unexpected or duplicated precision project entries.");
        var manifestEntry = archive.GetEntry(ManifestName);
        if (manifestEntry == null || manifestEntry.Length is < 1 or > 16 * 1024)
            throw new InvalidDataException("Invalid precision project manifest.");
        Manifest? info;
        try { using var stream = manifestEntry.Open(); info = JsonSerializer.Deserialize<Manifest>(stream); }
        catch (JsonException error) { throw new InvalidDataException("Cannot read precision project manifest.", error); }
        if (info is not { Version: 1, Layers.Length: >= 1 and <= MaxLayers } ||
            info.Layers.Length + 1 != archive.Entries.Count || info.Layers.Any(l => l == null || string.IsNullOrWhiteSpace(l.Name)))
            throw new InvalidDataException("Unsupported precision project layer manifest.");
        HighDepthProject? result = null;
        long total = 0;
        for (int i = 0; i < info.Layers.Length; i++)
        {
            var entry = archive.GetEntry($"layer-{i}.png");
            if (entry == null || entry.Length is < 8 or > 96 * 1024 * 1024 || (total += entry.Length) > MaxZipBytes)
                throw new InvalidDataException("Unexpected precision project layer size.");
            using var imageStream = new MemoryStream((int)entry.Length);
            using (var entryStream = entry.Open())
            {
                byte[] buffer = new byte[64 * 1024];
                long remaining = entry.Length;
                while (remaining > 0)
                {
                    int size = (int)Math.Min(remaining, buffer.Length);
                    entryStream.ReadExactly(buffer.AsSpan(0, size));
                    imageStream.Write(buffer, 0, size);
                    remaining -= size;
                }
                if (entryStream.ReadByte() != -1)
                    throw new InvalidDataException("Precision project layer exceeded its declared length.");
            }
            imageStream.Position = 0;
            var layer = info.Layers[i];
            var image = HighDepthPng.Read(imageStream);
            result = result == null ? new HighDepthProject(image, layer.Name) : result.Add(image, layer.Name);
            result = result.Update(i, new Layer(layer.Name, image, layer.Visible, layer.Opacity, layer.Mode));
        }
        return result!.WithLinearLight(info.LinearLight);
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
