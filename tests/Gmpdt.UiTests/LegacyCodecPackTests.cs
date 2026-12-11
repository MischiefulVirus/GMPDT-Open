// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gmpdt.Codecs;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class LegacyCodecPackTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "CodecFixtures", name);
    private static string NewFolder() => Directory.CreateTempSubdirectory("gmpdt-codec-").FullName;

    // Built packages come from scripts/build-codec-packages.py via the
    // GMPDT_CODEC_PACKAGES directory (or a CodecPackages folder beside the
    // test binary). Codec behavior itself is covered end-to-end by
    // Gmpdt.CodecTests; these tests cover host integration and the manager UI.
    private static string? PackagePath(string name)
    {
        var dir = Environment.GetEnvironmentVariable("GMPDT_CODEC_PACKAGES");
        if (!string.IsNullOrEmpty(dir)) { var p = Path.Combine(dir, name); if (File.Exists(p)) return p; }
        var local = Path.Combine(AppContext.BaseDirectory, "CodecPackages", name);
        return File.Exists(local) ? local : null;
    }
    private static bool TryInstallLegacy(CodecPluginRegistry registry) =>
        PackagePath("gmpdt-legacy-image-formats.gmpdtcodecs") is { } path && InstallFile(registry, path);
    private static bool InstallFile(CodecPluginRegistry registry, string path)
    {
        registry.Install(path);
        return true;
    }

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

    [Fact]
    public void EnablingIsExplicitPersistentAndReversible()
    {
        if (PackagePath("gmpdt-legacy-image-formats.gmpdtcodecs") is not { } path) return;
        string folder = NewFolder();
        try
        {
            using var registry = new CodecPluginRegistry(folder);
            Assert.False(DocumentIo.CanOpen("image.sgi", registry));
            Assert.True(DocumentIo.CanOpen("image.png", registry));
            registry.Install(path);
            Assert.Throws<InvalidOperationException>(() => registry.Install(path));
            Assert.True(DocumentIo.CanOpen("image.RGB", registry));
            Assert.True(DocumentIo.CanOpen("image.SUN", registry));
            Assert.Contains("*.BW", registry.Patterns());
            using var fresh = new CodecPluginRegistry(folder);
            Assert.True(DocumentIo.CanOpen("image.ras", fresh));
            fresh.Remove("gmpdt-legacy-image-formats");
            Assert.False(DocumentIo.CanOpen("image.ras", fresh));
            Assert.Empty(new CodecPluginRegistry(folder).List());
            fresh.StartupDisabled = true;
            Assert.False(DocumentIo.CanOpen("image.sgi", fresh));
            Assert.Throws<InvalidOperationException>(() => fresh.Install(path));
            // Web drops have their own stricter trust boundary, even for ordinary-looking image links.
            Assert.False(WebImageImport.TryGetFileName(new Uri("https://example.org/image.sgi"), out _));
        }
        finally { DeleteFolderRobust(folder); }
    }

    [Fact]
    public void ManifestOnlyPacksAreRejected()
    {
        string folder = NewFolder();
        try
        {
            var path = Path.Combine(folder, "old.gmpdtcodecs");
            File.WriteAllText(path, "{\"schemaVersion\":1,\"name\":\"Demo\",\"codecs\":[\"sgi\"]}");
            using var registry = new CodecPluginRegistry(Path.Combine(folder, "settings"));
            Assert.ThrowsAny<Exception>(() => registry.Install(path));
            Assert.Empty(registry.List());
        }
        finally { DeleteFolderRobust(folder); }
    }

    [Fact]
    public void FileSizeAndDimensionsAreBoundedBeforeAllocation()
    {
        Assert.Throws<InvalidDataException>(() => CodecLimits.Default.PixelCount(100_000, 1));
        Assert.Throws<InvalidDataException>(() => CodecLimits.Default.PixelCount(8_000, 8_000));
        if (PackagePath("gmpdt-legacy-image-formats.gmpdtcodecs") is not { } path) return;
        using var registry = new CodecPluginRegistry(NewFolder());
        registry.Install(path);
        var fake = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(fake, uint.MaxValue);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(fake.AsSpan(4), 1);
        Assert.Throws<InvalidDataException>(() => registry.Decode("avs", fake));
        Assert.Throws<NotSupportedException>(() => registry.Decode("default", new byte[] { 0 }));
    }

    [Theory]
    [InlineData("sgi")]
    [InlineData("ras")]
    [InlineData("xwd")]
    [InlineData("wbmp")]
    [InlineData("dcx")]
    [InlineData("avs")]
    [InlineData("mtv")]
    [InlineData("hrz")]
    public void EntireFirstFrameMatchesIndependentPixelExpectations(string ext)
    {
        if (PackagePath("gmpdt-legacy-image-formats.gmpdtcodecs") is not { } path) return;
        using var registry = new CodecPluginRegistry(NewFolder());
        registry.Install(path);
        string name = "quadrants." + ext;
        using var goldens = JsonDocument.Parse(File.ReadAllBytes(Fixture("expected.json")));
        var expected = goldens.RootElement.GetProperty(name);
        var id = registry.ReaderFor(name);
        Assert.Equal(expected.GetProperty("codec").GetString(), id);
        var frame = registry.Decode(id, File.ReadAllBytes(Fixture(name)));
        Assert.Equal(expected.GetProperty("width").GetInt32(), frame.Width);
        Assert.Equal(expected.GetProperty("height").GetInt32(), frame.Height);
        var rgb = new byte[checked(frame.Width * frame.Height * 3)];
        for (int i = 0, o = 0; i < frame.Rgba.Length; i += 4, o += 3)
        {
            Assert.Equal(255, frame.Rgba[i + 3]);
            rgb[o] = frame.Rgba[i]; rgb[o + 1] = frame.Rgba[i + 1]; rgb[o + 2] = frame.Rgba[i + 2];
        }
        Assert.Equal(expected.GetProperty("firstPageRGB8SHA256").GetString(), Convert.ToHexString(SHA256.HashData(rgb)).ToLowerInvariant());
    }

    [AvaloniaFact]
    public void DeliveredPackOpensAllEightAndSavesEditableCopiesAsPng()
    {
        if (PackagePath("gmpdt-legacy-image-formats.gmpdtcodecs") is not { } path) return;
        string folder = NewFolder();
        try
        {
            using var registry = new CodecPluginRegistry(Path.Combine(folder, "settings"));
            registry.Install(path);
            foreach (string ext in new[] { "sgi", "ras", "xwd", "wbmp", "dcx", "avs", "mtv", "hrz" })
            {
                string sample = Fixture("quadrants." + ext);
                Assert.True(DocumentIo.CanOpen(sample, registry));
                using var doc = DocumentIo.Open(sample, registry);
                Assert.Equal(ext == "hrz" ? 256 : 8, doc.W);
                Assert.Null(doc.FilePath);
                Assert.False(DocumentIo.CanSave("." + ext));
                int pixel = doc.Active.Bmp.GetPixel(0, 0).ToArgb();
                string copy = Path.Combine(folder, "import-" + ext + ".png");
                DocumentIo.Save(doc, copy);
                using var reopened = DocumentIo.Open(copy, registry);
                Assert.Equal(pixel, reopened.Active.Bmp.GetPixel(0, 0).ToArgb());
            }
            registry.Remove("gmpdt-legacy-image-formats");
            Assert.ThrowsAny<Exception>(() => DocumentIo.Open(Fixture("quadrants.sgi"), registry));
        }
        finally { DeleteFolderRobust(folder); }
    }

    [AvaloniaFact]
    public void ActualManagerRequiresConsentThenListsAndRemovesPack()
    {
        if (PackagePath("gmpdt-legacy-image-formats.gmpdtcodecs") is not { } path) return;
        string folder = NewFolder();
        var owner = new Window { Width = 640, Height = 480 };
        owner.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            using var registry = new CodecPluginRegistry(folder);
            var declined = MainWindow.ReviewImageCodecPackAsync(owner, registry, path);
            if (declined.IsFaulted) declined.GetAwaiter().GetResult();
            Click(Owned(owner, "Install codec package"), "Cancel");
            Pump(() => declined.IsCompletedSuccessfully);
            Assert.Empty(registry.List());
            var accepted = MainWindow.ReviewImageCodecPackAsync(owner, registry, path);
            var review = Owned(owner, "Install codec package");
            Assert.Contains(review.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("sgi") == true);
            Click(review, "OK");
            Pump(() => accepted.IsCompletedSuccessfully);
            var pack = Assert.Single(registry.List());
            var showing = MainWindow.ShowImageCodecPacksAsync(owner, registry);
            var manager = Owned(owner, "Image Codec Packs");
            Assert.Contains(manager.GetVisualDescendants().OfType<TextBlock>(), t => t.Text != null && t.Text.StartsWith(pack.Manifest.Name, StringComparison.Ordinal));
            Click(manager, "Remove");
            Click(Owned(manager, "Remove codec package"), "OK");
            Pump(() => registry.List().Length == 0);
            Click(manager, "Close");
            Pump(() => showing.IsCompletedSuccessfully);
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
            owner.Close();
            DeleteFolderRobust(folder);
        }

        static Window Owned(Window owner, string title)
        {
            Pump(() => owner.OwnedWindows.Any(w => w.Title == title),
                () => "wanted '" + title + "' owned=[" + string.Join(", ", owner.OwnedWindows.Select(w => w.Title)) + "]");
            var dialog = owner.OwnedWindows.Single(w => w.Title == title);
            Dispatcher.UIThread.RunJobs();
            return dialog;
        }
        static void Click(Window window, string name)
        {
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, name));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        static void Pump(Func<bool> condition, Func<string>? detail = null)
        {
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && deadline.Elapsed < TimeSpan.FromSeconds(3))
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }
            Assert.True(condition(), "The expected codec manager action did not finish. " + (detail?.Invoke() ?? ""));
        }
    }

    [Fact]
    public void BasicAvsPreservesAlphaAndMtvStopsAfterFirstFrame()
    {
        if (PackagePath("gmpdt-legacy-image-formats.gmpdtcodecs") is not { } path) return;
        using var registry = new CodecPluginRegistry(NewFolder());
        registry.Install(path);
        var avs = new byte[] { 0, 0, 0, 1, 0, 0, 0, 1, 63, 0xaa, 0xbb, 0xcc };
        var avsImg = registry.Decode("avs", avs);
        Assert.Equal(new byte[] { 0xaa, 0xbb, 0xcc, 0x3f }, avsImg.Rgba);
        var two = new byte[] { 49, 32, 49, 10, 1, 2, 3, 49, 32, 49, 10, 4, 5, 6 };
        var mtv = registry.Decode("mtv", two);
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, mtv.Rgba);
    }
}
