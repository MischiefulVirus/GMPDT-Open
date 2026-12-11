// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class LegacyCodecPackExportTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "CodecFixtures", name);
    private static string? PackagePath()
    {
        var dir = Environment.GetEnvironmentVariable("GMPDT_CODEC_PACKAGES");
        if (!string.IsNullOrEmpty(dir)) { var p = Path.Combine(dir, "gmpdt-legacy-image-formats.gmpdtcodecs"); if (File.Exists(p)) return p; }
        var local = Path.Combine(AppContext.BaseDirectory, "CodecPackages", "gmpdt-legacy-image-formats.gmpdtcodecs");
        return File.Exists(local) ? local : null;
    }
    private static bool TryInstallLegacy(CodecPluginRegistry registry)
    {
        if (PackagePath() is not { } path) return false;
        registry.Install(path);
        return true;
    }
    private static readonly string[] Extensions = { "sgi", "ras", "xwd", "wbmp", "dcx", "avs", "mtv", "hrz" };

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
    public void InstalledPackExposesEightExplicitExportChoicesAndPreservesProjectSaveTypes()
    {
        if (PackagePath() == null) return;
        var folder = Directory.CreateTempSubdirectory("gmpdt-export-").FullName;
        try
        {
            using var codecs = new CodecPluginRegistry(folder);
            var baseline = MainWindow.ExportTypes(codecs);
            Assert.DoesNotContain(baseline, t => t.Patterns?.Contains("*.dcx") == true);
            Assert.True(TryInstallLegacy(codecs));
            var choices = MainWindow.ExportTypes(codecs);
            Assert.Equal(baseline.Length + 8, choices.Length);
            foreach (string ext in Extensions)
            {
                var choice = Assert.Single(choices, t => t.Patterns?.Contains("*." + ext) == true);
                Assert.Equal("my.picture." + ext, MainWindow.CompleteExportPath("my.picture." + ext, choice));
                Assert.Equal("image." + ext, MainWindow.CompleteExportPath("image", choice));
                Assert.False(DocumentIo.CanSave("." + ext));
            }
            Assert.DoesNotContain(choices, t => t.Patterns?.Contains("*.bw") == true);
            Assert.Equal("new.png", MainWindow.CompleteExportPath("new", null));
            codecs.StartupDisabled = true;
            Assert.Equal(baseline.Length, MainWindow.ExportTypes(codecs).Length);
        }
        finally { DeleteFolderRobust(folder); }
    }

    [AvaloniaFact]
    public void DownloadedPackExportsAllEightRealImagesAndConversionsWithoutModifyingOriginals()
    {
        if (PackagePath() == null) return;
        string temp = Directory.CreateTempSubdirectory("gmpdt-export-").FullName;
        try
        {
            using var registry = new CodecPluginRegistry(Path.Combine(temp, "settings"));
            Assert.True(TryInstallLegacy(registry));
            string outDir = Environment.GetEnvironmentVariable("GMPDT_CODEC_EXPORT_SMOKE_DIR") ?? Path.Combine(temp, "results");
            Directory.CreateDirectory(outDir);
            foreach (string ext in Extensions)
            {
                string input = Fixture("quadrants." + ext), output = Path.Combine(outDir, "quadrants." + ext);
                var original = File.ReadAllBytes(input);
                using var doc = DocumentIo.Open(input, registry);
                int history = doc.HI;
                var before = Px.Get(doc.Active.Bmp);
                using (var flat = doc.CopyExportComposite())
                {
                    Assert.Throws<InvalidOperationException>(() => DocumentIo.Export(doc, flat, input, registry));
                    DocumentIo.Export(doc, flat, output, registry, overwrite: false);
                }
                using var read = DocumentIo.Open(output, registry);
                Assert.Equal(doc.W, read.W);
                Assert.Equal(doc.H, read.H);
                Assert.Equal(before, Px.Get(read.Active.Bmp));
                Assert.Equal(original, File.ReadAllBytes(input));
                Assert.Null(doc.FilePath);
                Assert.Equal(history, doc.HI);
                Assert.False(doc.Dirty);
                // Exercise the real file writer with partial alpha as well as opaque golden files.
                using var alphaDoc = new Document(doc.W, doc.H);
                var pixels = new int[doc.W * doc.H];
                int[] swatch = { unchecked((int)0xff7f7f7f), 0x7f000000, unchecked((int)0x80ff0000), 0 };
                for (int y = 0; y < doc.H; y++)
                    for (int x = 0; x < doc.W; x++)
                        pixels[y * doc.W + x] = swatch[(x < doc.W / 2 ? 0 : 1) + (y < doc.H / 2 ? 0 : 2)];
                var layer = Px.Make(doc.W, doc.H);
                Px.Set(layer, pixels);
                alphaDoc.Layers.Add(new Layer(layer, "Alpha reference"));
                string alphaPath = Path.Combine(outDir, "alpha." + ext);
                using var alphaComposite = alphaDoc.CopyExportComposite();
                DocumentIo.Export(alphaDoc, alphaComposite, alphaPath, registry, overwrite: false);
                using var alphaRead = DocumentIo.Open(alphaPath, registry);
                Assert.Equal(pixels, Px.Get(alphaDoc.Active.Bmp));
                int[] rgb = Px.Get(alphaRead.Active.Bmp);
                if (ext is "sgi" or "avs") Assert.Equal(pixels, rgb);
                else Assert.All(rgb, px => Assert.Equal(255, (int)((uint)px >> 24)));
            }
        }
        finally { DeleteFolderRobust(temp); }
    }

    [AvaloniaFact]
    public void UninstalledWritersDoNotWriteAndInvalidConversionsLeaveExistingOutputIntact()
    {
        string folder = Directory.CreateTempSubdirectory("gmpdt-export-").FullName;
        try
        {
            using var codecs = new CodecPluginRegistry(Path.Combine(folder, "settings"));
            var doc = new Document(3, 2);
            using (doc)
            using (var image = Px.Make(3, 2))
            {
                var output = Path.Combine(folder, "existing.hrz");
                var sentinel = new byte[] { 1, 2, 3 };
                File.WriteAllBytes(output, sentinel);
                // No package installed: the extension is simply unknown to the
                // host (there is no built-in codec table anymore) and nothing is written.
                Assert.ThrowsAny<Exception>(() => DocumentIo.Export(doc, image, output, codecs));
                Assert.Equal(sentinel, File.ReadAllBytes(output));
                if (!TryInstallLegacy(codecs)) return;
                Assert.Throws<InvalidDataException>(() => DocumentIo.Export(doc, image, output, codecs));
                Assert.Equal(sentinel, File.ReadAllBytes(output));
                string other = Path.Combine(folder, "existing.mtv");
                File.WriteAllBytes(other, sentinel);
                Assert.ThrowsAny<IOException>(() => DocumentIo.Export(doc, image, other, codecs, overwrite: false));
                Assert.Equal(sentinel, File.ReadAllBytes(other));
                // Save() consults the Default registry, not this test's temp
                // registry. Either legitimate rejection proves the invariant
                // (nothing is written): NotSupportedException when the Default
                // registry knows .mtv as an export-only codec format, or
                // ArgumentException from the standard saver when it does not.
                // Any other exception type fails here rather than passing.
                var saveError = Assert.ThrowsAny<Exception>(() => DocumentIo.Save(doc, other));
                Assert.True(saveError is NotSupportedException or ArgumentException,
                    $"Save must reject .mtv by a documented path, not {saveError.GetType().Name}: {saveError.Message}");
                Assert.Equal(sentinel, File.ReadAllBytes(other));
                Assert.Throws<NotSupportedException>(() => DocumentIo.Export(doc, image, Path.Combine(folder, "mono.bw"), codecs));
                codecs.StartupDisabled = true;
                Assert.Throws<NotSupportedException>(() => DocumentIo.Export(doc, image, other, codecs));
            }
        }
        finally { DeleteFolderRobust(folder); }
    }
}
