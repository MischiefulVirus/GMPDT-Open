// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PaintClone.Updater;

namespace PaintClone;

public sealed partial class MainWindow
{
    private string portableUpdateReadyMarker;
    private sealed class PortableUpdatePreflightException(string message) : InvalidOperationException(message);

    private bool CanInstallPortableUpdate => Program.PortableUpdateLeaseHeld &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "PACKAGE-FILES.txt")) &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "updater", PortableHelperName));

    private static string PortableHelperName => OperatingSystem.IsWindows() ? "GMPDT.UpdateHelper.exe" : "GMPDT.UpdateHelper";

    private async Task<StagedUpdate> StagePortableUpdateAsync(InstalledUpdateBuild installed,
        UpdateRelease release, IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (!CanInstallPortableUpdate)
            throw new PortableUpdatePreflightException("This installation can't update in place. Download the portable archive instead.");

        string root = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        await VerifyPortableInstallAsync(root, installed, cancellationToken);
        using var client = UpdateStaging.CreateDownloadClient();
        return await UpdateStaging.DownloadAsync(client, root, release.PackageUri, release.PackageSize,
            release.ChecksumsUri, release.ChecksumsSize, release.PackageSha256, release.ChecksumsSha256,
            release.Commit, installed.Runtime, cancellationToken, progress);
    }

    private async Task<bool> TryInstallStagedUpdateAsync(InstalledUpdateBuild installed, UpdateRelease release,
        StagedUpdate staged)
    {
        if (tabDialogOpen || windowClosed) return false;
        if (PrepareEditorClose() && !await ConfirmEditorCloseAsync()) return false;
        if (windowClosed) return false;

        string root = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        // Do not run an updater from the incoming archive. The already-installed helper performs the swap.
        string helperCopy = Path.Combine(staged.ScratchDirectory, "runner");
        Directory.CreateDirectory(helperCopy);
        CopyPortableHelper(root, helperCopy);
        string ready = Path.Combine(helperCopy, "install-ready");
        using var current = Process.GetCurrentProcess();
        var start = HelperProcess(Path.Combine(helperCopy, PortableHelperName), helperCopy);
        foreach (var arg in new[]
        {
            root, staged.PayloadDirectory, installed.Commit, release.Commit, installed.Runtime,
            current.Id.ToString(CultureInfo.InvariantCulture),
            InstallLease.GetProcessIdentity(current).ToString(CultureInfo.InvariantCulture),
            ready,
        })
            start.ArgumentList.Add(arg);
        start.Environment.Remove("GMPDT_UPDATE_REENABLE_MCP");
        if (Environment.GetCommandLineArgs().Contains("--enable-mcp", StringComparer.OrdinalIgnoreCase))
            start.Environment["GMPDT_UPDATE_REENABLE_MCP"] = "1";
        using var helper = Process.Start(start) ??
            throw new InvalidOperationException("GMPDT couldn't start the update installer.");
        portableUpdateReadyMarker = ready;
        try
        {
            approvedWindowClose = true;
            Close();
            if (windowClosed) staged.RelinquishOwnership();
            return windowClosed;
        }
        finally
        {
            if (!windowClosed)
            {
                // A canceled close can never arm a pending helper, including a later ordinary exit.
                approvedWindowClose = false;
                portableUpdateReadyMarker = null;
                try
                {
                    if (!helper.HasExited) helper.Kill();
                    if (!helper.WaitForExit(250)) staged.RelinquishOwnership();
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    staged.RelinquishOwnership();
                }
            }
        }
    }

    private static async Task VerifyPortableInstallAsync(string root, InstalledUpdateBuild installed, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(root, "updater");
        var start = HelperProcess(Path.Combine(folder, PortableHelperName), folder);
        start.RedirectStandardError = true;
        foreach (var arg in new[] { "--verify-install", root, installed.Commit, installed.Runtime })
            start.ArgumentList.Add(arg);
        using var helper = Process.Start(start) ??
            throw new InvalidOperationException("GMPDT couldn't check this installation.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var diagnostic = helper.StandardError.ReadToEndAsync(limit.Token);
            await helper.WaitForExitAsync(limit.Token);
            if (helper.ExitCode == 0) return;
            _ = await diagnostic;
            throw new PortableUpdatePreflightException(
                "GMPDT couldn't update this folder safely. Check that the application folder contains only the extracted GMPDT files, or extract the new archive into a separate folder.");
        }
        catch (OperationCanceledException)
        {
            try { if (!helper.HasExited) helper.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new IOException("Checking the install folder took too long. Try again or update from a new archive.");
        }
    }

    private static void CopyPortableHelper(string root, string copy)
    {
        string source = Path.Combine(root, "updater");
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The update helper directory is a filesystem link.");
        foreach (var name in new[] { PortableHelperName, "GMPDT.UpdateHelper.dll", "GMPDT.UpdateHelper.deps.json", "GMPDT.UpdateHelper.runtimeconfig.json" })
        {
            string file = Path.Combine(source, name);
            if ((File.GetAttributes(file) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException("The update helper files are not a regular portable installation.");
            string target = Path.Combine(copy, name);
            File.Copy(file, target);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(target, name == PortableHelperName
                    ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    : UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static ProcessStartInfo HelperProcess(string executable, string workingDirectory)
    {
        var result = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true,
        };
        // The editor can be run with ~/.dotnet/dotnet even when its sibling apphost
        // can't discover that runtime. Pass the current runtime's root through both apphosts.
        string root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        if (!result.Environment.ContainsKey("DOTNET_ROOT_X64") &&
            !result.Environment.ContainsKey("DOTNET_ROOT") &&
            File.Exists(Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet")))
            result.Environment["DOTNET_ROOT"] = root;
        return result;
    }

    private void SignalReadyForPortableUpdate()
    {
        if (portableUpdateReadyMarker is not { } marker) return;
        portableUpdateReadyMarker = null;
        try { using var ready = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Could not signal a clean shutdown for the GMPDT update. The current build was not replaced.");
        }
    }

    private async void NotifyPortableUpdateOutcome()
    {
        if (Program.PortableUpdateOutcome == "failed")
            await Dialogs.Info(this, "Update not installed",
                "GMPDT couldn't install the update safely and reopened the previous version. You can try again or download the latest release.");
    }
}
