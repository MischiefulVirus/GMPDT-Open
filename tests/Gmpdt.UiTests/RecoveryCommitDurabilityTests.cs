// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class RecoveryCommitDurabilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABlockedPublishDoesNotPruneAnyPreviouslyRecoverableCopy(bool incremental)
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-recovery-commit-");
        try
        {
            var store = new RecoveryStore(directory.FullName);
            using var doc = new Document(2, 2, true);
            doc.Active.Bmp.SetPixel(0, 0, System.Drawing.Color.Red);
            doc.Touch();
            doc.Commit("Test color");
            using var snapshot = RecoveryStore.CopyCommitted(doc);
            var stamp = RecoveryStore.GetFrameStamp(doc);

            var oldest = RecoveryStore.NewFileName("Oldest good copy");
            string seed = Path.Combine(directory.FullName, oldest);
            store.Save(snapshot, oldest);
            File.SetLastWriteTimeUtc(seed, DateTime.UtcNow.AddDays(-16));
            for (int i = 1; i < RecoveryStore.MaxCopies; i++)
            {
                string path = Path.Combine(directory.FullName, RecoveryStore.NewFileName($"Copy {i}"));
                File.Copy(seed, path);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-i));
            }
            var before = store.List();
            Assert.Equal(RecoveryStore.MaxCopies, before.Count);

            // A directory named like the candidate makes the final atomic rename
            // fail after the archive is written, without depending on OS file locks.
            var next = RecoveryStore.NewFileName("New checkpoint");
            string destination = Path.Combine(directory.FullName, next);
            Directory.CreateDirectory(destination);
            var failure = Record.Exception(Publish);
            Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
            Assert.Equal(before.ToArray(), store.List().ToArray());
            Assert.Empty(directory.EnumerateFiles("*.recovery.tmp"));
            using (var restored = store.Restore(oldest))
                Assert.Equal(System.Drawing.Color.Red.ToArgb(), restored.Active.Bmp.GetPixel(0, 0).ToArgb());

            Directory.Delete(destination);
            Publish();
            var after = store.List();
            Assert.Equal(RecoveryStore.MaxCopies, after.Count);
            Assert.Contains(after, entry => entry.FileName == next);
            Assert.DoesNotContain(after, entry => entry.FileName == oldest);

            void Publish()
            {
                if (incremental) store.SaveIncremental(snapshot, next, stamp, baseline: null);
                else store.Save(snapshot, next);
            }
        }
        finally { directory.Delete(recursive: true); }
    }
}
