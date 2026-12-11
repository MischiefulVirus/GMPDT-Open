// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class RecoveryTests
{
    [Fact]
    public void CopiesFreezeTheLastCommittedLayerStateAndKeepTheOriginalSaveDestination()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-recovery-test-");
        try
        {
            string original = Path.Combine(temp.FullName, "original.ora");
            File.WriteAllText(original, "original file");
            var store = new RecoveryStore(Path.Combine(temp.FullName, "backups"));
            using var doc = new Document(3, 3, true) { Name = "Original name", FilePath = original };
            doc.AddLayer();
            doc.Active.Name = "Ink";
            doc.Active.Bmp.SetPixel(1, 2, SD.Color.Blue);
            doc.Active.RasterMask = new byte[] { 0, 0, 0, 0, 0, 0, 0, 255, 0 };
            doc.Active.Opacity = .75f;
            doc.Touch();
            doc.Commit("Add blue ink");
            int activeHistory = doc.HI;

            // A pointer gesture touching live pixels is not yet a committed edit.
            doc.Active.Bmp.SetPixel(1, 2, SD.Color.Red);
            doc.Touch();
            using var snapshot = RecoveryStore.CopyCommitted(doc);
            string file = RecoveryStore.NewFileName(doc.Name);
            store.Save(snapshot, file);
            using (var archive = ZipFile.OpenRead(Path.Combine(temp.FullName, "backups", file)))
                Assert.Null(archive.GetEntry("mergedimage.png"));
            using var loaded = store.Restore(Assert.Single(store.List()).FileName);

            Assert.Equal("original file", File.ReadAllText(original));
            Assert.Equal(original, doc.FilePath);
            Assert.Equal(activeHistory, doc.HI);
            Assert.Equal(SD.Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(1, 2).ToArgb());
            Assert.Equal("Original name (Recovered)", loaded.Name);
            Assert.Null(loaded.FilePath);
            Assert.True(loaded.Dirty);
            Assert.Equal(new[] { "Background", "Ink" }, loaded.Layers.Select(layer => layer.Name));
            Assert.Equal(SD.Color.Blue.ToArgb(), loaded.Active.Bmp.GetPixel(1, 2).ToArgb());
            Assert.Equal(doc.Active.RasterMask, loaded.Active.RasterMask);
            Assert.Equal(.75f, loaded.Active.Opacity);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void RecoveryRestoresCompactInkMaskAndIccAndFallsBackIfOptionalEntriesAreInvalid()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-recovery-extensions-");
        try
        {
            var store = new RecoveryStore(temp.FullName);
            using var doc = new Document(3, 2, false);
            var layer = doc.Active;
            layer.Bmp.SetPixel(1, 0, SD.Color.FromArgb(240, 255, 0, 50));
            layer.Ink = CompactInkRaster.FromProjection(layer.Bmp, 8, 0xB05510);
            layer.RasterMask = new byte[] { 0, 128, 255, 0, 0, 255 };
            byte[] icc = new byte[132];
            BinaryPrimitives.WriteInt32BigEndian(icc, icc.Length);
            "prtr"u8.CopyTo(icc.AsSpan(12)); "CMYK"u8.CopyTo(icc.AsSpan(16)); "acsp"u8.CopyTo(icc.AsSpan(36));
            doc.PrintProfile = new CmykPrintProfile("Example press", icc);
            doc.Touch();
            doc.Commit("Fixture");
            using var snapshot = RecoveryStore.CopyCommitted(doc);
            string name = RecoveryStore.NewFileName("Press sketch"), path = Path.Combine(temp.FullName, name);
            store.Save(snapshot, name);
            using (var restored = store.Restore(name))
            {
                Assert.Equal(8, restored.Active.Ink.Depth);
                Assert.Equal(240, restored.Active.Ink.CoverageAt(1));
                Assert.Equal(0xB05510, restored.Active.Ink.InkRgb);
                Assert.Equal(layer.RasterMask, restored.Active.RasterMask);
                Assert.Equal("Example press", restored.PrintProfile.Name);
                Assert.Equal(icc, restored.PrintProfile.Data.ToArray());
                Assert.Null(restored.FilePath);
            }

            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string inkEntry = "gmpdt/ink/layer0.ink";
                zip.GetEntry(inkEntry)!.Delete();
                // A generated malformed extension; standard pixels are still recoverable.
                using (var invalid = zip.CreateEntry(inkEntry).Open()) invalid.Write(new byte[26]);
                zip.GetEntry(Ora.PrintProfileEntry)!.Delete();
                using var tooShort = zip.CreateEntry(Ora.PrintProfileEntry).Open();
                tooShort.WriteByte(0);
            }
            using var fallback = store.Restore(name);
            Assert.Null(fallback.Active.Ink);
            Assert.Null(fallback.PrintProfile);
            Assert.Equal(240, fallback.Active.Bmp.GetPixel(1, 0).A);
            Assert.Equal(layer.RasterMask, fallback.Active.RasterMask);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void RetentionAndDeletionAreRestrictedToManagedNames()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-recovery-test-");
        try
        {
            var store = new RecoveryStore(temp.FullName);
            string unrelated = Path.Combine(temp.FullName, "personal.recovery.ora");
            File.WriteAllText(unrelated, "keep");
            Assert.False(store.Enabled);
            store.SetEnabled(true);
            Assert.True(new RecoveryStore(temp.FullName).Enabled);
            store.SetEnabled(false);
            Assert.False(store.Enabled);

            var time = DateTime.UtcNow.AddDays(-1);
            for (int i = 0; i < RecoveryStore.MaxCopies + 3; i++)
            {
                var name = RecoveryStore.NewFileName("Stroke " + i);
                string path = Path.Combine(temp.FullName, name);
                File.WriteAllText(path, "fixture");
                File.SetLastWriteTimeUtc(path, time.AddMinutes(i));
            }

            var expired = Path.Combine(temp.FullName, RecoveryStore.NewFileName("Expired"));
            File.WriteAllText(expired, "fixture");
            File.SetLastWriteTimeUtc(expired, DateTime.UtcNow.AddDays(-16));
            using var doc = new Document(1, 1, true);
            using var copy = RecoveryStore.CopyCommitted(doc);
            var current = RecoveryStore.NewFileName(new string('x', 47) + " truncated");
            store.Save(copy, current);

            Assert.False(File.Exists(expired));
            Assert.Equal(RecoveryStore.MaxCopies, store.List().Count);
            Assert.Equal(current, store.List()[0].FileName);
            Assert.Equal("keep", File.ReadAllText(unrelated));
            Assert.Throws<ArgumentException>(() => store.Delete("personal.recovery.ora"));
            Assert.Throws<ArgumentException>(() => store.Restore("../" + current));
            store.Delete(current);
            Assert.DoesNotContain(store.List(), entry => entry.FileName == current);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void InvalidRecoveryDimensionsAreRejectedBeforePixelDecode()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-recovery-test-");
        try
        {
            var store = new RecoveryStore(temp.FullName);
            var name = RecoveryStore.NewFileName("Unsupported");
            using (var zip = ZipFile.Open(Path.Combine(temp.FullName, name), ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("stack.xml").Open());
                writer.Write("<image w='99999999' h='99999999'><stack><layer src='no.png'/></stack></image>");
            }
            Assert.Throws<InvalidDataException>(() => store.Restore(name));
        }
        finally { temp.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task OptInTimerAndRecoveryDialogOpenAnUnsavedTabWithoutTouchingTheOriginal()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-recovery-ui-test-");
        var window = new MainWindow();
        Document original = null;
        window.Show();
        try
        {
            var store = new RecoveryStore(Path.Combine(temp.FullName, "copies"));
            window.ConfigureRecoveryStore(store);
            var view = window.FindControl<DocumentView>("View")!;
            original = view.Document;
            original.Name = "Reference doodle";
            var source = Path.Combine(temp.FullName, "source.ora");
            File.WriteAllText(source, "do not overwrite");
            original.FilePath = source;
            original.Active.Bmp.SetPixel(52, 28, SD.Color.Red);
            original.Touch();
            original.Commit("Paint");

            var menu = window.GetLogicalDescendants().OfType<MenuItem>()
                .First(i => Equals(i.Header, "_File"));
            var recovery = Assert.Single(menu.Items.OfType<MenuItem>().Where(i => AutomationProperties.GetName(i) == "Recovery"));
            Assert.DoesNotContain(recovery.Items.OfType<MenuItem>(), i =>
                AutomationProperties.GetName(i) == "Auto-save Recovery Copies");
            var settings = window.ShowEditorSettingsAsync("recovery");
            Dispatcher.UIThread.RunJobs();
            var settingsDialog = Assert.Single(window.OwnedWindows);
            var setting = Assert.Single(settingsDialog.GetVisualDescendants().OfType<CheckBox>(),
                item => Equals(item.Content, "Auto-save Recovery Copies"));
            Assert.Contains(settingsDialog.GetVisualDescendants().OfType<TextBlock>(), text =>
                text.Text?.Contains("Recovery does not cover 16-bit tabs") == true);
            Assert.False(setting.IsChecked);
            await window.OnRecoveryTickAsync();
            Assert.Empty(store.List());

            store.SetEnabled(true);
            window.ConfigureRecoveryStore(store);
            Assert.True(setting.IsChecked);
            settingsDialog.Close();
            await settings;
            await window.OnRecoveryTickAsync();
            var saved = Assert.Single(store.List());
            await window.OnRecoveryTickAsync();
            Assert.Equal(saved, Assert.Single(store.List()));

            var browse = window.ShowRecoveryCopiesAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("Recovery Copies", dialog.Title);
            var open = Assert.Single(dialog.GetVisualDescendants().OfType<Button>()
                .Where(button => Equals(button.Content, "Open Recovered Copy")));
            await WaitForRecoveryListAsync(() => open.IsEnabled);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await browse;

            Assert.NotSame(original, view.Document);
            Assert.Equal("Reference doodle (Recovered)", view.Document.Name);
            Assert.True(view.Document.Dirty);
            Assert.Null(view.Document.FilePath);
            Assert.Equal(SD.Color.Red.ToArgb(), view.Document.Active.Bmp.GetPixel(52, 28).ToArgb());
            Assert.Equal("do not overwrite", File.ReadAllText(source));
            Assert.Equal(source, original.FilePath);
            Assert.True(original.Dirty);
        }
        finally
        {
            original?.MarkSaved();
            window.FindControl<DocumentView>("View")?.Document?.MarkSaved();
            window.Close();
            temp.Delete(recursive: true);
        }
    }
    [AvaloniaFact]
    public async Task Empty_Recovery_Browser_Keeps_Actions_Disabled_And_Can_Close()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-recovery-empty-");
        var window = new MainWindow();
        window.Show();
        try
        {
            window.ConfigureRecoveryStore(new RecoveryStore(Path.Combine(temp.FullName, "copies")));
            var browse = window.ShowRecoveryCopiesAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            var buttons = dialog.GetVisualDescendants().OfType<Button>().ToArray();

            Assert.False(Assert.Single(buttons.Where(b => Equals(b.Content, "Open Recovered Copy"))).IsEnabled);
            Assert.False(Assert.Single(buttons.Where(b => Equals(b.Content, "Delete Copy…"))).IsEnabled);
            await WaitForRecoveryListAsync(() => dialog.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Text?.StartsWith("There are no recovery copies.", StringComparison.Ordinal) == true));

            var close = Assert.Single(buttons.Where(b => Equals(b.Content, "Close")));
            Assert.True(close.IsEnabled);
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await browse;
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            temp.Delete(recursive: true);
        }
    }

    private static async Task WaitForRecoveryListAsync(Func<bool> ready)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && deadline.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
        Assert.True(ready(), "The recovery list did not finish loading.");
    }

    [AvaloniaFact]
    public async Task A_Recovery_Tick_Refreshes_Other_Dirty_Tabs_When_One_Tab_Fails()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-recovery-tabs-");
        var window = new MainWindow();
        var documents = new Document[3];
        string[] names = ["Blocked sketch", "Second sketch", "Third sketch"];
        SD.Color[] colors = [SD.Color.Red, SD.Color.Green, SD.Color.Blue];
        window.Show();
        try
        {
            var store = new RecoveryStore(temp.FullName);
            store.SetEnabled(true);
            window.ConfigureRecoveryStore(store);
            for (int i = 0; i < documents.Length; i++)
            {
                window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new
                {
                    width = 8, height = 8, transparent = true, name = names[i],
                }));
                var document = documents[i] = window.FindControl<DocumentView>("View")!.Document;
                Assert.True(await window.TakeRecoveryCopyAsync(document, skipUnchanged: false));
                document.Active.Bmp.SetPixel(3, 2, colors[i]);
                document.Touch();
                document.Commit("Paint fixture");
            }

            var blocked = Assert.Single(store.List(), entry => entry.Name == names[0]);
            string blockedPath = Path.Combine(temp.FullName, blocked.FileName);
            File.Delete(blockedPath);
            Directory.CreateDirectory(blockedPath);

            await window.OnRecoveryTickAsync();

            var refreshed = store.List();
            Assert.Equal(2, refreshed.Count);
            Assert.Contains("Recovery copy not refreshed", window.FindControl<TextBlock>("StatusLeft")!.Text);
            for (int i = 1; i < documents.Length; i++)
            {
                var entry = Assert.Single(refreshed, item => item.Name == names[i]);
                using var document = store.Restore(entry.FileName);
                Assert.Equal(colors[i].ToArgb(), document.Active.Bmp.GetPixel(3, 2).ToArgb());
            }

            Directory.Delete(blockedPath);
            await window.OnRecoveryTickAsync();
            var retried = store.List();
            Assert.All(refreshed, entry => Assert.Contains(entry, retried));
            using var restored = store.Restore(Assert.Single(retried, entry => entry.Name == names[0]).FileName);
            Assert.Equal(colors[0].ToArgb(), restored.Active.Bmp.GetPixel(3, 2).ToArgb());
        }
        finally
        {
            foreach (var document in documents) document?.MarkSaved();
            window.Close();
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void PrecisionTabExplainsRecoveryLimitWhileKeepingOldCopiesAccessible()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var recovery = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
                AutomationProperties.GetName(item) == "Recovery");
            var saveCopy = recovery.Items.OfType<MenuItem>().Single(item =>
                AutomationProperties.GetName(item) == "Save Recovery Copy Now");
            var browse = recovery.Items.OfType<MenuItem>().Single(item =>
                AutomationProperties.GetName(item) == "Browse Recovery Copies");
            var notice = recovery.Items.OfType<MenuItem>().Single(item =>
                item.Header is string header && header.Contains("Recovery does not cover 16-bit tabs"));
            recovery.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            Assert.True(saveCopy.IsVisible);
            Assert.True(saveCopy.IsEnabled);
            Assert.False(notice.IsVisible);

            window.OpenPrecisionTab(new HighDepthProject(HighDepthPng.Blank(12, 10), "Ink"), "Fixture.gmp16");
            recovery.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            Assert.False(saveCopy.IsVisible);
            Assert.False(saveCopy.IsEnabled);
            Assert.True(notice.IsVisible);
            Assert.Contains(".gmp16", Assert.IsType<string>(notice.Header));
            Assert.True(browse.IsEnabled);
        }
        finally { window.Close(); }
    }

}
