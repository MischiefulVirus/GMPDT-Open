// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimatedSourceProtectionTests
{
    [Fact]
    public void GifScan_CountsImageDescriptors_AndRejectsMalformedAsAnimated()
    {
        Assert.True(AnimatedSourceProtection.IsAnimatedGif(new MemoryStream(GifBytes(frames: 2))));
        Assert.False(AnimatedSourceProtection.IsAnimatedGif(new MemoryStream(GifBytes(frames: 1))));
        Assert.True(AnimatedSourceProtection.IsAnimatedGif(new MemoryStream(GifBytes(frames: 1)[..^3])));
        Assert.True(AnimatedSourceProtection.IsAnimatedGif(new MemoryStream(new byte[] { 1, 2, 3 })));
    }

    [Fact]
    public void PngScan_UsesAcTlFrameCountRegardlessOfExtension()
    {
        Assert.True(AnimatedSourceProtection.IsAnimatedPng(new MemoryStream(PngBytes(acFrames: 3)), protectWhenMalformed: false));
        Assert.False(AnimatedSourceProtection.IsAnimatedPng(new MemoryStream(PngBytes(acFrames: 1)), protectWhenMalformed: false));
        Assert.False(AnimatedSourceProtection.IsAnimatedPng(new MemoryStream(PngBytes(acFrames: null)), protectWhenMalformed: false));
        byte[] truncated = PngBytes(acFrames: null)[..12];
        Assert.True(AnimatedSourceProtection.IsAnimatedPng(new MemoryStream(truncated), protectWhenMalformed: true));
        Assert.False(AnimatedSourceProtection.IsAnimatedPng(new MemoryStream(truncated), protectWhenMalformed: false));
    }

    [AvaloniaFact]
    public void AnimatedGifOpen_NeverBecomesSaveTarget_AndOriginalBytesSurviveSaveAndExportAttempts()
    {
        string dir = Directory.CreateTempSubdirectory("gmpdt-animated-gif-").FullName;
        try
        {
            string path = Path.Combine(dir, "clip.gif");
            using (var timeline = new AnimationTimeline())
            {
                using var first = Px.Make(4, 3);
                using var second = Px.Make(4, 3);
                first.SetPixel(0, 0, SD.Color.Red);
                second.SetPixel(3, 2, SD.Color.Lime);
                timeline.Add(first, 100);
                timeline.Add(second, 200);
                AnimationTimeline.ExportGif(path, timeline);
            }
            byte[] original = File.ReadAllBytes(path);

            using var doc = DocumentIo.Open(path);
            Assert.True(AnimatedSourceProtection.Applies(doc));
            Assert.True(string.IsNullOrEmpty(doc.FilePath)); // Save asks for a new destination.
            string aliased = Path.Combine(dir, ".", Path.GetFileName(path));
            Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(doc, aliased));
            using (var flat = doc.CopyExportComposite())
                Assert.Throws<InvalidOperationException>(() => DocumentIo.Export(doc, flat, aliased));
            Assert.Equal(original, File.ReadAllBytes(path));

            string copy = Path.Combine(dir, "flattened.gif");
            using (var flat = doc.CopyExportComposite())
                DocumentIo.Export(doc, flat, copy);
            Assert.True(File.Exists(copy));
            Assert.Equal(original, File.ReadAllBytes(path));

            string still = Path.Combine(dir, "single.gif");
            using (var stillImage = Px.Make(4, 3))
            {
                stillImage.SetPixel(1, 1, SD.Color.Blue);
                DocumentIo.Export(stillImage, still);
            }
            using var single = DocumentIo.Open(still);
            Assert.False(AnimatedSourceProtection.Applies(single));
            Assert.Equal(still, single.FilePath);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [AvaloniaFact]
    public void AnimatedPngOpen_IsProtectedByContent_EvenWithPngExtension()
    {
        string dir = Directory.CreateTempSubdirectory("gmpdt-animated-png-").FullName;
        try
        {
            foreach (string name in new[] { "clip.apng", "clip.png" })
            {
                string path = Path.Combine(dir, name);
                using (var timeline = new AnimationTimeline())
                {
                    using var first = Px.Make(3, 2);
                    using var second = Px.Make(3, 2);
                    first.SetPixel(0, 0, SD.Color.Red);
                    second.SetPixel(2, 1, SD.Color.Blue);
                    timeline.Add(first, 120);
                    timeline.Add(second, 240);
                    AnimationTimeline.ExportApng(path, timeline);
                }
                byte[] original = File.ReadAllBytes(path);
                using var doc = DocumentIo.Open(path);
                Assert.True(AnimatedSourceProtection.Applies(doc), name);
                Assert.True(string.IsNullOrEmpty(doc.FilePath), name);
                Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(doc, path));
                Assert.Equal(original, File.ReadAllBytes(path));
            }

            string stillPath = Path.Combine(dir, "still.png");
            using (var still = Px.Make(3, 2)) DocumentIo.Export(still, stillPath);
            using var stillDoc = DocumentIo.Open(stillPath);
            Assert.False(AnimatedSourceProtection.Applies(stillDoc));
            Assert.Equal(stillPath, stillDoc.FilePath);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static byte[] GifBytes(int frames)
    {
        var bytes = new List<byte>();
        bytes.AddRange("GIF89a"u8.ToArray());
        bytes.AddRange(new byte[] { 1, 0, 1, 0, 0, 0, 0 }); // LSD, no global color table
        for (int frame = 0; frame < frames; frame++)
        {
            bytes.Add(0x21); // comment extension proves non-image blocks are skipped
            bytes.Add(0xFE);
            bytes.Add(2); bytes.Add(65); bytes.Add(66);
            bytes.Add(0);
            bytes.Add(0x2C); // image descriptor
            bytes.AddRange(new byte[] { 0, 0, 0, 0, 1, 0, 1, 0, 0 });
            bytes.Add(2); // LZW minimum code size
            bytes.Add(1); bytes.Add(0);
            bytes.Add(0); // sub-block terminator
        }
        bytes.Add(0x3B);
        return bytes.ToArray();
    }

    private static byte[] PngBytes(uint? acFrames)
    {
        using var stream = new MemoryStream();
        stream.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Chunk(stream, "IHDR", new byte[13]);
        if (acFrames is { } frames)
        {
            var acTl = new byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(acTl, frames);
            Chunk(stream, "acTL", acTl);
        }
        Chunk(stream, "IDAT", new byte[] { 1, 2, 3 });
        Chunk(stream, "IEND", Array.Empty<byte>());
        return stream.ToArray();

        static void Chunk(Stream output, string type, byte[] data)
        {
            Span<byte> field = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(field, (uint)data.Length);
            output.Write(field);
            output.Write(System.Text.Encoding.ASCII.GetBytes(type));
            output.Write(data);
            output.Write(new byte[4]); // CRC ignored by the scanner
        }
    }
}
