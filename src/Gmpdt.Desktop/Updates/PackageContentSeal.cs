// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PaintClone.Updater;

// Local handoff only, not a publisher signature. The editor's expected value is made
// from verified archive entry streams; the helper recomputes from the staged files.
internal sealed class PackageContentSeal
{
    internal const long MaxFileBytes = 192L * 1024 * 1024;
    internal const long MaxTotalBytes = 768L * 1024 * 1024;
    internal const int MaxFiles = 4096;
    private readonly SortedDictionary<string, (long Length, byte[] Hash)> entries = new(StringComparer.Ordinal);
    private readonly byte[] buffer = new byte[64 * 1024];
    private long total;

    internal static bool IsValid(string? value) => value is { Length: 64 } &&
        value.AsSpan().IndexOfAnyExcept("0123456789abcdef".AsSpan()) < 0;

    private void Bound(long length)
    {
        if (entries.Count >= MaxFiles || length < 0 || length > MaxFileBytes || length > MaxTotalBytes - total)
            throw new InvalidDataException("The update contents exceed the supported verification limits.");
    }

    internal void Add(string name, long length, byte[] hash)
    {
        Bound(length);
        if (name.Length is 0 or > 512 || hash.Length != 32 || !entries.TryAdd(name, (length, hash)))
            throw new InvalidDataException("The update content inventory is invalid.");
        total += length;
    }

    internal void AddFile(string path, string relative, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The tree walker rejects links, directories and devices first.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            buffer.Length, FileOptions.SequentialScan);
        long length = file.Length;
        Bound(length); // Enforce all bounds before reading bytes.
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long remaining = length;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            int n = file.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (n == 0) throw new InvalidDataException("A staged update file changed during verification.");
            digest.AppendData(buffer, 0, n);
            remaining -= n;
        }
        if (file.ReadByte() != -1)
            throw new InvalidDataException("A staged update file changed during verification.");
        Add(relative, length, digest.GetHashAndReset());
    }

    internal string Finish()
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData("GMPDT/payload/v1\0"u8);
        Span<byte> fields = stackalloc byte[12];
        // Ordinal, case-sensitive, slash-separated relative names, two framed sizes,
        // and fixed-size content hashes. Filesystem times and archive ordering are immaterial.
        foreach (var (name, entry) in entries)
        {
            byte[] path = Encoding.UTF8.GetBytes(name);
            BinaryPrimitives.WriteInt32LittleEndian(fields, path.Length);
            BinaryPrimitives.WriteInt64LittleEndian(fields[4..], entry.Length);
            digest.AppendData(fields);
            digest.AppendData(path);
            digest.AppendData(entry.Hash);
        }
        return Convert.ToHexStringLower(digest.GetHashAndReset());
    }
}
