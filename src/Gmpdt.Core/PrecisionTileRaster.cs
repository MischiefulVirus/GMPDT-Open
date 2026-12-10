// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;

namespace PaintClone;

/// <summary>Immutable sparse 16-bit interleaved raster; absent tiles represent all-zero samples.</summary>
internal sealed class PrecisionTileRaster
{
    private const int TileShift = 6;
    private const int TileSide = 1 << TileShift;
    private const int TileMask = TileSide - 1;

    private readonly Dictionary<long, ushort[]> tiles;
    private readonly int columns;

    internal int Width { get; }
    internal int Height { get; }
    internal int Channels { get; }

    private PrecisionTileRaster(int width, int height, int channels, Dictionary<long, ushort[]> tiles)
    {
        Width = width;
        Height = height;
        Channels = channels;
        columns = ((width - 1) >> TileShift) + 1;
        this.tiles = tiles;
    }

    internal static PrecisionTileRaster Blank(int width, int height, int channels)
    {
        ValidateDimensions(width, height, channels);
        return new PrecisionTileRaster(width, height, channels, new());
    }

    internal static PrecisionTileRaster FromInterleaved(int width, int height, int channels, ushort[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ValidateDimensions(width, height, channels);
        long pixels = (long)width * height;
        if (data.Length % channels != 0 || pixels != data.Length / channels)
            throw new ArgumentException("Interleaved samples must match the raster size and channel count.", nameof(data));

        var tiles = new Dictionary<long, ushort[]>();
        int columns = ((width - 1) >> TileShift) + 1;
        int rows = ((height - 1) >> TileShift) + 1;
        for (int ty = 0; ty < rows; ty++)
        {
            int top = ty << TileShift;
            int tileHeight = Math.Min(height - top, TileSide);
            for (int tx = 0; tx < columns; tx++)
            {
                int left = tx << TileShift;
                int rowSamples = Math.Min(width - left, TileSide) * channels;
                ushort[]? tile = null;
                for (int y = 0; y < tileHeight; y++)
                {
                    var row = data.AsSpan(((top + y) * width + left) * channels, rowSamples);
                    if (tile == null)
                    {
                        if (row.IndexOfAnyExcept((ushort)0) < 0) continue;
                        tile = new ushort[rowSamples * tileHeight];
                    }
                    row.CopyTo(tile.AsSpan(y * rowSamples, rowSamples));
                }
                if (tile != null) tiles.Add((long)ty * columns + tx, tile);
            }
        }
        return new PrecisionTileRaster(width, height, channels, tiles);
    }

    internal delegate void FillTile(int left, int top, int width, int height, Span<ushort> samples);

    /// <summary>Build tiles with a single scratch buffer instead of a full interleaved frame.
    /// The callback writes row-major interleaved samples for the supplied rectangle.</summary>
    internal static PrecisionTileRaster FromTiles(int width, int height, int channels, FillTile fill)
    {
        ArgumentNullException.ThrowIfNull(fill);
        ValidateDimensions(width, height, channels);
        var tiles = new Dictionary<long, ushort[]>();
        int columns = ((width - 1) >> TileShift) + 1;
        int rows = ((height - 1) >> TileShift) + 1;
        var scratch = new ushort[Math.Min(width, TileSide) * Math.Min(height, TileSide) * channels];
        for (int ty = 0; ty < rows; ty++)
            for (int tx = 0; tx < columns; tx++)
            {
                int left = tx << TileShift, top = ty << TileShift;
                int w = Math.Min(width - left, TileSide), h = Math.Min(height - top, TileSide);
                var block = scratch.AsSpan(0, w * h * channels);
                block.Clear();
                fill(left, top, w, h, block);
                if (block.IndexOfAnyExcept((ushort)0) >= 0)
                    tiles.Add((long)ty * columns + tx, block.ToArray());
            }
        return new PrecisionTileRaster(width, height, channels, tiles);
    }

    internal ushort Get(int x, int y, int channel)
    {
        Locate(x, y, out long key, out int offset);
        ValidateChannel(channel);
        return tiles.TryGetValue(key, out var tile) ? tile[offset + channel] : (ushort)0;
    }

    internal void CopyPixelTo(int x, int y, Span<ushort> dest)
    {
        Locate(x, y, out long key, out int offset);
        if (dest.Length < Channels)
            throw new ArgumentException("The destination must hold all raster channels.", nameof(dest));
        if (tiles.TryGetValue(key, out var tile)) tile.AsSpan(offset, Channels).CopyTo(dest);
        else dest[..Channels].Clear();
    }

    internal Editor Edit() => new(this);

    internal int SharedTileCount(PrecisionTileRaster other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Width != other.Width || Height != other.Height || Channels != other.Channels) return 0;
        var smaller = tiles.Count <= other.tiles.Count ? tiles : other.tiles;
        var larger = ReferenceEquals(smaller, tiles) ? other.tiles : tiles;
        int count = 0;
        foreach (var entry in smaller)
            if (larger.TryGetValue(entry.Key, out var tile) && ReferenceEquals(tile, entry.Value))
                count++;
        return count;
    }

