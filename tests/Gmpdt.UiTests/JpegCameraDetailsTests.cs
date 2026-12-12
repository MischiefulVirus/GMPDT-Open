// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class JpegCameraDetailsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyReadsTheThreeAllowedStringsInEitherByteOrder(bool big)
    {
        byte[] segment = CameraExif(big);
        using var file = Stub(segment);
        var tags = Assert.IsType<JpegCameraDetails>(JpegCameraDetails.Read(file));
        Assert.Equal("AB", tags.Make); // Inline value
        Assert.Equal("Example Camera", tags.Model);
        Assert.Equal("Unit Lens 35", tags.Lens);
        using var duplicate = Stub(segment, segment);
        Assert.Null(JpegCameraDetails.Read(duplicate));
    }

    [Fact]
    public void MalformedFieldsCannotEnableOrExposeExtraTags()
    {
        byte[] makeControl = CameraExif(false, make: "A\n", model: "Camera\0Hidden", lens: new string('X', 100));
        using var invalid = Stub(makeControl);
        Assert.Null(JpegCameraDetails.Read(invalid));
        byte[] offset = CameraExif(false);
        BinaryPrimitives.WriteUInt32LittleEndian(offset.AsSpan(10 + 4), uint.MaxValue); // IFD0 points outside TIFF.
        using var broken = Stub(offset);
        Assert.Null(JpegCameraDetails.Read(broken));
        using var truncated = new MemoryStream(new byte[] { 255, 216, 255, 225, 0, 23, 69, 120 });
        Assert.Null(JpegCameraDetails.Read(truncated));
    }

    [Fact]
    public void LowerQualityWritesASmallerJpegWithOrWithoutCameraDetails()
    {
        using var files = new Fixture();
        using var doc = DocumentIo.Open(files.Source);
        using var image = Px.Make(96, 96);
        var random = new Random(42);
        Px.Set(image, Enumerable.Range(0, 96 * 96)
            .Select(_ => unchecked((int)0xff000000) | random.Next(0x1000000)).ToArray());

        foreach (bool includeCamera in new[] { false, true })
        {
            DocumentIo.Export(doc, image, files.OptIn, includeCamera, jpegQuality: 95);
            long highQualityBytes = new FileInfo(files.OptIn).Length;
            DocumentIo.Export(doc, image, files.OptIn, includeCamera, jpegQuality: 20);
            Assert.True(new FileInfo(files.OptIn).Length < highQualityBytes);
            using var decoded = DocumentIo.Open(files.OptIn);
            Assert.Equal(96, decoded.W);
            Assert.Equal(96, decoded.H);
        }
    }

    [AvaloniaFact]
    public async Task ExportDialogStartsOffEachTimeCanCancelAndShowsOnlyApprovedValues()
    {
        using var files = new Fixture();
        using var doc = DocumentIo.Open(files.Source);
        var main = new MainWindow();
        main.Show();
        try
        {
            Assert.Equal((ImageCodecs.DefaultJpegQuality, false), await main.ChooseJpegExportOptionsAsync(doc, files.Png));
            foreach (bool? wanted in new bool?[] { false, true, null })
            {
                var response = main.ChooseJpegExportOptionsAsync(doc, files.OptIn);
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.Single(main.OwnedWindows);
                var check = Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>());
                Assert.Equal(false, check.IsChecked);
                string labels = string.Join(" ", dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Camera make: AB", labels);
                Assert.Contains("Camera model: Example Camera", labels);
                Assert.Contains("Lens model: Unit Lens 35", labels);
                Assert.DoesNotContain("PRIVATE-SENTINEL", labels);
                Assert.Single(dialog.GetVisualDescendants().OfType<NumericUpDown>()).Value = 35;
                if (wanted == true) check.IsChecked = true;
                var button = dialog.GetVisualDescendants().OfType<Button>().Single(b =>
                    Equals(b.Content, wanted == null ? "Cancel" : "Export JPEG"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(wanted is { } include ? (35, include) : ((int, bool)?)null, await response);
            }
        }
        finally { main.Close(); }
    }

    [AvaloniaFact]
    public async Task NewFileAppearingDuringCameraDetailsIsNotOverwritten()
    {
        using var files = new Fixture();
        var main = new MainWindow();
        main.Show();
        try
        {
            main.ExecuteAutomation("open_image", System.Text.Json.JsonSerializer.SerializeToElement(new { path = files.Source }));
            var doc = main.FindControl<DocumentView>("View")!.Document;
            var export = main.ExportPickedImageAsync(doc, files.OptIn, null);
            Dispatcher.UIThread.RunJobs();
            var camera = Assert.Single(main.OwnedWindows);
            Assert.Equal("JPEG export options", camera.Title);
            Assert.False(File.Exists(files.OptIn));
            byte[] other = "another program's new image"u8.ToArray();
            File.WriteAllBytes(files.OptIn, other);
            camera.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            camera.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Export JPEG"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var until = System.Diagnostics.Stopwatch.StartNew();
            while (!export.IsCompleted && !main.OwnedWindows.Any(w => w.Title == "Export Failed") &&
                   until.Elapsed < TimeSpan.FromSeconds(10))
                await Task.Delay(10);
            var error = Assert.Single(main.OwnedWindows);
            Assert.Equal("Export Failed", error.Title);
            Assert.Contains(error.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text?.Contains("already exists", StringComparison.OrdinalIgnoreCase) == true);
            error.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await export;
            Assert.Equal(other, File.ReadAllBytes(files.OptIn));
        }
        finally
        {
            foreach (var child in main.OwnedWindows.ToArray()) child.Close();
            main.Close();
        }
    }

    [Fact]
    public void ExplicitJpegCopyRebuildsOnlyWhitelistedDirectoriesAndKeepsTheEncodedPixelsByteIdentical()
    {
        using var files = new Fixture();
        byte[] original = File.ReadAllBytes(files.Source);
        using var doc = DocumentIo.Open(files.Source);
        using var flat = doc.CopyExportComposite();
        DocumentIo.Export(doc, flat, files.Default);
        DocumentIo.Export(doc, flat, files.OptIn, includeCameraDetails: true);
        var plain = File.ReadAllBytes(files.Default);
        var camera = File.ReadAllBytes(files.OptIn);
        Assert.True(plain.AsSpan().IndexOf("Exif\0\0"u8) < 0);
        Assert.True(camera.AsSpan().IndexOf("PRIVATE-SENTINEL"u8) < 0);
        int magic = camera.AsSpan().IndexOf("Exif\0\0"u8);
        Assert.True(magic >= 6);
        int marker = magic - 4;
        int size = BinaryPrimitives.ReadUInt16BigEndian(camera.AsSpan(marker + 2));
        Assert.Equal(plain, camera[..marker].Concat(camera[(marker + size + 2)..]).ToArray());
        byte[] tiff = camera[(magic + 6)..(marker + size + 2)];
        int first = (int)BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(4));
        var root = Directory(tiff, first);
        Assert.Equal(new ushort[] { 0x010f, 0x0110, 0x8769 }, root.Keys.Order().ToArray());
        int child = (int)BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(root[0x8769] + 8));
        Assert.Equal(new ushort[] { 0xa434 }, Directory(tiff, child).Keys.ToArray());
        using var saved = new MemoryStream(camera);
        var roundtrip = Assert.IsType<JpegCameraDetails>(JpegCameraDetails.Read(saved));
        Assert.Equal(("AB", "Example Camera", "Unit Lens 35"), (roundtrip.Make, roundtrip.Model, roundtrip.Lens));

        Assert.Throws<InvalidOperationException>(() => DocumentIo.Export(doc, flat, files.Source, true));
        File.WriteAllBytes(files.Png, new byte[] { 1, 2, 3 });
        Assert.Throws<ArgumentException>(() => DocumentIo.Export(doc, flat, files.Png, true));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(files.Png));
        Assert.Equal(original, File.ReadAllBytes(files.Source));
        File.Delete(files.Source); // Do not re-read the source later: only three strings were retained.
        File.Delete(files.OptIn);
        DocumentIo.Export(doc, flat, files.OptIn, true);
        Assert.Equal(camera, File.ReadAllBytes(files.OptIn));
    }

    // Independent output inspection. Require no linked thumbnail/next directory.
    private static Dictionary<ushort, int> Directory(byte[] tiff, int at)
    {
        var entries = new Dictionary<ushort, int>();
        ushort count = BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(at));
        for (int i = 0; i < count; i++)
        {
            int entry = at + 2 + 12 * i;
            entries.Add(BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(entry)), entry);
        }
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(at + 2 + 12 * count)));
        return entries;
    }

    private static MemoryStream Stub(params byte[][] segments)
    {
        var stream = new MemoryStream();
        stream.Write(new byte[] { 255, 216 });
        foreach (var s in segments) stream.Write(s);
        stream.Write(new byte[] { 255, 218 });
        stream.Position = 0;
        return stream;
    }

    private static byte[] CameraExif(bool big, string make = "AB", string model = "Example Camera", string lens = "Unit Lens 35")
    {
        byte[] t = new byte[1024];
        void W16(int at, int v)
        {
            if (big) BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(at), (ushort)v);
            else BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(at), (ushort)v);
        }
        void W32(int at, int v)
        {
            if (big) BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(at), (uint)v);
            else BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(at), (uint)v);
        }
        int payload = 350;
        void Tag(int at, int id, int type, int length, int field)
        {
            W16(at, id); W16(at + 2, type); W32(at + 4, length); W32(at + 8, field);
        }
        void Text(int at, int id, string s)
        {
            int size = s.Length + 1, value = size <= 4 ? at + 8 : payload;
            Tag(at, id, 2, size, value);
            t.AsSpan(value, size <= 4 ? 4 : size).Clear();
            Encoding.ASCII.GetBytes(s, t.AsSpan(value));
            if (size > 4) payload += size;
        }
        t[0] = t[1] = big ? (byte)'M' : (byte)'I'; W16(2, 42); W32(4, 8);
        W16(8, 6); Text(10, 0x010f, make); Text(22, 0x0110, model);
        Tag(34, 0x0112, 3, 1, 0); W16(42, 6); // orientation present in source, not output
        Tag(46, 0x8825, 4, 1, 250); Text(58, 0x0132, "PRIVATE-SENTINEL-DATE");
        Tag(70, 0x8769, 4, 1, 128); W32(82, 292); // Thumbnail directory.
        W16(128, 3); Text(130, 0xa434, lens); Text(142, 0xa431, "PRIVATE-SENTINEL-SERIAL");
        Text(154, 0x927c, "PRIVATE-SENTINEL-MAKERNOTE");
        W16(250, 1); Text(252, 0x0012, "PRIVATE-SENTINEL-GPS");
        W16(292, 1); Text(294, 0x010e, "PRIVATE-SENTINEL-THUMB");
        var exif = new byte[10 + payload]; exif[0] = 255; exif[1] = 225;
        BinaryPrimitives.WriteUInt16BigEndian(exif.AsSpan(2), (ushort)(exif.Length - 2));
        "Exif\0\0"u8.CopyTo(exif.AsSpan(4)); t.AsSpan(0, payload).CopyTo(exif.AsSpan(10));
        return exif;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string folder = System.IO.Directory.CreateTempSubdirectory("gmpdt-exif-allowlist-").FullName;
        internal string Source => Path.Combine(folder, "source.jpg");
        internal string OptIn => Path.Combine(folder, "opt-in.jpg");
        internal string Default => Path.Combine(folder, "plain.jpg");
        internal string Png => Path.Combine(folder, "different.png");
        internal Fixture()
        {
            using var image = Px.Make(24, 12);
            image.SetPixel(3, 4, System.Drawing.Color.Red);
            DocumentIo.Export(image, Source);
            byte[] bare = File.ReadAllBytes(Source);
            File.WriteAllBytes(Source, [.. bare.AsSpan(0, 2), .. CameraExif(false), .. bare.AsSpan(2)]);
        }
        public void Dispose()
        {
            foreach (var file in new[] { Source, OptIn, Default, Png }) File.Delete(file);
            System.IO.Directory.Delete(folder);
        }
    }
}
