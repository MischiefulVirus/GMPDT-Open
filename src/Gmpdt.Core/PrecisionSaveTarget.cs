// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers;
using System.IO;
using System.Security.Cryptography;

namespace PaintClone;

/// <summary>Replace permission tied to the exact native archive bytes opened or last saved.</summary>
internal sealed class PrecisionSaveTarget
{
    private readonly byte[] fingerprint;
    internal string Path { get; }

    private PrecisionSaveTarget(string path, byte[] fingerprint) =>
        (Path, this.fingerprint) = (path, fingerprint);

    internal static (HighDepthProject Project, PrecisionSaveTarget? Target) Open(string path)
    {
        path = LocalPath(path);
        // Allow reading a linked archive, but never automatically write through a link.
        if (!IsRegularFile(path))
        {
            using var readOnly = File.OpenRead(path);
            return (HighDepthProject.Read(readOnly), null);
        }

        using var source = File.OpenRead(path);
        byte[] opened = Fingerprint(source);
        source.Position = 0;
        var project = HighDepthProject.Read(source);
        source.Position = 0;
        if (!opened.AsSpan().SequenceEqual(Fingerprint(source)))
            throw new IOException("This project changed while it was being opened. Try opening it again.");
        return (project, new PrecisionSaveTarget(path, opened));
    }

    internal static PrecisionSaveTarget Save(HighDepthProject revision, string path, PrecisionSaveTarget? previous)
    {
        path = LocalPath(path);
        if (previous != null && !string.Equals(previous.Path, path, StringComparison.Ordinal))
            throw new ArgumentException("Cannot reuse a save target for a different path.", nameof(path));
        byte[]? written = null;
        AtomicDocumentWrite.Write(path, temporary =>
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                revision.Write(output);
            using var staged = File.OpenRead(temporary);
            written = Fingerprint(staged);
        }, overwrite: previous != null, verifyReplacement: previous == null ? null : previous.VerifyOnDisk);
        return new PrecisionSaveTarget(path, written!);
    }

    private void VerifyOnDisk()
    {
        const string changed = "The saved project changed or was moved outside GMPDT. Use Save As to keep your edits.";
        if (!IsRegularFile(Path)) throw new IOException(changed);
        using var source = File.OpenRead(Path);
        if (source.Length > HighDepthProject.MaxZipBytes || !Fingerprint(source).AsSpan().SequenceEqual(fingerprint))
            throw new IOException(changed);
    }

    private static string LocalPath(string path)
    {
        if (!string.Equals(System.IO.Path.GetExtension(path), ".gmp16", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a file ending in .gmp16.", nameof(path));
        return System.IO.Path.GetFullPath(path);
    }

    private static bool IsRegularFile(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && info.LinkTarget == null &&
            (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) == 0;
    }

    private static byte[] Fingerprint(Stream source)
    {
        if (source.Length > HighDepthProject.MaxZipBytes)
            throw new InvalidDataException("This precision project exceeds its archive size limit.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long remaining = HighDepthProject.MaxZipBytes;
            int count;
            while ((count = source.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining + 1))) != 0)
            {
                if (count > remaining)
                    throw new InvalidDataException("This precision project exceeds its archive size limit.");
                hash.AppendData(buffer, 0, count);
                remaining -= count;
            }
            return hash.GetHashAndReset();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }
}
