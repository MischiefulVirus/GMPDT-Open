// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Xml;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;

namespace PaintClone;

public sealed partial class MainWindow
{
    private const int RecoveryIntervalMinutes = 2;
    private const string PrecisionRecoveryNotice = "Recovery does not cover 16-bit tabs. Use File → Save to keep a .gmp16 project.";
    private RecoveryStore recoveryStore;
    private DispatcherTimer recoveryTimer;
    private CheckBox recoverySettingsToggle;
    private bool recoveryWriting;
    private bool recoveryBrowsing;
    private bool recoveryReportedFailure;
    private readonly ConditionalWeakTable<Document, RecoverySlot> recoverySlots = new();

    private sealed class RecoverySlot(string title)
    {
        internal string FileName { get; } = RecoveryStore.NewFileName(title);
        internal long Revision { get; set; } = long.MinValue;
        internal RecoveryStore.BaseRevision Base { get; set; }
        internal long LastCheck { get; set; } = long.MinValue;
    }

    private void InitializeRecovery()
    {
        var file = this.GetLogicalDescendants().OfType<MenuItem>().FirstOrDefault(i => Equals(i.Header, "_File"));
        if (file == null) return;

        var submenu = new MenuItem { Header = "_Recovery" };
        AutomationProperties.SetName(submenu, "Recovery");
        var snapshot = new MenuItem { Header = "Save Recovery Copy _Now" };
        AutomationProperties.SetName(snapshot, "Save Recovery Copy Now");
        var restore = new MenuItem { Header = "_Browse Recovery Copies…" };
        AutomationProperties.SetName(restore, "Browse Recovery Copies");
        var precisionNotice = new MenuItem { Header = PrecisionRecoveryNotice, IsEnabled = false, IsVisible = false };
        submenu.Items.Add(snapshot);
        submenu.Items.Add(precisionNotice);
        submenu.Items.Add(restore);
        file.Items.Insert(Math.Max(0, file.Items.Count - 1), submenu);
        submenu.SubmenuOpened += (_, _) =>
        {
            bool precision = ActivePrecisionPane != null;
            precisionNotice.IsVisible = precision;
            snapshot.IsVisible = !precision;
            snapshot.IsEnabled = doc != null && !recoveryWriting;
        };

        snapshot.Click += async (_, _) =>
        {
            try
            {
                if (doc != null && await TakeRecoveryCopyAsync(doc, skipUnchanged: false) && !windowClosed)
                    this.FindControl<TextBlock>("StatusLeft").Text = "Saved a local recovery copy";
            }
            catch (Exception error) when (RecoveryFailure(error))
            {
                if (!windowClosed) await Dialogs.Info(this, "Could not save recovery copy", error.Message);
            }
        };
        restore.Click += async (_, _) => await ShowRecoveryCopiesAsync();

        recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(RecoveryIntervalMinutes) };
        recoveryTimer.Tick += async (_, _) => await OnRecoveryTickAsync();
        Closed += (_, _) => recoveryTimer.Stop();
        ConfigureRecoveryStore(RecoveryStore.CreateDefault());
    }

    internal Control BuildRecoverySettingsPage(Window owner)
    {
        var toggle = new CheckBox
        {
            Content = "Auto-save Recovery Copies", IsChecked = recoveryStore?.Enabled == true,
            IsEnabled = recoveryStore != null,
        };
        recoverySettingsToggle = toggle;
        toggle.Click += async (_, _) =>
        {
            if (recoveryStore == null) return;
            bool enable = toggle.IsChecked == true;
            toggle.IsEnabled = false;
            try
            {
                if (enable && !await Dialogs.Confirm(owner, "Enable recovery copies?",
                    "GMPDT will keep recent copies of committed edits from regular raster tabs in its local recovery folder. " +
                    PrecisionRecoveryNotice + " These copies are separate from your files and do not replace Save. " +
                    "Only the most recent copies are kept within the storage limit.")) return;
                if (windowClosed) return;
                recoveryStore.SetEnabled(enable);
                UpdateRecoveryTimer();
            }
            catch (Exception error) when (RecoveryFailure(error))
            {
                if (!windowClosed) await Dialogs.Info(owner, "Could not update recovery settings", error.Message);
            }
            finally
            {
                toggle.IsEnabled = recoveryStore != null;
                toggle.IsChecked = recoveryStore?.Enabled == true;
            }
        };
        return SettingsStack(toggle, SettingsDescription(
            "Stores recent edits from regular raster tabs locally every two minutes when enabled. " +
            PrecisionRecoveryNotice + " Use File → Recovery to make or browse regular recovery copies."));
    }

    internal void ConfigureRecoveryStore(RecoveryStore store)
    {
        recoveryStore = store;
        UpdateRecoveryTimer();
    }

    private void UpdateRecoveryTimer()
    {
        bool enable = recoveryStore?.Enabled == true;
        if (recoverySettingsToggle != null)
        {
            recoverySettingsToggle.IsChecked = enable;
            recoverySettingsToggle.IsEnabled = recoveryStore != null;
        }
        if (enable && !windowClosed) recoveryTimer?.Start();
        else recoveryTimer?.Stop();
    }

    internal async Task OnRecoveryTickAsync()
    {
        var store = recoveryStore;
        if (!CanContinue()) return;
        var candidates = documents.Where(tab => tab.Document.Dirty && tab.Document.HI >= 0)
            .Select(tab => (Tab: tab, Slot: GetRecoverySlot(tab.Document)))
            .Where(item => item.Tab.Document.Hist[item.Tab.Document.HI].Revision != item.Slot.Revision)
            .OrderBy(item => item.Slot.LastCheck)
            .Take(RecoveryStore.MaxCopies)
            .ToArray();
        if (candidates.Length == 0) return;

        bool failed = false;
        foreach (var candidate in candidates)
        {
            if (!CanContinue()) break;
            if (!documents.Contains(candidate.Tab) || !candidate.Tab.Document.Dirty) continue;
            try { await TakeRecoveryCopyAsync(candidate.Tab.Document, skipUnchanged: true); }
            catch (Exception error) when (RecoveryFailure(error)) { failed = true; }
        }

        if (failed && !windowClosed && !recoveryReportedFailure)
            this.FindControl<TextBlock>("StatusLeft").Text = "Recovery copy not refreshed. Use File > Save to keep your latest edits.";
        recoveryReportedFailure = failed;

        bool CanContinue() => !windowClosed && !recoveryWriting && !recoveryBrowsing &&
            ReferenceEquals(store, recoveryStore) && store?.Enabled == true;
    }

    private RecoverySlot GetRecoverySlot(Document document) =>
        recoverySlots.GetValue(document, static document => new RecoverySlot(document.Name));

    internal async Task<bool> TakeRecoveryCopyAsync(Document document, bool skipUnchanged)
    {
        if (recoveryWriting || windowClosed || document == null) return false;
        var store = recoveryStore ?? throw new InvalidOperationException("A local recovery folder could not be resolved.");
        var slot = GetRecoverySlot(document);
        if (document.HI < 0) return false;
        long revision = document.Hist[document.HI].Revision;
        if (skipUnchanged && slot.Revision == revision) return false;

        recoveryWriting = true;
        slot.LastCheck = Environment.TickCount64;
        try
        {
            var frame = RecoveryStore.GetFrameStamp(document);
            using var copy = RecoveryStore.CopyCommitted(document);
            var baseline = slot.Base;
            slot.Base = await Task.Run(() => store.SaveIncremental(copy, slot.FileName, frame, baseline));
            slot.Revision = revision;
            return true;
        }
        finally { recoveryWriting = false; }
    }

    internal async Task<bool> RestoreRecoveryCopyAsync(RecoveryStore.Entry entry)
    {
        if (windowClosed) return false;
        var store = recoveryStore ?? throw new InvalidOperationException("A local recovery folder could not be resolved.");
        var restored = await Task.Run(() => store.Restore(entry.FileName));
        if (windowClosed) { restored.Dispose(); return false; }
        AddDocument(restored);
        return true;
    }

    internal async Task ShowRecoveryCopiesAsync()
    {
        if (windowClosed || recoveryBrowsing) return;
        recoveryBrowsing = true;
        try
        {
            if (recoveryStore == null) throw new InvalidOperationException("A local recovery folder could not be resolved.");
            var store = recoveryStore;
            var list = new ListBox { Height = 236 };
            AutomationProperties.SetName(list, "Recovery copies list");
            var note = new TextBlock
            {
                Text = "Loading recovery copies…",
                TextWrapping = TextWrapping.Wrap,
            };
            var restore = new Button { Content = "Open Recovered Copy", IsDefault = true };
            var delete = new Button { Content = "Delete Copy…" };
            var close = new Button { Content = "Close", IsCancel = true };
            bool busy = false;
            void Sync()
            {
                restore.IsEnabled = delete.IsEnabled = !busy && list.SelectedItem is RecoveryStore.Entry;
                close.IsEnabled = !busy;
            }
            async Task LoadEntriesAsync(Window dialog)
            {
                var entries = await Task.Run(store.List);
                if (windowClosed || !dialog.IsVisible) return;
                list.ItemsSource = entries;
                if (list.Items.Count > 0)
                {
                    note.Text = "Recovery copies open as unsaved tabs. Nothing here replaces the original image.";
                    list.SelectedIndex = 0;
                }
                else note.Text = "There are no recovery copies. Use File → Recovery → Save Recovery Copy Now on a regular raster tab, " +
                    "or enable auto-save under Settings → Recovery. " + PrecisionRecoveryNotice;
                Sync();
            }
            list.SelectionChanged += (_, _) => Sync();
            var dialog = new Window
            {
                Title = "Recovery Copies", Width = 490, CanResize = false, ShowInTaskbar = false,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(16), Spacing = 10,
                    Children =
                    {
                        note, list, new StackPanel
                        {
                            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                            Spacing = 8, Children = { delete, restore, close },
                        },
                    },
                },
            };
            dialog.Closing += (_, e) => e.Cancel = busy;
            close.Click += (_, _) => dialog.Close();
            restore.Click += async (_, _) =>
            {
                if (busy || list.SelectedItem is not RecoveryStore.Entry selected) return;
                busy = true;
                Sync();
                bool opened = false;
                try { opened = await RestoreRecoveryCopyAsync(selected); }
                catch (Exception error) when (RecoveryFailure(error))
                {
                    if (dialog.IsVisible) await Dialogs.Info(dialog, "Could not open recovery copy", error.Message);
                }
                finally { busy = false; Sync(); }
                if (opened && dialog.IsVisible) dialog.Close();
            };
            delete.Click += async (_, _) =>
            {
                if (busy || list.SelectedItem is not RecoveryStore.Entry selected) return;
                busy = true;
                Sync();
                try
                {
                    if (await Dialogs.Confirm(dialog, "Delete recovery copy?",
                        $"Delete the local recovery copy of “{selected.Name}”? The original image is not affected."))
                    {
                        await Task.Run(() => store.Delete(selected.FileName));
                        await LoadEntriesAsync(dialog);
                    }
                }
                catch (Exception error) when (RecoveryFailure(error))
                {
                    if (dialog.IsVisible) await Dialogs.Info(dialog, "Could not delete recovery copy", error.Message);
                }
                finally { busy = false; Sync(); }
            };
            Sync();
            var dialogLifetime = dialog.ShowDialog(this);
            _ = LoadInitialEntriesAsync();
            await dialogLifetime;
            if (!windowClosed) view.Focus();

            async Task LoadInitialEntriesAsync()
            {
                try { await LoadEntriesAsync(dialog); }
                catch (Exception error) when (RecoveryFailure(error))
                {
                    if (!windowClosed && dialog.IsVisible)
                        note.Text = "Could not list recovery copies. Close this window and try again. " + error.Message;
                }
            }
        }
        catch (Exception error) when (RecoveryFailure(error))
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not list recovery copies", error.Message);
        }
        finally { recoveryBrowsing = false; }
    }

    private static bool RecoveryFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or
            ArgumentException or FormatException or OverflowException or XmlException or
            System.Runtime.InteropServices.ExternalException or NotSupportedException;
}
