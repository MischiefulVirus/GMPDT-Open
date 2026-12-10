// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;

namespace PaintClone;

internal sealed partial class HighDepthPng
{
    private const uint IdatType = 0x49444154;

    // One reader owns the input. Every signature, chunk header, payload and CRC byte
    // counts toward the cap, including when the caller cannot report a stream length.
    private sealed class PngChunks
    {
        private readonly Stream input;
        private readonly long limit;
        private long used;
        private int count;
        private uint crc;
        internal uint Type { get; private set; }
        internal int Remaining { get; private set; }

        internal PngChunks(Stream input, int limit)
        {
            this.input = input;
            this.limit = limit;
            if (input.CanSeek)
            {
                long available = input.Length - input.Position;
                if (available > limit) throw LimitError();
                this.limit = available; // Reject impossible chunk lengths before allocating metadata.
            }
            Span<byte> signature = stackalloc byte[8];
            ReadRaw(signature);
            if (!signature.SequenceEqual(Signature)) throw new InvalidDataException("Choose a valid PNG.");
        }

        internal void Next()
        {
            if (++count > MaxChunks) throw new InvalidDataException("The PNG has too many chunks.");
            Span<byte> header = stackalloc byte[8];
            ReadRaw(header);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (length > limit - used - 4) throw new InvalidDataException("The PNG contains an invalid chunk size or exceeds its encoded size limit.");
            foreach (byte value in header[4..])
                if (!(value is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z'))
                    throw new InvalidDataException("The PNG contains an invalid chunk type.");
            Type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
            Remaining = (int)length;
            crc = UpdateCrc(uint.MaxValue, header[4..]);
        }

        internal void ReadPayload(Span<byte> data)
        {
            if (data.Length > Remaining) throw new InvalidDataException("Invalid PNG payload length.");
            ReadRaw(data);
            Remaining -= data.Length;
            crc = UpdateCrc(crc, data);
        }

        internal void SkipPayload(byte[] scratch)
        {
            while (Remaining > 0) ReadPayload(scratch.AsSpan(0, Math.Min(Remaining, scratch.Length)));
        }

        internal void EndChunk()
        {
            if (Remaining != 0) throw new InvalidDataException("The PNG contains an incomplete chunk.");
            Span<byte> sum = stackalloc byte[4];
            ReadRaw(sum);
            if (BinaryPrimitives.ReadUInt32BigEndian(sum) != ~crc)
                throw new InvalidDataException("The PNG contains a damaged chunk.");
        }

        internal void RequireEnd(int? exactLength)
        {
            // At the exact limit one EOF probe is necessary for a forward-only stream;
            // the byte, if present, is rejected and is never interpreted or allocated.
            if (input.ReadByte() != -1)
                throw used >= limit ? LimitError() : new InvalidDataException("The PNG has extra data after IEND.");
            if (exactLength is int length && used != length)
                throw new InvalidDataException("The precision PNG entry is shorter than its declared length.");
        }

        private static InvalidDataException LimitError() => new("The PNG exceeds its encoded size limit (maximum 96 MiB).");

        private void ReadRaw(Span<byte> buffer)
        {
            if (buffer.Length > limit - used) throw new InvalidDataException("The PNG is truncated or exceeds its encoded size limit.");
            try { input.ReadExactly(buffer); }
            catch (EndOfStreamException error) { throw new InvalidDataException("The PNG ended inside a chunk.", error); }
            used += buffer.Length;
        }
    }

    // ZLib sees just the payloads of consecutive IDAT chunks. Crossing a chunk
    // validates its CRC; Finish also checks chunks the inflater did not need to read.
    // Upon EOF the cursor already holds the first non-IDAT header for the outer reader.
    private sealed class IdatPayloadReader(PngChunks chunks) : Stream
    {
        private bool ended;

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty || ended) return 0;
            while (chunks.Remaining == 0)
            {
                chunks.EndChunk();
                chunks.Next();
                if (chunks.Type != IdatType) { ended = true; return 0; }
            }
            int take = Math.Min(chunks.Remaining, buffer.Length);
            chunks.ReadPayload(buffer[..take]);
            return take;
        }

        internal void Finish(byte[] scratch)
        {
            while (Read(scratch.AsSpan()) != 0) { }
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long length) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
    }
}
