// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;

namespace PaintClone;

internal sealed class CmykPrintProfile
{
    internal const int MaxBytes = 16 * 1024 * 1024;
    private readonly byte[] bytes;
    internal string Name { get; }
    internal ReadOnlySpan<byte> Data => bytes;

    internal CmykPrintProfile(string name, ReadOnlySpan<byte> data)
    {
        Validate(data);
        bytes = data.ToArray();
        var leaf = (name ?? "").Replace('\\', '/').Split('/').Last().Trim();
        var sanitized = string.Concat(leaf.Where(c => !char.IsControl(c) && !char.IsSurrogate(c) && c != '\ufffe' && c != '\uffff').Take(120));
        Name = sanitized.Length > 0 && !char.IsHighSurrogate(sanitized[^1]) ? sanitized : "CMYK printer profile";
    }

    internal static void Validate(ReadOnlySpan<byte> profile)
    {
        if (profile.Length < 132 || profile.Length > MaxBytes ||
            BinaryPrimitives.ReadUInt32BigEndian(profile) != (uint)profile.Length ||
            !profile.Slice(36, 4).SequenceEqual("acsp"u8) ||
            !profile.Slice(12, 4).SequenceEqual("prtr"u8) ||
            !profile.Slice(16, 4).SequenceEqual("CMYK"u8))
            throw new InvalidDataException("Choose a valid CMYK output ICC profile, not an RGB or device-link profile.");
    }
}
