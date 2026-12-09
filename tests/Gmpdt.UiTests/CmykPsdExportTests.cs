// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CmykPsdExportTests
{
    [Fact]
    public void OraSavesNamedOutputProfileWithoutSourcePathAndUndoRestoresAssignment()
    {
        byte[] bytes = HeaderOnlyProfile();
        var profile = new CmykPrintProfile(@"X:\private-profile\My Press.icc", bytes);
        bytes[16] = 0;
        using var doc = new Document(2, 2, false);
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Red);
        doc.Commit("Paint");
        int before = doc.HI;
        MainWindow.SetCmykPrintProfile(doc, profile);
        Assert.Same(profile, doc.PrintProfile);
        Assert.Equal(before + 1, doc.HI);
        Assert.Equal("My Press.icc", profile.Name);
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(0, 0).ToArgb());
        doc.Goto(before);
        Assert.Null(doc.PrintProfile);
        doc.Goto(before + 1);
        Assert.Same(profile, doc.PrintProfile);

        Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(doc, "unsupported-output.psd"));
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            Ora.Save(doc, file, includeTimelapse: false);
            using var reopened = Ora.Load(file);
            Assert.NotNull(reopened.PrintProfile);
            Assert.Equal("My Press.icc", reopened.PrintProfile.Name);
            Assert.Equal(SD.Color.Red.ToArgb(), reopened.Active.Bmp.GetPixel(0, 0).ToArgb());
            Assert.True(profile.Data.SequenceEqual(reopened.PrintProfile.Data));
            using (var archive = ZipFile.Open(file, ZipArchiveMode.Update))
            {
                var original = archive.GetEntry("gmpdt/color/print-output.icc");
                Assert.NotNull(original);
                original.Delete();
                using var bad = archive.CreateEntry("gmpdt/color/print-output.icc").Open();
                bad.Write(new byte[132]);
            }
            using var recovered = Ora.Load(file);
            Assert.Null(recovered.PrintProfile);
            Assert.Equal(SD.Color.Red.ToArgb(), recovered.Active.Bmp.GetPixel(0, 0).ToArgb());
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void WritesFourInvertedRawPlanesProfilesAndWhiteFlattening()
    {
        var profile = new CmykPrintProfile("Press", HeaderOnlyProfile());
        using var source = new SD.Bitmap(2, 2);
        source.SetPixel(0, 0, SD.Color.FromArgb(0, 250, 17, 31));
        source.SetPixel(1, 0, SD.Color.FromArgb(128, 255, 0, 0));
        source.SetPixel(0, 1, SD.Color.FromArgb(255, 10, 20, 30));
        source.SetPixel(1, 1, SD.Color.FromArgb(255, 40, 50, 60));
        using var output = new MemoryStream();
        int y = 0;
        CmykPsdExport.Write(output, source, profile, (rgb, cmyk) =>
        {
            Assert.Equal(y == 0 ? new byte[] { 255, 255, 255, 255, 127, 127 }
                : new byte[] { 10, 20, 30, 40, 50, 60 }, rgb.ToArray());
            for (int j = 0; j < cmyk.Length; j++) cmyk[j] = (byte)(y * 8 + j);
            y++;
        });

        byte[] file = output.ToArray();
        var planes = AssertStructure(file, 2, 2, profile);
        Assert.Equal(new byte[] { 255, 251, 247, 243, 254, 250, 246, 242, 253, 249, 245, 241, 252, 248, 244, 240 }, planes);
    }

    [Fact]
    public void NativeConverterUsesRealPrinterProfileWhenSupplied()
    {
        string input = Environment.GetEnvironmentVariable("GMPDT_TEST_CMYK_PROFILE");
        if (string.IsNullOrWhiteSpace(input) || !File.Exists(input)) return;
        var profile = new CmykPrintProfile(Path.GetFileName(input), CmykSoftProof.ReadProfile(input));
        using var source = new SD.Bitmap(2, 1);
        source.SetPixel(0, 0, SD.Color.White);
        source.SetPixel(1, 0, SD.Color.Black);
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".psd");
        try
        {
            CmykPsdExport.Save(source, profile, file);
            byte[] planes = AssertStructure(File.ReadAllBytes(file), 2, 1, profile);
            Assert.True(Enumerable.Range(0, 4).Sum(i => planes[2 * i]) > Enumerable.Range(0, 4).Sum(i => planes[2 * i + 1]));
            string externalOutput = Environment.GetEnvironmentVariable("GMPDT_TEST_CMYK_PSD_REPORT");
            if (!string.IsNullOrWhiteSpace(externalOutput)) File.Copy(file, externalOutput, overwrite: false);
        }
        finally { File.Delete(file); }
    }

    private static byte[] AssertStructure(byte[] file, uint width, uint height, CmykPrintProfile profile)
    {
        Assert.True(file.AsSpan(0, 4).SequenceEqual("8BPS"u8));
        Assert.Equal(1, (int)BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(4)));
        Assert.Equal(4, (int)BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(12)));
        Assert.Equal(height, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(14)));
        Assert.Equal(width, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(18)));
        Assert.Equal(8, (int)BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(22)));
        Assert.Equal(4, (int)BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(24)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(26)));
        int resourceLength = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(30));
        Assert.True(file.AsSpan(34, 4).SequenceEqual("8BIM"u8));
        Assert.Equal(1005, (int)BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(38)));
        Assert.True(file.AsSpan(62, 4).SequenceEqual("8BIM"u8));
        Assert.Equal(1039, (int)BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(66)));
        int profileLength = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(70));
        Assert.Equal(profile.Data.Length, profileLength);
        Assert.True(file.AsSpan(74, profileLength).SequenceEqual(profile.Data));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(34 + resourceLength)));
        Assert.Equal(0, (int)BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(38 + resourceLength)));
        Assert.Equal((int)(width * height * 4), file.Length - (40 + resourceLength));
        return file[(40 + resourceLength)..];
    }

    private static byte[] HeaderOnlyProfile()
    {
        // Structurally valid optional metadata; not a printable LUT.
        var bytes = new byte[132];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)bytes.Length);
        "prtr"u8.CopyTo(bytes.AsSpan(12));
        "CMYK"u8.CopyTo(bytes.AsSpan(16));
        "acsp"u8.CopyTo(bytes.AsSpan(36));
        return bytes;
    }
}
