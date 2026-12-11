// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using Avalonia.Headless.XUnit;
using Gmpdt.Codecs;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ModernCodecPackTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "ModernCodecFixtures", name);
    private static readonly string[] Formats = ["qoi", "qoy", "jls", "jxl", "jxr", "jp2", "j2k"];
    private static readonly string[] NativeFormats = ["bpg", "flif", "fuif", "jph", "heic", "avif"];
    private static string? PackagePath()
    {
        var dir = Environment.GetEnvironmentVariable("GMPDT_CODEC_PACKAGES");
        if (!string.IsNullOrEmpty(dir)) { var p = Path.Combine(dir, "gmpdt-modern-image-formats.gmpdtcodecs"); if (File.Exists(p)) return p; }
        var local = Path.Combine(AppContext.BaseDirectory, "CodecPackages", "gmpdt-modern-image-formats.gmpdtcodecs");
        return File.Exists(local) ? local : null;
    }
    private static int Argb(byte r, byte g, byte b, byte a = 255) =>
        unchecked((int)((uint)a << 24 | (uint)r << 16 | (uint)g << 8 | b));
    private static int OnWhite(int argb)
    {
        int alpha = (int)((uint)argb >> 24);
        if (alpha == 255) return argb;
        if (alpha == 0) return -1;
        int bias = 255 * (255 - alpha) + 127;
        int r = (((argb >> 16) & 255) * alpha + bias) / 255;
        int g = (((argb >> 8) & 255) * alpha + bias) / 255;
        int b = ((argb & 255) * alpha + bias) / 255;
        return unchecked((int)0xff000000) | r << 16 | g << 8 | b;
    }
    private static bool PreservesAlpha(string id) => id is "qoi" or "qoy" or "jxr" or "flif" or "fuif";

    // Worker processes release plugin file locks asynchronously on exit;
    // retry briefly instead of failing cleanup on a teardown race.
    private static void DeleteFolderRobust(string folder)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { Directory.Delete(folder, recursive: true); return; }
            catch (IOException) when (attempt < 50) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) when (attempt < 50) { Thread.Sleep(200); }
        }
    }

    [AvaloniaFact]
    public void PackEnablesFileOpenAndExportWithoutChangingBuiltInFormats()
    {
        if (PackagePath() is not { } pkg) return;
        string folder = Directory.CreateTempSubdirectory("gmpdt-modern-codec-").FullName;
        try
        {
            using var registry = new CodecPluginRegistry(folder);
            Assert.False(DocumentIo.CanOpen("image.qoy", registry));
            var installed = registry.Install(pkg);
            Assert.Equal(Formats.Concat(NativeFormats).Order(StringComparer.Ordinal),
                installed.Manifest.Codecs.Select(c => c.Id).Order(StringComparer.Ordinal));
            using var fresh = new CodecPluginRegistry(folder);
            foreach (string id in Formats)
            {
                string path = "image." + id;
                Assert.True(DocumentIo.CanOpen(path, fresh));
                if (ImageCodecs.CanOpen(path)) continue;
                Assert.Contains("*." + id, fresh.Patterns());
                Assert.Single(MainWindow.ExportTypes(fresh), item => item.Patterns?.Contains("*." + id) == true);
                Assert.False(DocumentIo.CanSave("." + id));
            }
            fresh.StartupDisabled = true;
            Assert.False(DocumentIo.CanOpen("image.qoy", fresh));
        }
        finally { DeleteFolderRobust(folder); }
    }

    [AvaloniaFact]
    public void InstalledNativeWorkersRoundTripFlatFlifAndFuif()
    {
        if (PackagePath() is not { } pkg) return;
        string folder = Directory.CreateTempSubdirectory("gmpdt-native-codec-").FullName;
        try
        {
            using var registry = new CodecPluginRegistry(Path.Combine(folder, "settings"));
            registry.Install(pkg);
            if (registry.GetCodec("flif") == null) return; // native workers unavailable on this platform
            using var document = new Document(17, 13);
            var layer = Px.Make(17, 13);
            document.Layers.Add(new Layer(layer, "Native format test"));
            var pixels = Enumerable.Range(0, 17 * 13).Select(i =>
                Argb((byte)(3 * i), (byte)(7 * i), (byte)i, (byte)(i % 3 == 0 ? 99 : 255))).ToArray();
            Px.Set(layer, pixels);
            foreach (string id in new[] { "flif", "fuif" })
            {
                var path = Path.Combine(folder, "image." + id);
                Assert.True(DocumentIo.CanOpen(path, registry));
                DocumentIo.Export(document, layer, path, registry, overwrite: false);
                using var roundTrip = DocumentIo.Open(path, registry);
                Assert.Equal(pixels, Px.Get(roundTrip.Active.Bmp));
                Assert.Null(roundTrip.FilePath);
            }
        }
        finally { DeleteFolderRobust(folder); }
    }

    [AvaloniaFact]
    public void OpensExternalFilesWithNativeDecoders()
    {
        string fixtures = Environment.GetEnvironmentVariable("GMPDT_NATIVE_CODEC_FIXTURES");
        if (string.IsNullOrEmpty(fixtures) || PackagePath() is not { } pkg) return;
        string folder = Directory.CreateTempSubdirectory("gmpdt-native-import-").FullName;
        try
        {
            using var registry = new CodecPluginRegistry(folder);
            registry.Install(pkg);
            foreach (var (id, width, height) in new[] { ("bpg", 31, 32), ("jph", 20, 20),
                         ("heic", 451, 461), ("avif", 256, 256) })
            {
                string path = Path.Combine(fixtures, "reference." + id);
                Assert.True(DocumentIo.CanOpen(path, registry), id);
                using var document = DocumentIo.Open(path, registry);
                Assert.Equal((width, height), (document.W, document.H));
                Assert.Null(document.FilePath);
                Assert.DoesNotContain(MainWindow.ExportTypes(registry), type =>
                    type.Patterns?.Contains("*." + id) == true);
            }
        }
        finally { DeleteFolderRobust(folder); }
    }

    [AvaloniaFact]
    public void ImportsAndExportsEachCodecWithExactPixelsOrItsDocumentedConversion()
    {
        if (PackagePath() is not { } pkg) return;
        const int width = 19, height = 17;
        string folder = Directory.CreateTempSubdirectory("gmpdt-modern-codec-").FullName;
        try
        {
            using var registry = new CodecPluginRegistry(Path.Combine(folder, "settings"));
            registry.Install(pkg);
            foreach (string id in Formats)
            {
                using var doc = new Document(width, height);
                var image = Px.Make(width, height);
                doc.Layers.Add(new Layer(image, "Pattern"));
                var pixels = new int[width * height];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        byte r = (byte)(x * 13), g = (byte)(y * 11), b = (byte)(x * 7 + y * 5);
                        byte a = (byte)((x + y) % 4 == 0 ? 128 : 255);
                        pixels[y * width + x] = id == "qoy"
                            ? Argb(r, r, r, a) : Argb(r, g, b, a);
                    }
                Px.Set(image, pixels);
                string path = Path.Combine(folder, "image." + id);
                DocumentIo.Export(doc, image, path, registry, overwrite: false);
                var expected = PreservesAlpha(id)
                    ? pixels : pixels.Select(OnWhite).ToArray();
                if (ImageCodecs.CanOpen(path)) continue; // standard codec handled it; plugin decode not involved
                var frame = registry.Decode(id, File.ReadAllBytes(path));
                Assert.Equal((width, height), (frame.Width, frame.Height));
                var rgba = new byte[width * height * 4];
                for (int i = 0, o = 0; i < pixels.Length; i++, o += 4)
                {
                    rgba[o] = (byte)(expected[i] >> 16); rgba[o + 1] = (byte)(expected[i] >> 8);
                    rgba[o + 2] = (byte)expected[i]; rgba[o + 3] = (byte)((uint)expected[i] >> 24);
                }
                Assert.True(rgba.SequenceEqual(frame.Rgba), id + " round trip changed pixels");
                using var imported = DocumentIo.Open(path, registry);
                Assert.Null(imported.FilePath);
                Assert.Equal(expected, Px.Get(imported.Active.Bmp));
                using var flat = imported.CopyExportComposite();
                Assert.Throws<InvalidOperationException>(() => DocumentIo.Export(imported, flat, path, registry));
            }
        }
        finally { DeleteFolderRobust(folder); }
    }

    [Theory]
    [InlineData("qoi")]
    [InlineData("jls")]
    [InlineData("jp2")]
    [InlineData("j2k")]
    public void ImportsIndependentlyEncodedRgbSamples(string id)
    {
        if (PackagePath() is not { } pkg) return;
        using var registry = new CodecPluginRegistry(Directory.CreateTempSubdirectory("gmpdt-modern-ref-").FullName);
        registry.Install(pkg);
        var frame = registry.Decode(id, File.ReadAllBytes(Fixture("reference." + id)));
        Assert.Equal((16, 12), (frame.Width, frame.Height));
        for (int i = 0; i < frame.Rgba.Length; i += 4)
        {
            int pixel = i / 4, x = pixel % frame.Width, y = pixel / frame.Width;
            Assert.Equal((byte)(x * 15), frame.Rgba[i]);
            Assert.Equal((byte)(y * 19), frame.Rgba[i + 1]);
            Assert.Equal((byte)(x * 7 + y * 3), frame.Rgba[i + 2]);
            Assert.Equal(255, frame.Rgba[i + 3]);
        }
    }

    [Fact]
    public void QuiteOkReadersRejectAChunkOverrunOrAnOversizeHeader()
    {
        if (PackagePath() is not { } pkg) return;
        using var registry = new CodecPluginRegistry(Directory.CreateTempSubdirectory("gmpdt-modern-qok-").FullName);
        registry.Install(pkg);
        byte[] qoi = [.. "qoif"u8, 0, 0, 0, 1, 0, 0, 0, 1, 3, 0, 0xc1, 0, 0, 0, 0, 0, 0, 0, 1];
        Assert.Throws<InvalidDataException>(() => registry.Decode("qoi", qoi));
        byte[] qoy = [.. "qoyf"u8, 0, 0, 0, 1, 0, 0, 0, 1, 3, 0, 0xfd, 0, 255, 255, 255, 255, 255, 255, 255, 255];
        Assert.Throws<InvalidDataException>(() => registry.Decode("qoy", qoy));
        BinaryPrimitives.WriteUInt32BigEndian(qoy.AsSpan(4), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => registry.Decode("qoy", qoy));
    }
}