    internal long CountNewTileBytes(HashSet<object> seen)
    {
        ArgumentNullException.ThrowIfNull(seen);
        long count = 0;
        foreach (var tile in tiles.Values)
            if (seen.Add(tile)) count += (long)tile.Length * sizeof(ushort);
        return count;
    }

    private static void ValidateDimensions(int width, int height, int channels)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (channels is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(channels));
    }

    private void ValidateChannel(int channel)
    {
        if ((uint)channel >= (uint)Channels) throw new ArgumentOutOfRangeException(nameof(channel));
    }

    private void Locate(int x, int y, out long key, out int offset)
    {
        if ((uint)x >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(y));
        key = (long)(y >> TileShift) * columns + (x >> TileShift);
        int tileWidth = SpanAt(Width, x);
        offset = ((y & TileMask) * tileWidth + (x & TileMask)) * Channels;
    }

    private static int SpanAt(int size, int coordinate) => Math.Min(size - (coordinate & ~TileMask), TileSide);

    /// <summary>A session-local writer. Freezes publish owned tiles and do not invalidate the writer.</summary>
    internal sealed class Editor
    {
        private PrecisionTileRaster basis;
        private Dictionary<long, ushort[]>? changes;

        internal Editor(PrecisionTileRaster basis) => this.basis = basis;

        internal ushort Get(int x, int y, int channel)
        {
            basis.Locate(x, y, out long key, out int offset);
            basis.ValidateChannel(channel);
            if (changes != null && changes.TryGetValue(key, out var modified)) return modified[offset + channel];
            return basis.tiles.TryGetValue(key, out var published) ? published[offset + channel] : (ushort)0;
        }

        internal void Set(int x, int y, int channel, ushort value)
        {
            basis.Locate(x, y, out long key, out int offset);
            basis.ValidateChannel(channel);
            if (changes != null && changes.TryGetValue(key, out var modified))
            {
                modified[offset + channel] = value;
                return;
            }
            basis.tiles.TryGetValue(key, out var published);
            ushort previous = published == null ? (ushort)0 : published[offset + channel];
            if (previous == value) return;
            var tile = published == null
                ? new ushort[SpanAt(basis.Width, x) * SpanAt(basis.Height, y) * basis.Channels]
                : (ushort[])published.Clone();
            tile[offset + channel] = value;
            (changes ??= new()).Add(key, tile);
        }

        internal PrecisionTileRaster Freeze()
        {
            if (changes == null) return basis;
            Dictionary<long, ushort[]>? merged = null;
            foreach (var entry in changes)
            {
                basis.tiles.TryGetValue(entry.Key, out var prior);
                bool empty = entry.Value.AsSpan().IndexOfAnyExcept((ushort)0) < 0;
                if (empty ? prior == null : prior != null && entry.Value.AsSpan().SequenceEqual(prior)) continue;
                merged ??= new Dictionary<long, ushort[]>(basis.tiles);
                if (empty) merged.Remove(entry.Key);
                else merged[entry.Key] = entry.Value;
            }
            // Subsequent writes must clone each published tile before editing it again.
            changes = null;
            return merged == null ? basis : basis = new PrecisionTileRaster(basis.Width, basis.Height, basis.Channels, merged);
        }
    }
}
