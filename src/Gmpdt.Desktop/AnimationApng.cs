// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace PaintClone;

public sealed partial class AnimationTimeline
{
    /// <summary>Exports complete RGBA frames with exact millisecond timing and infinite looping.</summary>
    public static void ExportApng(string path, AnimationTimeline timeline, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        if (timeline.Count == 0) throw new InvalidOperationException("Create at least one frame.");
        cancellationToken.ThrowIfCancellationRequested();
        string temporary = SiblingTemp(path);
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int width = timeline[0].Image.Width, height = timeline[0].Image.Height;
                output.Write(PngSignature);
                Span<byte> header = stackalloc byte[13];
                header.Clear();
                Put(header, width);
                Put(header[4..], height);
                header[8] = 8;
                header[9] = 6; // PNG RGBA, non-interlaced
                WriteChunk(output, "IHDR"u8, header);

                Span<byte> animation = stackalloc byte[8];
                Put(animation, timeline.Count);
                Put(animation[4..], 0); // Infinite loop.
                WriteChunk(output, "acTL"u8, animation);
                var row = new byte[1 + width * 4];
                int sequence = 0;
                Span<byte> control = stackalloc byte[26];
                for (int index = 0; index < timeline.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var frame = timeline[index];
                    control.Clear();
                    Put(control, sequence++);
                    Put(control[4..], width);
                    Put(control[8..], height);
                    BinaryPrimitives.WriteUInt16BigEndian(control[20..], (ushort)frame.Delay);
                    BinaryPrimitives.WriteUInt16BigEndian(control[22..], 1000);
                    // No disposal, SOURCE blend, origin (0,0): every frame is self-contained.
                    WriteChunk(output, "fcTL"u8, control);
                    using var chunks = new ApngChunks(output, index == 0, sequence);
                    using (var zlib = new ZLibStream(chunks, CompressionLevel.Fastest, leaveOpen: true))
                    {
                        int[] pixels = Px.Get(frame.Image);
                        for (int y = 0; y < height; y++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            int source = y * width;
                            int destination = 1; // PNG filter None.
                            for (int x = 0; x < width; x++)
                            {
                                int pixel = pixels[source++];
                                row[destination++] = (byte)(pixel >>> 16);
                                row[destination++] = (byte)(pixel >>> 8);
                                row[destination++] = (byte)pixel;
                                row[destination++] = (byte)(pixel >>> 24);
                            }
                            zlib.Write(row);
                        }
                    }
                    chunks.Flush();
                    sequence = chunks.Sequence;
                }
                WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, Path.GetFullPath(path), overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static void Put(Span<byte> bytes, int value) => BinaryPrimitives.WriteInt32BigEndian(bytes, value);
    private static readonly uint[] PngCrcTable = MakePngCrcTable();

    private static uint[] MakePngCrcTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint remainder = index;
            for (int bit = 0; bit < 8; bit++)
                remainder = (remainder & 1) == 0 ? remainder >> 1 : (remainder >> 1) ^ 0xedb88320;
            table[index] = remainder;
        }
        return table;
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> field = stackalloc byte[4];
        Put(field, data.Length);
        output.Write(field);
        output.Write(type);
        output.Write(data);

        BinaryPrimitives.WriteUInt32BigEndian(field, PngChunkCrc(type, data));
        output.Write(field);
    }

    private static uint PngChunkCrc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in type) crc = PngCrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        foreach (byte value in data) crc = PngCrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        return ~crc;
    }

    private sealed class ApngChunks(Stream output, bool first, int sequence) : Stream
    {
        private readonly byte[] buffer = new byte[64 * 1024];
        private readonly int offset = first ? 0 : 4;
        private int length;
        public int Sequence { get; private set; } = sequence;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(ReadOnlySpan<byte> source)
        {
            while (!source.IsEmpty)
            {
                int count = Math.Min(source.Length, buffer.Length - length - offset);
                source[..count].CopyTo(buffer.AsSpan(offset + length));
                length += count;
                source = source[count..];
                if (length + offset == buffer.Length) Flush();
            }
        }

        public override void Write(byte[] source, int start, int count) => Write(source.AsSpan(start, count));

        public override void Flush()
        {
            if (length == 0) return;
            if (!first) Put(buffer, Sequence++);
            WriteChunk(output, first ? "IDAT"u8 : "fdAT"u8, buffer.AsSpan(0, length + offset));
            length = 0;
        }

        public override int Read(byte[] destination, int start, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
