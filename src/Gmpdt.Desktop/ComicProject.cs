// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace PaintClone;

internal static class ComicProject
{
    internal const int MaximumPages = 128;
    private const int MaximumPageSide = 16384;
    private const int MaximumManifestBytes = 128 * 1024;
    private const int MaximumPageBytes = 128 * 1024 * 1024;
    private const long MaximumTotalBytes = 512L * 1024 * 1024;
    private const long MaximumPageLayerPixels = 40_000_000;
    private const int MaximumPageLayers = 128;
    private const long MaximumProjectLayerPixels = 96_000_000;

    private sealed record Page(string Name, int Width, int Height, int Layers, ComicPressLayout PressLayout = null);
    private sealed record Manifest(int Version, Page[] Pages);

    internal static void Save(string path, IReadOnlyList<Document> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var manifest = new Manifest(1, pages.Select(p => new Page(p.Name, p.W, p.H, p.Layers.Count, ComicPressLayout.Find(p))).ToArray());
        Validate(manifest);
        var destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".gmpdt-comic-{Guid.NewGuid():N}.tmp");
        var scratch = Directory.CreateTempSubdirectory("gmpdt-comic-");
        try
        {
            string pagePath = Path.Combine(scratch.FullName, "page.ora");
            long totalBytes = 0;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var metadata = JsonSerializer.SerializeToUtf8Bytes(manifest);
                if (metadata.Length > MaximumManifestBytes) throw new InvalidDataException("The page list is too large.");
                using (var entry = zip.CreateEntry("comic.json").Open()) entry.Write(metadata);
                for (int i = 0; i < pages.Count; i++)
                {
                    Ora.Save(pages[i], pagePath, includeTimelapse: false);
                    using var input = File.OpenRead(pagePath);
                    totalBytes += input.Length;
                    if (input.Length > MaximumPageBytes || totalBytes > MaximumTotalBytes - MaximumManifestBytes - 128 * 1024)
                        throw new InvalidDataException("The comic project exceeds its file size limit.");
                    using var output = zip.CreateEntry(PageName(i), CompressionLevel.NoCompression).Open();
                    input.CopyTo(output);
                }
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
            scratch.Delete(recursive: true);
        }
    }

    internal static IReadOnlyList<Document> Load(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > MaximumTotalBytes) throw new InvalidDataException("The comic project is too large.");
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaximumPages + 1) throw new InvalidDataException("Too many comic project entries.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
            if (!entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("Duplicate comic project entries.");
        if (!entries.TryGetValue("comic.json", out var metadata))
            throw new InvalidDataException("The comic project manifest is missing.");
        var manifest = JsonSerializer.Deserialize<Manifest>(ReadEntry(metadata, MaximumManifestBytes));
        Validate(manifest);
        if (entries.Count != manifest.Pages.Length + 1 || entries.Values.Sum(entry => entry.Length) > MaximumTotalBytes)
            throw new InvalidDataException("The comic project entry count or decoded size is invalid.");

        var pages = new List<Document>(manifest.Pages.Length);
        try
        {
            for (int i = 0; i < manifest.Pages.Length; i++)
            {
                if (!entries.TryGetValue(PageName(i), out var entry))
                    throw new InvalidDataException($"Comic page {i + 1} is missing.");
                var page = manifest.Pages[i];
                // Reuse the bounded canvas/PNG/mask validation used by layered animation projects.
                var document = AnimationTimeline.DecodeCel(ReadEntry(entry, MaximumPageBytes), page.Width, page.Height,
                    expectedLayers: page.Layers);
                pages.Add(document);
                document.Name = page.Name;
                if (page.PressLayout is { } print) ComicPressLayout.Set(document, print);
            }
            return pages;
        }
        catch
        {
            foreach (var page in pages) page.Dispose();
            throw;
        }
    }

    private static void Validate(Manifest manifest)
    {
        if (manifest?.Version != 1 || manifest.Pages == null || manifest.Pages.Length is < 1 or > MaximumPages)
            throw new InvalidDataException($"Comic projects must contain 1 to {MaximumPages} pages.");
        long totalLayerPixels = 0;
        foreach (var page in manifest.Pages)
        {
            if (page?.Name == null || page.Name.Length > 512 ||
                page.Width is < 1 or > MaximumPageSide || page.Height is < 1 or > MaximumPageSide ||
                page.Layers is < 1 or > MaximumPageLayers)
                throw new InvalidDataException("Comic page metadata is invalid.");
            if (page.PressLayout is { } print && (!print.IsValid() || print.Width != page.Width || print.Height != page.Height))
                throw new InvalidDataException("The comic print layout does not match the page.");
            long layerPixels = (long)page.Width * page.Height * page.Layers;
            totalLayerPixels += layerPixels;
            if (layerPixels > MaximumPageLayerPixels || totalLayerPixels > MaximumProjectLayerPixels)
                throw new InvalidDataException("Too many layered pixels for one comic project. Reduce the page count or canvas size.");
        }
    }

    private static string PageName(int index) => FormattableString.Invariant($"pages/{index + 1:000}.ora");

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length < 0 || entry.Length > limit)
            throw new InvalidDataException("A comic project entry is too large.");
        using var input = entry.Open();
        var data = new byte[(int)entry.Length];
        input.ReadExactly(data);
        if (input.ReadByte() != -1) throw new InvalidDataException("A comic project entry exceeds its declared size.");
        return data;
    }
}
