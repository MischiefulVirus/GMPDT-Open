using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PaintClone
{
    // Storage contains PNG bytes and ZIP metadata only. Rendering and the UI live in EditTimelapse.
    internal sealed class TimelapseFrames
    {
        internal const int MaxSide = 640;
        const int MaxFrames = 480, MaxBytes = 32 * 1024 * 1024;
        const string Prefix = "paintclone/timelapse/";
        readonly List<byte[]> frames = new();
        int bytes;
        public int Count => frames.Count;
        public bool Recording { get; set; } = true;
        public TimeSpan ActiveEditing { get; private set; }

        internal void AddEditingTime(TimeSpan elapsed)
        {
            if (elapsed > TimeSpan.Zero && elapsed <= TimeSpan.FromMinutes(2) &&
                ActiveEditing <= TimeSpan.MaxValue - elapsed) ActiveEditing += elapsed;
        }

        public void Add(byte[] png)
        {
            if (frames.Count > 0 && png.AsSpan().SequenceEqual(frames[^1])) return;
            frames.Add(png);
            bytes += png.Length;
            if (frames.Count <= MaxFrames && bytes <= MaxBytes) return;
            // Keep both ends and thin intermediate frames so older edits remain visible.
            for (int i = frames.Count - 2; i > 0; i -= 2)
            {
                bytes -= frames[i].Length;
                frames.RemoveAt(i);
            }
        }

        public void Write(ZipArchive archive)
        {
            if (ActiveEditing > TimeSpan.Zero)
            {
                using var output = new BinaryWriter(archive.CreateEntry(Prefix + "active-ticks").Open());
                output.Write(ActiveEditing.Ticks);
            }
            if (!Recording)
                archive.CreateEntry(Prefix + "paused").Open().Dispose();
            for (int i = 0; i < frames.Count; i++)
            {
                using var output = archive.CreateEntry(Prefix + i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) +
                    ".png", CompressionLevel.NoCompression).Open();
                output.Write(frames[i]);
            }
        }

        public void Read(ZipArchive archive)
        {
            var duration = archive.GetEntry(Prefix + "active-ticks");
            if (duration?.Length == sizeof(long))
            {
                try
                {
                    using var input = new BinaryReader(duration.Open());
                    long ticks = input.ReadInt64();
                    if (ticks > 0) ActiveEditing = TimeSpan.FromTicks(ticks);
                }
                catch (IOException) { }
            }
            Recording = archive.GetEntry(Prefix + "paused") == null;
            for (int i = 0; i < MaxFrames; i++)
            {
                var entry = archive.GetEntry(Prefix + i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + ".png");
                if (entry == null || entry.Length is < 24 or > 2_000_000 || bytes + entry.Length > MaxBytes) break;
                try
                {
                    var png = new byte[(int)entry.Length];
                    using var input = entry.Open();
                    input.ReadExactly(png);
                    if (IsSmallPng(png)) Add(png);
                }
                catch (IOException) { }
            }
        }

        static bool IsSmallPng(byte[] png) =>
            png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
            png.AsSpan(12, 4).SequenceEqual("IHDR"u8) &&
            BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)) is > 0 and <= MaxSide &&
            BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)) is > 0 and <= MaxSide;

        public byte[][] Snapshot() => frames.ToArray();

    }
}
