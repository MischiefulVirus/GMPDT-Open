// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CmykSoftProofTests
{
    [Fact]
    public void Invalid_Or_Rgb_Profile_Is_Rejected_Before_Native_Processing()
    {
        var bytes = new byte[132];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)bytes.Length);
        "acsp"u8.CopyTo(bytes.AsSpan(36));
        "prtr"u8.CopyTo(bytes.AsSpan(12));
        "RGB "u8.CopyTo(bytes.AsSpan(16));
        Assert.Throws<InvalidDataException>(() => CmykSoftProof.Convert(new byte[] { 100, 150, 200 }, bytes, false));
        "CMYK"u8.CopyTo(bytes.AsSpan(16));
        CmykSoftProof.ValidateProfile(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)bytes.Length + 1);
        Assert.Throws<InvalidDataException>(() => CmykSoftProof.ValidateProfile(bytes));
    }

    [Fact]
    public void Optional_Printer_Profile_Proofs_Srgb_With_And_Without_Paper_White()
    {
        string path = Environment.GetEnvironmentVariable("GMPDT_TEST_CMYK_PROFILE");
        if (string.IsNullOrEmpty(path)) return; // An optional local ICC fixture, not part of the public distribution.
        var profile = CmykSoftProof.ReadProfile(path);
        var rgb = new byte[] { 0, 0, 255, 0, 255, 0, 255, 255, 255, 40, 40, 40 };
        var ink = CmykSoftProof.Convert(rgb, profile, false);
        var paper = CmykSoftProof.Convert(rgb, profile, true);
        Assert.Equal(rgb.Length, ink.Length);
        Assert.Equal(rgb.Length, paper.Length);
        Assert.False(rgb.AsSpan().SequenceEqual(ink));
        Assert.Equal(new byte[] { 0, 0, 255, 0, 255, 0, 255, 255, 255, 40, 40, 40 }, rgb);
    }

    [Fact]
    public void Source_Snapshot_Composites_Transparency_Over_White_Without_Changing_Pixels()
    {
        using var bitmap = new SD.Bitmap(3, 1);
        bitmap.SetPixel(0, 0, SD.Color.Red);
        bitmap.SetPixel(1, 0, SD.Color.Transparent);
        bitmap.SetPixel(2, 0, SD.Color.FromArgb(128, 0, 0, 255));
        var rgb = MainWindow.SnapshotProofRgb(bitmap, 3, 1);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 255, 255 }, rgb[..6]);
        Assert.InRange((int)rgb[6], 126, 128);
        Assert.InRange((int)rgb[7], 126, 128);
        Assert.Equal(255, rgb[8]);
        Assert.Equal(128, bitmap.GetPixel(2, 0).A);
    }
}
