// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class LegacyCodecPackTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "CodecFixtures", name);
    private static string NewFolder() => Directory.CreateTempSubdirectory("gmpdt-codec-").FullName;
    private static ImageCodecPack Pack(string name, params string[] codecs) =>
        ImageCodecPack.Parse(JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, name, codecs }));

    [Fact]
    public void EnablingIsExplicitPersistentAndReversibleForOverlappingPacks()
    {
        string folder = NewFolder();
        try
        {
            var registry = new ImageCodecRegistry(folder);
            Assert.False(DocumentIo.CanOpen("image.sgi", registry));
            Assert.True(DocumentIo.CanOpen("image.png", registry));
            var a = Pack("Demo", "sgi", "sun"); var b = Pack("Subset", "sgi");
            Assert.True(registry.Install(a));
            Assert.False(registry.Install(Pack("Demo", "sun", "sgi")));
            Assert.True(registry.Install(b));
            Assert.True(DocumentIo.CanOpen("image.RGB", registry));
            Assert.True(DocumentIo.CanOpen("image.SUN", registry));
            Assert.False(DocumentIo.CanOpen("image.xwd", registry));
            Assert.Contains("*.BW", registry.Patterns());
            var fresh = new ImageCodecRegistry(folder);
            Assert.True(DocumentIo.CanOpen("image.ras", fresh));
            fresh.Remove(a);
            Assert.False(DocumentIo.CanOpen("image.ras", fresh));
            Assert.True(DocumentIo.CanOpen("image.sgi", fresh));
            fresh.StartupDisabled = true;
            Assert.False(DocumentIo.CanOpen("image.sgi", fresh));
            Assert.Empty(fresh.Patterns());
            Assert.Throws<InvalidOperationException>(() => fresh.Install(a));
            fresh.StartupDisabled = false;
            fresh.Remove(b);
            Assert.Empty(new ImageCodecRegistry(folder).List());
            // Web drops have their own stricter trust boundary, even for ordinary-looking image links.
            Assert.False(WebImageImport.TryGetFileName(new Uri("https://example.org/image.sgi"), out _));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("""{"schemaVersion":1.0,"name":"Demo","codecs":["sgi"]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Demo","codecs":["sgi","sgi"]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Demo","codecs":["SGI"]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Demo","codecs":["png"]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Demo","codecs":[]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Demo","codecs":["sgi"],"codecs":["sun"]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Demo","codecs":["sgi"],"path":"anything"}""")]
    [InlineData("""{"schemaVersion":1,"name":"../Demo","codecs":["sgi"]}""")]
    [InlineData("""{"schemaVersion":1,"name":" -","codecs":["sgi"]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Demo","codecs":["sgi"],}""")]
    [InlineData("""{"name":"Demo","codecs":["sgi"]}""")]
    public void PackCannotAddUnreviewedReadersOrOverrideFileAssociations(string json) =>
        Assert.Throws<InvalidDataException>(() => ImageCodecPack.Parse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void FileSizeAndDimensionsAreBoundedBeforeAllocation()
    {
        Assert.Throws<InvalidDataException>(() => ImageCodecPack.Parse(new byte[ImageCodecPack.MaxBytes + 1]));
        Assert.Throws<InvalidDataException>(() => LegacyRasterDecoder.PixelCount(100_000, 1));
        Assert.Throws<InvalidDataException>(() => LegacyRasterDecoder.PixelCount(8_000, 8_000));
        var fake = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(fake, uint.MaxValue);
        BinaryPrimitives.WriteUInt32BigEndian(fake.AsSpan(4), 1);
        Assert.Throws<InvalidDataException>(() => LegacyRasterDecoder.Decode("avs", fake));
        foreach (var reader in ImageCodecPack.Readers)
            Assert.Throws<InvalidDataException>(() => LegacyRasterDecoder.Decode(reader.Id, new byte[] { 0 }));
        Assert.Throws<NotSupportedException>(() => LegacyRasterDecoder.Decode("default", new byte[] { 0 }));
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
        string name = "quadrants." + ext;
        using var goldens = JsonDocument.Parse(File.ReadAllBytes(Fixture("expected.json")));
        var expected = goldens.RootElement.GetProperty(name);
        var id = ImageCodecRegistry.ReaderFor(name);
        Assert.Equal(expected.GetProperty("codec").GetString(), id);
        var frame = LegacyRasterDecoder.Decode(id, File.ReadAllBytes(Fixture(name)));
        Assert.Equal(expected.GetProperty("width").GetInt32(), frame.Width);
        Assert.Equal(expected.GetProperty("height").GetInt32(), frame.Height);
        var rgb = new byte[checked(frame.Width * frame.Height * 3)];
        for (int i = 0; i < frame.Argb.Length; i++)
        {
            int argb = frame.Argb[i];
            Assert.Equal(255u, (uint)argb >> 24);
            rgb[i * 3] = (byte)(argb >> 16); rgb[i * 3 + 1] = (byte)(argb >> 8); rgb[i * 3 + 2] = (byte)argb;
        }
        Assert.Equal(expected.GetProperty("firstPageRGB8SHA256").GetString(), Convert.ToHexString(SHA256.HashData(rgb)).ToLowerInvariant());
    }

    [AvaloniaFact]
    public void DeliveredPackOpensAllEightAndSavesEditableCopiesAsPng()
    {
        string folder = NewFolder();
        try
        {
            var registry = new ImageCodecRegistry(Path.Combine(folder, "settings"));
            var pack = ImageCodecPack.ReadFile(Environment.GetEnvironmentVariable("GMPDT_CODEC_SMOKE_PACK") ?? Fixture("legacy-image-formats.gmpdtcodecs"));
            Assert.True(registry.Install(pack));
            foreach (string ext in new[] { "sgi", "ras", "xwd", "wbmp", "dcx", "avs", "mtv", "hrz" })
            {
                string path = Fixture("quadrants." + ext);
                Assert.True(DocumentIo.CanOpen(path, registry));
                using var doc = DocumentIo.Open(path, registry);
                Assert.Equal(ext == "hrz" ? 256 : 8, doc.W);
                Assert.Null(doc.FilePath);
                Assert.False(DocumentIo.CanSave("." + ext));
                int pixel = doc.Active.Bmp.GetPixel(0, 0).ToArgb();
                string copy = Path.Combine(folder, "import-" + ext + ".png");
                DocumentIo.Save(doc, copy);
                using var reopened = DocumentIo.Open(copy, registry);
                Assert.Equal(pixel, reopened.Active.Bmp.GetPixel(0, 0).ToArgb());
            }
            registry.Remove(pack);
            Assert.Throws<NotSupportedException>(() => DocumentIo.Open(Fixture("quadrants.sgi"), registry));
        }
        finally { Directory.Delete(folder, true); }
    }

    [AvaloniaFact]
    public void ActualManagerRequiresConsentThenListsAndRemovesPack()
    {
        string folder = NewFolder();
        var owner = new Window { Width = 640, Height = 480 };
        owner.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var registry = new ImageCodecRegistry(folder);
            var path = Fixture("legacy-image-formats.gmpdtcodecs");
            var declined = MainWindow.ReviewImageCodecPackAsync(owner, registry, path);
            if (declined.IsFaulted) declined.GetAwaiter().GetResult();
            Click(Owned(owner, "Enable image formats"), "Cancel");
            Pump(() => declined.IsCompletedSuccessfully);
            Assert.Empty(registry.List());
            var accepted = MainWindow.ReviewImageCodecPackAsync(owner, registry, path);
            var review = Owned(owner, "Enable image formats");
            Assert.Contains(review.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("X Window Dump") == true);
            Click(review, "OK");
            Pump(() => accepted.IsCompletedSuccessfully);
            var pack = Assert.Single(registry.List());
            var showing = MainWindow.ShowImageCodecPacksAsync(owner, registry);
            var manager = Owned(owner, "Image Codec Packs");
            Assert.Contains(manager.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == pack.Name);
            Click(manager, "Remove");
            Click(Owned(manager, "Remove codec pack"), "OK");
            Pump(() => registry.List().Length == 0);
            Click(manager, "Close");
            Pump(() => showing.IsCompletedSuccessfully);
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
            owner.Close();
            Directory.Delete(folder, true);
        }

        static Window Owned(Window owner, string title)
        {
            Pump(() => owner.OwnedWindows.Any(w => w.Title == title));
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
        static void Pump(Func<bool> condition)
        {
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && deadline.Elapsed < TimeSpan.FromSeconds(3))
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }
            Assert.True(condition(), "The expected codec manager action did not finish.");
        }
    }

    [Fact]
    public void BasicAvsPreservesAlphaAndMtvStopsAfterFirstFrame()
    {
        var avs = new byte[] { 0, 0, 0, 1, 0, 0, 0, 1, 63, 0xaa, 0xbb, 0xcc };
        Assert.Equal(0x3faabbcc, LegacyRasterDecoder.Decode("avs", avs).Argb.Single());
        var two = new byte[] { 49, 32, 49, 10, 1, 2, 3, 49, 32, 49, 10, 4, 5, 6 };
        Assert.Equal(unchecked((int)0xff010203), LegacyRasterDecoder.Decode("mtv", two).Argb.Single());
    }
}
