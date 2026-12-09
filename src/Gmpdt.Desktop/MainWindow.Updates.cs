// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using PaintClone.Updater;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly Uri OfficialReleasesPage = new(
        "https://github.com/lowonopsec/GMPDT-Open/releases/latest");
    private readonly CancellationTokenSource updateUiLifetime = new();
    private bool updateStartupCheckScheduled;
    private bool updateUiBusy;
    private string updateReadyTag;
    internal Func<InstalledUpdateBuild> ResolveInstalledUpdateBuild { get; set; } =
        () => InstalledUpdateBuild.TryRead(AppContext.BaseDirectory);
    internal Func<InstalledUpdateBuild, CancellationToken, Task<UpdateRelease>> FetchUpdateRelease { get; set; } =
        (installed, token) => new UpdateFeed().CheckAsync(installed, token);

    private void InitializeUpdateUi()
    {
        this.FindControl<MenuItem>("CheckUpdatesAtStartupMenu").IsChecked =
            UpdateStartupPreference.Load(UpdateStartupPreference.SettingsPath);
        this.FindControl<MenuItem>("UpdateCheckStatusMenu").Click += async (_, _) =>
        {
            if (updateReadyTag != null)
                await CheckForUpdatesAsync(automatic: false);
        };
        Opened += OnUpdateUiOpened;
        Closed += (_, _) => updateUiLifetime.Cancel();
    }

    private async void OnUpdateUiOpened(object sender, EventArgs e)
    {
        if (updateStartupCheckScheduled) return;
        updateStartupCheckScheduled = true;
        if (!StartupUpdatesEnabled())
        {
            if (!windowClosed) SetUpdateCheckStatus("Startup checks off");
            return;
        }

        try
        {
            // A recovery or Save dialog can defer the offer, not the background check.
            await Task.Delay(TimeSpan.FromSeconds(1), updateUiLifetime.Token);
            if (StartupUpdatesEnabled()) await CheckForUpdatesAsync(automatic: true);
        }
        catch (OperationCanceledException) when (updateUiLifetime.IsCancellationRequested) { }
    }

    private bool StartupUpdatesEnabled() =>
        !windowClosed && Program.PortableUpdateOutcome != "failed" &&
        Environment.GetEnvironmentVariable("GMPDT_DISABLE_UPDATE_CHECKS") != "1" &&
        this.FindControl<MenuItem>("CheckUpdatesAtStartupMenu").IsChecked;

    private void SetUpdateCheckStatus(string status, bool showInStatusBar = false)
    {
        var statusMenu = this.FindControl<MenuItem>("UpdateCheckStatusMenu");
        statusMenu.Header = $"Updates: {status}" + (updateReadyTag == null ? "" : " (review)");
        statusMenu.IsEnabled = updateReadyTag != null && !updateUiBusy;
        if (showInStatusBar) this.FindControl<TextBlock>("StatusLeft").Text = $"Updates: {status}";
    }

    private async void OnCheckUpdatesAtStartup(object sender, RoutedEventArgs e)
    {
        var item = (MenuItem)sender;
        bool desired = item.IsChecked;
        try
        {
            UpdateStartupPreference.Save(UpdateStartupPreference.SettingsPath, desired);
            SetUpdateCheckStatus(desired ? "Startup checks on" : "Startup checks off");
        }
        catch (Exception error) when (IsExpectedUpdateFailure(error))
        {
            item.IsChecked = !desired;
            await Dialogs.Info(this, "Update settings", "GMPDT couldn’t save the startup update preference.");
        }
    }

    private async void OnCheckForUpdates(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync(automatic: false);

    private async Task CheckForUpdatesAsync(bool automatic)
    {
        if (windowClosed || updateUiBusy) return;
        var menu = this.FindControl<MenuItem>("CheckForUpdatesMenu");
        updateUiBusy = true;
        menu.IsEnabled = false;
        this.FindControl<MenuItem>("UpdateCheckStatusMenu").IsEnabled = false;
        UpdateRelease release = null;
        bool installing = false;
        try
        {
            var installed = ResolveInstalledUpdateBuild();
            if (installed == null)
            {
                updateReadyTag = null;
                SetUpdateCheckStatus("Not a portable release");
                if (!automatic)
                    await ShowUpdateMessageAsync("GMPDT updates",
                        "This build isn’t an official portable package. You can download the current release from GitHub.",
                        OfficialReleasesPage);
                return;
            }

            SetUpdateCheckStatus("Checking…", showInStatusBar: automatic);
            release = automatic
                ? await FetchUpdateRelease(installed, updateUiLifetime.Token)
                : await RunUpdateOperationAsync<UpdateRelease>("Checking for updates",
                    "Looking for a newer official GMPDT release…", (_, token) => FetchUpdateRelease(installed, token));
            if (windowClosed || (automatic && !StartupUpdatesEnabled())) return;
            if (release == null)
            {
                updateReadyTag = null;
                SetUpdateCheckStatus($"No newer release ({DateTime.Now:t})", showInStatusBar: automatic);
                if (!automatic)
                    await Dialogs.Info(this, "GMPDT updates", $"No newer update is available for this build ({installed.Tag}).");
                return;
            }

            updateReadyTag = release.Tag;
            SetUpdateCheckStatus($"{release.Tag} available", showInStatusBar: automatic);
            // Do not open another modal over recovery or Save. Keep the result
            // clickable in Help instead of polling or interrupting the user later.
            if (automatic && (tabDialogOpen || OwnedWindows.Any(window => window.IsVisible))) return;
            if (!await CreateUpdateOfferDialog(installed, release, CanInstallPortableUpdate).ShowDialog<bool>(this))
                return;

            installing = true;
            using var staged = await RunUpdateOperationAsync<StagedUpdate>("Downloading GMPDT",
                "Downloading and verifying the update…",
                (progress, token) => StagePortableUpdateAsync(installed, release, progress, token),
                showProgress: true);
            if (windowClosed || staged == null) return;
            if (!await ShowRestartForUpdateAsync()) return;
            await TryInstallStagedUpdateAsync(installed, release, staged);
        }
        catch (UpdateOperationCanceledException)
        {
            if (!windowClosed) SetUpdateCheckStatus(release is null ? "Check canceled" : $"{release.Tag} available");
        }
        catch (OperationCanceledException) when (updateUiLifetime.IsCancellationRequested) { }
        catch (Exception error) when (IsExpectedUpdateFailure(error))
        {
            if (!windowClosed && (!automatic || StartupUpdatesEnabled()))
                SetUpdateCheckStatus(installing ? "Install not completed" : "Couldn’t check", showInStatusBar: automatic);
            if (!windowClosed && (!automatic || installing))
            {
                string message = error is PortableUpdatePreflightException preflight
                    ? preflight.Message
                    : installing
                        ? "GMPDT couldn’t prepare or install the update. You can try again or download the update manually."
                        : "GMPDT couldn’t check for updates. You can try again or open the release page.";
                await ShowUpdateMessageAsync("GMPDT updates", message, release?.PageUri ?? OfficialReleasesPage);
            }
        }
        finally
        {
            updateUiBusy = false;
            if (!windowClosed)
            {
                menu.IsEnabled = true;
                this.FindControl<MenuItem>("UpdateCheckStatusMenu").IsEnabled = updateReadyTag != null;
            }
        }
    }

    private async Task<T> RunUpdateOperationAsync<T>(
        string title, string description, Func<IProgress<double>, CancellationToken, Task<T>> operation,
        bool showProgress = false)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(updateUiLifetime.Token);
        var label = UpdateText(description);
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, IsIndeterminate = true };
        var cancel = UpdateButton("Cancel", cancel: true);
        var window = UpdateDialog(title, label, bar, UpdateButtonRow(cancel));
        bool finished = false;
        void Cancel()
        {
            if (finished || lifetime.IsCancellationRequested) return;
            cancel.IsEnabled = false;
            label.Text = "Cancelling…";
            bar.IsIndeterminate = true;
            lifetime.Cancel();
        }

        cancel.Click += (_, _) => Cancel();
        window.Closing += (_, e) =>
        {
            if (finished) return;
            e.Cancel = true;
            Cancel();
        };
        var progress = new Progress<double>(fraction =>
        {
            if (!showProgress || finished || lifetime.IsCancellationRequested || !double.IsFinite(fraction)) return;
            bar.IsIndeterminate = false;
            bar.Value = Math.Clamp(fraction, 0, 1);
        });

        Exception failure = null;
        bool cancelled = false;
        T result = default;
        window.Opened += async (_, _) =>
        {
            try
            {
                result = await operation(progress, lifetime.Token);
                if (lifetime.IsCancellationRequested)
                {
                    if (result is IDisposable disposable) disposable.Dispose();
                    result = default;
                    cancelled = true;
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (Exception error)
            {
                if (lifetime.IsCancellationRequested && IsExpectedUpdateFailure(error)) cancelled = true;
                else failure = error;
            }
            finally
            {
                finished = true;
                window.Close();
            }
        };

        await window.ShowDialog(this);
        if (cancelled) throw new UpdateOperationCanceledException();
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return result;
    }

    internal static Window CreateUpdateOfferDialog(InstalledUpdateBuild installed, UpdateRelease release, bool canInstall)
    {
        // Release notes come from the remote service. Display them as plain, non-interactive text.
        string title = string.IsNullOrWhiteSpace(release.Name) ? release.Tag : TruncateUpdateText(release.Name, 180);
        string notes = string.IsNullOrWhiteSpace(release.Notes)
            ? "Open Release Notes to see the download and version details."
            : TruncateUpdateText(release.Notes.Trim(), 16_000);
        var heading = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var version = UpdateText($"Installed: {installed.Tag}\nAvailable: {release.Tag}");
        var notesView = new ScrollViewer
        {
            MaxHeight = 235,
            Content = new SelectableTextBlock { Text = notes, TextWrapping = TextWrapping.Wrap },
        };
        var releasePage = UpdateButton("Release Notes");
        var later = UpdateButton("Later", cancel: true);
        var controls = UpdateButtonRow(releasePage, later);
        var hint = UpdateText(canInstall
            ? "Download the update now, then choose when to restart."
            : "This copy can’t be updated in place. Download the portable build from the release page.");
        var dialog = UpdateDialog("GMPDT update available", heading, version, notesView, hint, controls);
        later.Click += (_, _) => dialog.Close(false);
        releasePage.Click += async (_, _) => await OpenUpdatePageAsync(dialog, release.PageUri);
        if (canInstall)
        {
            var download = UpdateButton("Download Update");
            download.Click += (_, _) => dialog.Close(true);
            controls.Children.Add(download);
        }
        return dialog;
    }

    private async Task<bool> ShowRestartForUpdateAsync()
    {
        var restart = UpdateButton("Restart and Install");
        var cancel = UpdateButton("Cancel", cancel: true);
        var dialog = UpdateDialog("GMPDT update ready",
            UpdateText("The download is verified. GMPDT will prompt you to save any open changes before it restarts."),
            UpdateButtonRow(cancel, restart));
        restart.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>(this);
    }

    private Task ShowUpdateMessageAsync(string title, string message, Uri page)
    {
        var browse = UpdateButton("Open Release Page");
        var close = UpdateButton("Close", cancel: true);
        var dialog = UpdateDialog(title, UpdateText(message), UpdateButtonRow(browse, close));
        browse.Click += async (_, _) => await OpenUpdatePageAsync(dialog, page);
        close.Click += (_, _) => dialog.Close();
        return dialog.ShowDialog(this);
    }

    private static async Task OpenUpdatePageAsync(Window owner, Uri page)
    {
        try
        {
            // This button only opens our official HTTPS releases URL, never URLs in release notes.
            if (page == null || page.Scheme != Uri.UriSchemeHttps ||
                !string.Equals(page.Host, OfficialReleasesPage.Host, StringComparison.OrdinalIgnoreCase) ||
                !page.IsDefaultPort || page.UserInfo.Length != 0 ||
                !page.AbsolutePath.StartsWith("/lowonopsec/GMPDT-Open/releases/", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected release page.");
            using var started = Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception error) when (IsExpectedUpdateFailure(error))
        {
            await Dialogs.Info(owner, "Release page",
                $"GMPDT couldn’t open a browser. Visit {OfficialReleasesPage.AbsoluteUri}.");
        }
    }

    private static bool IsExpectedUpdateFailure(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or HttpRequestException or OperationCanceledException or InvalidOperationException or ArgumentException
        or FormatException or NotSupportedException or TimeoutException or Win32Exception or System.Text.Json.JsonException
        or System.Security.Cryptography.CryptographicException;

    private sealed class UpdateOperationCanceledException : OperationCanceledException { }

    private static string TruncateUpdateText(string text, int limit) =>
        text.Length <= limit ? text : text[..limit] + "…";

    private static Button UpdateButton(string text, bool cancel = false) =>
        new() { Content = text, IsCancel = cancel, MinWidth = 80 };

    private static TextBlock UpdateText(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static StackPanel UpdateButtonRow(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }

    private static Window UpdateDialog(string title, params Control[] controls)
    {
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 12 };
        foreach (var control in controls) panel.Children.Add(control);
        return new Window
        {
            Title = title, Width = 500, SizeToContent = SizeToContent.Height, CanResize = false,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel,
        };
    }
}

internal static class UpdateStartupPreference
{
    internal static string SettingsPath => StudioProfileStore.ResolveDirectory() is { } root
        ? Path.Combine(root, "update-startup.txt") : null;

    internal static bool Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        try
        {
            using var file = File.OpenRead(path);
            // An explicit opt-out is the only setting that disables startup checking.
            return file.ReadByte() != '0' || file.ReadByte() != -1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return true;
        }
    }

    internal static void Save(string path, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("No GMPDT settings directory is available.");
        path = Path.GetFullPath(path);
        string root = Path.GetDirectoryName(path);
        Directory.CreateDirectory(root);
        string temp = Path.Combine(root, Path.GetRandomFileName());
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                file.WriteByte(enabled ? (byte)'1' : (byte)'0');
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
