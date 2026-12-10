// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class IncrementalRecoveryTests
{
    [Fact]
    public void OneLayerEditWritesOnlyItsPayloadAndMetadataOnlyEditRewritesNoRaster()
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-recovery-delta-");
        try
        {
            var store = new RecoveryStore(directory.FullName);
            string name = RecoveryStore.NewFileName("Layer fixture");
            string basis = Path.Combine(directory.FullName, name), delta = basis + ".delta";
            using var doc = Fixture();
            var state = Save(store, doc, name);
            var original = File.ReadAllBytes(basis);
            var timestamp = File.GetLastWriteTimeUtc(basis);
            Assert.False(File.Exists(delta));

            doc.Active.Bmp.SetPixel(7, 19, SD.Color.Red);
            doc.Touch();
            doc.Commit("Edit one layer");
            var second = Save(store, doc, name, state);
            Assert.Same(state, second);
            Assert.Equal(original, File.ReadAllBytes(basis));
            Assert.Equal(timestamp, File.GetLastWriteTimeUtc(basis));
            long deltaBytes = new FileInfo(delta).Length;
            Assert.True(deltaBytes < original.Length / 2, $"Delta {deltaBytes:n0} bytes; base {original.Length:n0} bytes.");
            using (var archive = ZipFile.OpenRead(delta))
                Assert.Equal(new[] { "data/layer2.png" }, archive.Entries.Select(entry => entry.FullName).Where(n => n.StartsWith("data/")));
            Assert.Equal(original.Length + deltaBytes, Assert.Single(store.List()).Bytes);
            using (var restored = new RecoveryStore(directory.FullName).Restore(name))
            {
                Assert.Equal(3, restored.Layers.Count);
                Assert.Equal(SD.Color.Red.ToArgb(), restored.Layers[2].Bmp.GetPixel(7, 19).ToArgb());
                Assert.Equal(Px.Get(doc.Layers[0].Bmp), Px.Get(restored.Layers[0].Bmp));
                Assert.Equal(Px.Get(doc.Layers[1].Bmp), Px.Get(restored.Layers[1].Bmp));
                Assert.Null(restored.FilePath);
            }

            doc.Undo();
            doc.Layers[0].Name = "Renamed without writing layer pixels";
            doc.Commit("Rename", pixels: false);
            Assert.Same(state, Save(store, doc, name, state));
            Assert.True(new FileInfo(delta).Length < 4096);
            using (var archive = ZipFile.OpenRead(delta))
                Assert.DoesNotContain(archive.Entries, entry => entry.FullName.StartsWith("data/"));
            using (var restored = store.Restore(name))
            {
                Assert.Equal("Renamed without writing layer pixels", restored.Layers[0].Name);
                Assert.Equal(doc.Active.Bmp.GetPixel(7, 19).ToArgb(), restored.Active.Bmp.GetPixel(7, 19).ToArgb());
            }

            doc.AddLayer();
            var rebased = Save(store, doc, name, state);
            Assert.NotEqual(state.Generation, rebased.Generation);
            Assert.False(File.Exists(delta));
            using var after = store.Restore(name);
            Assert.Equal(4, after.Layers.Count);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void MissingOrWrongGenerationDeltaFallsBackAndManagedDeleteRemovesBothFiles()
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-recovery-delta-");
        try
        {
            var store = new RecoveryStore(directory.FullName);
            string name = RecoveryStore.NewFileName("Base");
            string path = Path.Combine(directory.FullName, name);
            string delta = path + ".delta";
            using var doc = Fixture();
            var original = doc.Active.Bmp.GetPixel(7, 19).ToArgb();
            var state = Save(store, doc, name);
            doc.Active.Bmp.SetPixel(7, 19, SD.Color.Blue);
            doc.Touch();
            doc.Commit("One-layer painting");
            Assert.Same(state, Save(store, doc, name, state));

            using (var archive = ZipFile.Open(delta, ZipArchiveMode.Update))
                archive.GetEntry("data/layer2.png")!.Delete();
            using (var restored = store.Restore(name))
                Assert.Equal(original, restored.Active.Bmp.GetPixel(7, 19).ToArgb());

            Assert.Same(state, Save(store, doc, name, state));
            using (var archive = ZipFile.Open(delta, ZipArchiveMode.Update))
            {
                var entry = archive.GetEntry("gmpdt/recovery/delta")!;
                entry.Delete();
                using var header = archive.CreateEntry("gmpdt/recovery/delta").Open();
                header.Write(new byte[19]);
            }
            using (var restored = store.Restore(name))
                Assert.Equal(original, restored.Active.Bmp.GetPixel(7, 19).ToArgb());

            string unrelated = Path.Combine(directory.FullName, "unrelated.recovery.ora.delta");
            File.WriteAllText(unrelated, "keep");
            store.Delete(name);
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(delta));
            Assert.Equal("keep", File.ReadAllText(unrelated));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void ADirectoryAtTheRecoveryPathDoesNotDiscardTheSidecar()
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-recovery-delta-");
        try
        {
            var store = new RecoveryStore(directory.FullName);
            string name = RecoveryStore.NewFileName("Directory");
            string path = Path.Combine(directory.FullName, name);
            Directory.CreateDirectory(path);
            File.WriteAllText(path + ".delta", "keep");
            Assert.Throws<IOException>(() => store.Delete(name));
            Assert.True(Directory.Exists(path));
            Assert.Equal("keep", File.ReadAllText(path + ".delta"));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void WindowsDeleteSharingFailureKeepsTheLatestRecoverableEdit()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Windows-only file deletion sharing semantics.");
        var directory = Directory.CreateTempSubdirectory("gmpdt-recovery-delta-");
        try
        {
            var store = new RecoveryStore(directory.FullName);
            string name = RecoveryStore.NewFileName("Locked base");
            string path = Path.Combine(directory.FullName, name);
            using var doc = Fixture();
            var state = Save(store, doc, name);
            doc.Active.Bmp.SetPixel(7, 19, SD.Color.Blue);
            doc.Touch();
            doc.Commit("One-layer painting");
            Assert.Same(state, Save(store, doc, name, state));

            using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<IOException>(() => store.Delete(name));

            using (var restored = store.Restore(name))
                Assert.Equal(SD.Color.Blue.ToArgb(), restored.Active.Bmp.GetPixel(7, 19).ToArgb());

            store.Delete(name);
            Assert.Empty(store.List());
            Assert.False(File.Exists(path + ".delta"));
        }
        finally { directory.Delete(recursive: true); }
    }

    private static Document Fixture()
    {
        var document = new Document(256, 256, false) { Name = "Base art" };
        document.AddLayer(false);
        document.AddLayer(false);
        var random = new Random(8102);
        foreach (var layer in document.Layers)
            Px.Set(layer.Bmp, Enumerable.Range(0, document.W * document.H)
                .Select(_ => unchecked((int)0xFF000000) | random.Next(1 << 24)).ToArray());
        document.TouchAll();
        document.Commit("Random opaque pixels");
        return document;
    }

    private static RecoveryStore.BaseRevision Save(RecoveryStore store, Document doc, string name,
        RecoveryStore.BaseRevision baseline = null)
    {
        var stamp = RecoveryStore.GetFrameStamp(doc);
        using var copy = RecoveryStore.CopyCommitted(doc);
        return store.SaveIncremental(copy, name, stamp, baseline);
    }
}
