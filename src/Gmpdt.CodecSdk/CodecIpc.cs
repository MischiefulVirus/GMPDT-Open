// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Gmpdt.Codecs;

/// <summary>
/// Wire framing for the host &lt;-&gt; codec-worker protocol (version 1).
/// Each message is: <c>[uint32 LE headerLength][header UTF-8 JSON][uint64 LE payloadLength][payload]</c>
/// written to the worker's stdin / read from its stdout. Headers are small
/// JSON objects such as <c>{"op":"decode","codec":"qoi","protocol":1}</c>;
/// payloads carry the raw input/output bytes (image file bytes one way,
/// RGBA bytes the other) with no additional copying beyond the pipe itself.
/// See docs/CODEC-IPC.md.
/// </summary>
public static class CodecIpc
{
    public const int ProtocolVersion = 1;
    public const int MaxHeaderBytes = 64 * 1024;
    /// <summary>Hard cap on a single IPC payload (covers 16M-pixel RGBA plus encoded files).</summary>
    public const long MaxPayloadBytes = 128L * 1024 * 1024;

    public static async Task WriteMessageAsync(Stream stream, string headerJson, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        var headerBytes = Encoding.UTF8.GetBytes(headerJson);
        if (headerBytes.Length < 1 || headerBytes.Length > MaxHeaderBytes)
            throw new InvalidDataException("IPC header is outside the supported size range.");
        Span<byte> prefix = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(prefix, (uint)headerBytes.Length);
        await stream.WriteAsync(prefix.ToArray(), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        Span<byte> len = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(len, (ulong)payload.Length);
        await stream.WriteAsync(len.ToArray(), cancellationToken).ConfigureAwait(false);
        if (payload.Length > 0)
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<(string HeaderJson, byte[] Payload)> ReadMessageAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var headerLenBytes = await ReadExactAsync(stream, 4, cancellationToken).ConfigureAwait(false);
        int headerLen = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(headerLenBytes);
        if (headerLen < 1 || headerLen > MaxHeaderBytes)
            throw new InvalidDataException("IPC header length is outside the supported range.");
        var headerBytes = await ReadExactAsync(stream, headerLen, cancellationToken).ConfigureAwait(false);
        var payloadLenBytes = await ReadExactAsync(stream, 8, cancellationToken).ConfigureAwait(false);
        ulong payloadLen = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(payloadLenBytes);
        if (payloadLen > (ulong)MaxPayloadBytes)
            throw new InvalidDataException("IPC payload exceeds the supported size limit.");
        var payload = payloadLen == 0
            ? Array.Empty<byte>()
            : await ReadExactAsync(stream, (int)payloadLen, cancellationToken).ConfigureAwait(false);
        return (Encoding.UTF8.GetString(headerBytes), payload);
    }

    private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("Codec worker pipe closed unexpectedly.");
            offset += read;
        }
        return buffer;
    }
}
