// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PsdImportCompatibilityTests
{
    [Fact]
    public void VerifiedEmbeddedSrgbKeepsExactPixelsAndOriginalProfileInPsdCopies()
    {
        byte[] profile = IccBytes(wideGamut: false);
        using var verifiedProfile = SKColorSpace.CreateIcc(profile);
        Assert.True(verifiedProfile?.IsSrgb);
        using var source = new TemporaryPsd(Fixture(Resources((1039, "sRGB", profile))));
        using var destination = new TemporaryPsd(Array.Empty<byte>());
        byte[] original = File.ReadAllBytes(source.Path);

        using var document = DocumentIo.Open(source.Path);
        var report = LayeredPsd.GetImportReport(document);
        Assert.Contains(report.Notes, note => note.Contains("verified sRGB"));
        Assert.Equal(profile, report.VerifiedSrgb.ToArray());
        Assert.Equal(unchecked((int)0xff123456), document.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.Null(document.FilePath);
        DocumentIo.Save(document, destination.Path);
        Assert.Equal(original, File.ReadAllBytes(source.Path));
        using var reopened = DocumentIo.Open(destination.Path);
        Assert.Equal(profile, LayeredPsd.GetImportReport(reopened).VerifiedSrgb.ToArray());
        Assert.Equal(Px.Get(document.Active.Bmp), Px.Get(reopened.Active.Bmp));

        // An ICC-only import is lossless for the supported PSD raster format.
        // An explicit same-name Save As remains legal and keeps the exact profile.
        DocumentIo.Save(document, source.Path);
        using var overwritten = DocumentIo.Open(source.Path);
        Assert.Equal(profile, LayeredPsd.GetImportReport(overwritten).VerifiedSrgb.ToArray());
    }

    [Fact]
    public void ValidWideGamutAndMalformedProfilesRejectInsteadOfChangingColors()
    {
        byte[] profile = IccBytes(wideGamut: true);
        using var verifiedProfile = SKColorSpace.CreateIcc(profile);
        Assert.NotNull(verifiedProfile);
        Assert.False(verifiedProfile.IsSrgb);
        using var source = new TemporaryPsd(Fixture(Resources((1039, "", profile))));
        byte[] original = File.ReadAllBytes(source.Path);
        var error = Assert.Throws<NotSupportedException>(() => DocumentIo.Open(source.Path));
        Assert.Contains("not verified sRGB", error.Message);
        Assert.Contains("convert a copy", error.Message);
        Assert.Equal(original, File.ReadAllBytes(source.Path));

        using var malformed = new TemporaryPsd(Fixture(Resources((1039, "", new byte[132]))));
        Assert.Throws<InvalidDataException>(() => DocumentIo.Open(malformed.Path));
    }

    [AvaloniaFact]
    public async Task BenignLossIsReportedWithoutChangingRasterAndIsVisibleFromTheEditor()
    {
        // Envelope has one named odd-byte resource followed by distinct document and
        // layer metadata; this verifies PSD's padded fields independently of its writer.
        var metadata = Resources((1060, "xmp", "tag"u8.ToArray()), (1005, "", new byte[16]),
            (1032, "even", new byte[16]), (4900, "", new byte[] { 128 }));
        using var source = new TemporaryPsd(Fixture(metadata, "lclr", new byte[] { 0, 2, 0, 0, 0, 0, 0, 0 }));
        var window = new MainWindow();
        window.Show();
        try
        {
            await window.IntakeStartupFilesAsync(new[] { source.Path });
            var view = window.FindControl<DocumentView>("View")!;
            Assert.Equal("Ink", view.Document.Active.Name);
            Assert.Equal(unchecked((int)0xff123456), view.Document.Active.Bmp.GetPixel(0, 0).ToArgb());
            var button = window.FindControl<Button>("PsdImportNotice")!;
            Assert.True(button.IsVisible);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => window.OwnedWindows.Any(owned => owned.Title == "PSD Import Notes"));
            var dialog = window.OwnedWindows.Single(owned => owned.Title == "PSD Import Notes");
            string body = string.Join(" ", dialog.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
            Assert.Contains("EXIF, IPTC, or XMP", body);
            Assert.Contains("print settings", body);
            Assert.Contains("guides, grids", body);
            Assert.Contains("layer color labels", body);
            Assert.Contains("4900", body);
            Assert.Contains("Keep the original", body);
            dialog.Close();
            Dispatcher.UIThread.RunJobs();

            var reply = JsonSerializer.SerializeToElement(window.ExecuteAutomation("open_image",
                JsonSerializer.SerializeToElement(new { path = source.Path })));
            Assert.Equal(5, reply.GetProperty("psdImportNotes").GetArrayLength());
            byte[] beforeSave = File.ReadAllBytes(source.Path);
            string originalAlias = Path.Combine(Path.GetDirectoryName(source.Path)!, ".", Path.GetFileName(source.Path));
            var saveError = Assert.Throws<InvalidOperationException>(() => window.ExecuteAutomation("save_as",
                JsonSerializer.SerializeToElement(new { path = originalAlias, overwrite = true })));
            Assert.Contains("new filename", saveError.Message);
            Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(view.Document, source.Path));
            Assert.Equal(beforeSave, File.ReadAllBytes(source.Path));
            using var copy = new TemporaryPsd(Array.Empty<byte>());
            window.ExecuteAutomation("save_as", JsonSerializer.SerializeToElement(new { path = copy.Path, overwrite = true }));
            using var reopened = DocumentIo.Open(copy.Path);
            Assert.Equal("Ink", reopened.Active.Name);
            Assert.Equal(beforeSave, File.ReadAllBytes(source.Path));

            using var ordinary = new TemporaryPsd(Fixture(Array.Empty<byte>()));
            await window.IntakeStartupFilesAsync(new[] { ordinary.Path });
            Assert.False(button.IsVisible);
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task CompositeOnlyPsdIsIdentifiedWithoutClaimingLayersWereDiscarded()
    {
        using var source = new TemporaryPsd(Fixture(Array.Empty<byte>(), compositeOnly: true));
        using var document = DocumentIo.Open(source.Path);
        var report = LayeredPsd.GetImportReport(document);
        Assert.True(report.CompositeOnly);
        Assert.Null(report.LossySourcePath);
        Assert.Single(document.Layers);
        Assert.Equal("Background", document.Active.Name);
        Assert.Equal(unchecked((int)0xff123456), document.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.Contains("saved composite", Assert.Single(report.Notes));

        var window = new MainWindow();
        window.Show();
        try
        {
            await window.IntakeStartupFilesAsync(new[] { source.Path });
            var button = window.FindControl<Button>("PsdImportNotice")!;
            Assert.True(button.IsVisible);
            Assert.Equal("PSD: single image", button.Content);
            var reply = JsonSerializer.SerializeToElement(window.ExecuteAutomation("open_image",
                JsonSerializer.SerializeToElement(new { path = source.Path })));
            Assert.Contains("saved composite", reply.GetProperty("psdImportNotes")[0].GetString()!);

            using var layered = new TemporaryPsd(Fixture(Resources((1005, "", new byte[16]))));
            await window.IntakeStartupFilesAsync(new[] { layered.Path });
            Assert.True(button.IsVisible);
            Assert.Equal("PSD import notes", button.Content);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Theory]
    [InlineData("TySh", "editable Photoshop text")]
    [InlineData("SoLd", "Smart Objects")]
    [InlineData("lfx2", "layer styles")]
    [InlineData("vmsk", "vector shapes or masks")]
    [InlineData("curv", "adjustment layers")]
    public void UnsupportedEditableLayerBlocksGetActionableReasons(string key, string feature)
    {
        using var source = new TemporaryPsd(Fixture(Array.Empty<byte>(), key, new byte[] { 0, 0, 0, 1 }));
        var error = Assert.Throws<NotSupportedException>(() => DocumentIo.Open(source.Path));
        Assert.Contains(feature, error.Message);
        Assert.Contains("did not flatten", error.Message);
        Assert.Contains("separate copy", error.Message);
    }

    [Fact]
    public void ImportRetainsSupportedAlphaLockAndRejectsNonSquarePixelAspect()
    {
        using var locked = new TemporaryPsd(Fixture(Array.Empty<byte>(), "lspf", new byte[] { 0, 0, 0, 1 }));
        using var document = DocumentIo.Open(locked.Path);
        Assert.True(document.Active.Settings.AlphaLock);
        Assert.Null(LayeredPsd.GetImportReport(document));

        byte[] aspect = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(aspect.AsSpan(0, 4), 2);
        BinaryPrimitives.WriteInt64BigEndian(aspect.AsSpan(4), BitConverter.DoubleToInt64Bits(1.25));
        using var stretched = new TemporaryPsd(Fixture(Resources((1064, "", aspect))));
        Assert.Contains("non-square pixels", Assert.Throws<NotSupportedException>(() => DocumentIo.Open(stretched.Path)).Message);
    }

    [Fact]
    public void PerLayerGlobalMaskPreferenceIsReportedButRenderingModesAreRejected()
    {
        byte[] mask = new byte[13];
        BinaryPrimitives.WriteUInt16BigEndian(mask.AsSpan(10, 2), 50);
        mask[12] = 128; // standard per-layer choice, existing layer masks still work
        using var fallback = new TemporaryPsd(Fixture(Array.Empty<byte>(), globalMask: mask));
        using var opened = DocumentIo.Open(fallback.Path);
        Assert.Equal(unchecked((int)0xff123456), opened.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.Contains(LayeredPsd.GetImportReport(opened).Notes, note => note.Contains("mask overlay"));
        mask[12] = 1; // the legacy global protected-color rendering mode
        using var global = new TemporaryPsd(Fixture(Array.Empty<byte>(), globalMask: mask));
        Assert.Contains("global Photoshop mask rendering", Assert.Throws<NotSupportedException>(() => DocumentIo.Open(global.Path)).Message);
    }

    // Minimal independent ICC v4 matrix/TRC fixture. Component triples
    // are the columns of the corresponding D50-adapted RGB matrix.
    private static byte[] IccBytes(bool wideGamut)
    {
        var matrix = wideGamut
            ? new double[,] { { .515102, .241182, -.0010494 }, { .291965, .692236, .0418818 }, { .157153, .0665819, .784378 } }
            : new double[,] { { .4360747, .2225045, .0139322 }, { .3850649, .7168786, .0971045 }, { .1430804, .0606169, .7141733 } };
        byte[] Xyz(double x, double y, double z) => Block(writer =>
        {
            writer.Write("XYZ "u8); U32(writer, 0);
            foreach (double value in new[] { x, y, z }) U32(writer, Fixed(value));
        });
        byte[] curve = Block(writer =>
        {
            writer.Write("para"u8); U32(writer, 0); U16(writer, 4); U16(writer, 0);
            foreach (double value in new[] { 2.4, 1 / 1.055, .055 / 1.055, 1 / 12.92, .04045, 0, 0 })
                U32(writer, Fixed(value));
        });
        (string Name, byte[] Payload)[] tags =
        [
            ("rXYZ", Xyz(matrix[0, 0], matrix[0, 1], matrix[0, 2])),
            ("gXYZ", Xyz(matrix[1, 0], matrix[1, 1], matrix[1, 2])),
            ("bXYZ", Xyz(matrix[2, 0], matrix[2, 1], matrix[2, 2])),
            ("wtpt", Xyz(.9642, 1, .8249)),
            ("rTRC", curve), ("gTRC", curve), ("bTRC", curve),
        ];
        int headerSize = 132 + tags.Length * 12;
        int profileSize = headerSize + tags.Sum(tag => tag.Payload.Length);
        var header = new byte[128];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), (uint)profileSize);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8, 4), 0x04300000);
        "mntrRGB XYZ "u8.CopyTo(header.AsSpan(12));
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(24, 2), 2026);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(28, 2), 1);
        "acsp"u8.CopyTo(header.AsSpan(36));
        Xyz(.9642, 1, .8249).AsSpan(8).CopyTo(header.AsSpan(68));
        return Block(writer =>
        {
            writer.Write(header);
            U32(writer, (uint)tags.Length);
            int offset = headerSize;
            foreach (var tag in tags)
            {
                writer.Write(Encoding.ASCII.GetBytes(tag.Name));
                U32(writer, (uint)offset); U32(writer, (uint)tag.Payload.Length);
                offset += tag.Payload.Length;
            }
            foreach (var tag in tags) writer.Write(tag.Payload);
        });
    }

    private static uint Fixed(double value) => unchecked((uint)(int)Math.Round(value * 65536.0));

    private static byte[] Resources(params (ushort Id, string Name, byte[] Payload)[] resources) => Block(writer =>
    {
        foreach (var item in resources)
        {
            writer.Write("8BIM"u8);
            U16(writer, item.Id);
            writer.Write((byte)item.Name.Length);
            writer.Write(Encoding.ASCII.GetBytes(item.Name));
            if (((item.Name.Length + 1) & 1) != 0) writer.Write((byte)0);
            Section(writer, item.Payload);
            if ((item.Payload.Length & 1) != 0) writer.Write((byte)0);
        }
    });

    private static byte[] Fixture(byte[] resources, string key = null, byte[] data = null, byte[] globalMask = null, bool compositeOnly = false)
    {
        byte[] channels = [0x12, 0x34, 0x56];
        byte[] layerInfo = Block(layer =>
        {
            U16(layer, 1); // one raster layer
            foreach (uint edge in new uint[] { 0, 0, 1, 1 }) U32(layer, edge);
            U16(layer, 3);
            for (ushort channel = 0; channel < 3; channel++)
            {
                U16(layer, channel);
                U32(layer, 3);
            }
            layer.Write("8BIMnorm"u8);
            layer.Write(new byte[] { 255, 0, 8, 0 });
            Section(layer, Block(extra =>
            {
                U32(extra, 0); // no mask
                U32(extra, 0); // no custom blend ranges
                extra.Write((byte)3); extra.Write("Ink"u8);
                if (key == null) return;
                extra.Write("8BIM"u8);
                extra.Write(Encoding.ASCII.GetBytes(key));
                Section(extra, data);
                if ((data.Length & 1) != 0) extra.Write((byte)0);
            }));
            foreach (byte value in channels) { U16(layer, 0); layer.Write(value); }
            if ((layer.BaseStream.Length & 1) != 0) layer.Write((byte)0);
        });
        return Block(writer =>
        {
            writer.Write("8BPS"u8); U16(writer, 1); writer.Write(new byte[6]); U16(writer, 3);
            U32(writer, 1); U32(writer, 1); U16(writer, 8); U16(writer, 3);
            U32(writer, 0);
            Section(writer, resources);
            Section(writer, compositeOnly ? Array.Empty<byte>() :
                Block(mask => { Section(mask, layerInfo); Section(mask, globalMask ?? Array.Empty<byte>()); }));
            U16(writer, 0); writer.Write(channels);
        });
    }

    private static void U16(BinaryWriter writer, ushort value) =>
        writer.Write(BinaryPrimitives.ReverseEndianness(value));
    private static void U32(BinaryWriter writer, uint value) =>
        writer.Write(BinaryPrimitives.ReverseEndianness(value));
    private static void Section(BinaryWriter writer, byte[] bytes)
    {
        U32(writer, checked((uint)bytes.Length)); writer.Write(bytes);
    }
    private static byte[] Block(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        write(writer);
        return stream.ToArray();
    }

    private static void WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(condition());
    }

    private sealed class TemporaryPsd : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "gmpdt-psd-report-" + Guid.NewGuid().ToString("N") + ".psd");
        internal TemporaryPsd(byte[] bytes) => File.WriteAllBytes(Path, bytes);
        public void Dispose() => File.Delete(Path);
    }
}
