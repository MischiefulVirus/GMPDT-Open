// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace PaintClone.Updater;

internal static class Program
{
    private const string ReadyName = "install-ready";
    private const string ResultName = "install-result.txt";
    private const string ReenableMcp = "GMPDT_UPDATE_REENABLE_MCP";
    private const string ResultEnv = "GMPDT_UPDATE_RESULT";

    private sealed record Request(string Install, string Payload, string OldCommit, string NewCommit,
        string Rid, int EditorPid, long EditorStart, string Ready, string ContentSeal);

    public static async Task<int> Main(string[] args)
    {
        if (args is ["--self-test"])
            return HelperSelfTest();
        if (args is ["--self-test-install"])
            return InstallerSelfTest.Run();
        if (args is ["--verify-install", string path, string commit, string rid])
        {
            try
            {
                PackageTree.Validate(PackageTree.CanonicalDirectory(path), commit, rid);
                return 0;
            }
            catch (Exception exception) when (Expected(exception))
            {
                Console.Error.WriteLine("This folder cannot be safely self-updated; install the new package in a separate folder.");
                return 10;
            }
        }

        Request request;
        try { request = ParseRequest(args); }
        catch (Exception exception) when (Expected(exception))
        {
            Console.Error.WriteLine("Invalid GMPDT update request; no changes were made.");
            return 2;
        }

        bool closedAndReady = false;
        string? backup = null;
        try
        {
            await WaitForEditorAsync(request);
            if (!PackageTree.IsRegularFile(request.Ready) || new FileInfo(request.Ready).Length != 0)
                throw new InvalidDataException("The editor did not approve the update before exiting.");
            closedAndReady = true;

            using (InstallLease.AcquireForUpdater(request.Install))
            {
                EnsureNoOtherPackageProcess(request.Install);
                PackageTree.Validate(request.Install, request.OldCommit, request.Rid);
                using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                PackageTree.ValidateStaged(request.Payload, request.NewCommit, request.Rid, request.ContentSeal, deadline.Token);
                backup = Swap(request.Install, request.Payload);
            }

            if (!Launch(request.Install, request.Rid, "applied"))
                throw new IOException("The updated editor exited during restart.");
            RecordResult(request.Ready, "applied");
            return 0;
        }
        catch (Exception exception) when (Expected(exception))
        {
            if (!closedAndReady)
            {
                RecordResult(request.Ready, "cancelled");
                Console.Error.WriteLine("The editor did not finish a normal update exit; no changes were made.");
                return 3;
            }

            if (backup != null)
            {
                try
                {
                    using var lease = InstallLease.AcquireForUpdater(request.Install);
                    EnsureNoOtherPackageProcess(request.Install);
                    PackageTree.Validate(request.Install, request.NewCommit, request.Rid);
                    PackageTree.Validate(backup, request.OldCommit, request.Rid);
                    RollBack(request.Install, backup);
                }
                catch (Exception rollbackError) when (Expected(rollbackError))
                {
                    // Preserve both folders if the OS or another process prevents an automatic roll-back.
                    RecordResult(request.Ready, "restart-failed-backup-retained");
                    Console.Error.WriteLine("Automatic rollback could not finish. The previous package was retained beside the installation.");
                    return 5;
                }
            }

            bool reopened = TryReopenOld(request);
            RecordResult(request.Ready, reopened ? "failed-old-reopened" : "failed-previous-retained");
            Console.Error.WriteLine("The update could not finish. The updater did not delete the previous package.");
            return 4;
        }
    }

    private static Request ParseRequest(string[] args)
    {
        if (args.Length != 9 || !PackageContentSeal.IsValid(args[8]) || !PackageTree.IsCommit(args[2]) || !PackageTree.IsCommit(args[3]) ||
            args[2] == args[3] || args[4] != PackageTree.PlatformRid ||
            !int.TryParse(args[5], NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ||
            pid <= 0 || pid == Environment.ProcessId ||
            !long.TryParse(args[6], NumberStyles.None, CultureInfo.InvariantCulture, out long start) ||
            start <= 0 || !Path.IsPathFullyQualified(args[7]))
            throw new InvalidDataException("Invalid update request.");

        string install = PackageTree.CanonicalDirectory(args[0]);
        string payload = PackageTree.CanonicalDirectory(args[1]);
        string ready = Path.GetFullPath(args[7]);
        string helper = PackageTree.CanonicalDirectory(AppContext.BaseDirectory);
        string parent = Path.GetDirectoryName(install)!;
        string stageParent = Path.GetDirectoryName(payload)!;
        if (!PackageTree.Paths.Equals(ready, Path.Combine(helper, ReadyName)) ||
            Within(helper, install) || Within(helper, payload) ||
            Within(payload, install) || Within(install, payload) ||
            !(PackageTree.Paths.Equals(parent, stageParent) ||
              PackageTree.Paths.Equals(parent, Path.GetDirectoryName(stageParent))))
            throw new InvalidDataException("The update directories are not isolated sibling folders.");
        PackageTree.EnsureUnlinkedDirectory(helper);
        PackageTree.EnsureUnlinkedDirectory(parent);
        return new Request(install, payload, args[2], args[3], args[4], pid, start, ready, args[8]);
    }

    private static async Task WaitForEditorAsync(Request request)
    {
        Process editor;
        try { editor = Process.GetProcessById(request.EditorPid); }
        catch (ArgumentException)
        {
            // A quick normal exit can happen before the helper attaches. The ready marker is still required.
            return;
        }
        using (editor)
        {
            if (editor.HasExited)
                return;
            long observedStart;
            try { observedStart = InstallLease.GetProcessIdentity(editor); }
            catch (Exception exception) when ((exception is IOException or InvalidOperationException) && editor.HasExited) { return; }
            if (observedStart != request.EditorStart)
                throw new InvalidDataException("The editor process identity changed.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            await editor.WaitForExitAsync(timeout.Token);
        }
    }

    private static bool Within(string path, string root)
    {
        if (PackageTree.Paths.Equals(path, root))
            return true;
        return path.StartsWith(root + Path.DirectorySeparatorChar, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static void EnsureNoOtherPackageProcess(string install)
    {
        // Packaged editors hold the shared lease. The extra apphost checks also catch the
        // MCP bridge, and an old editor that hasn't been restarted since a manual extraction.
        foreach (string name in new[] { "GMPDT", "GMPDT.Linux", "GMPDT.Mcp" })
        {
            foreach (Process process in Process.GetProcessesByName(name))
            using (process)
            {
                try
                {
                    string? executable = process.MainModule?.FileName;
                    if (executable != null && Within(executable, install))
                        throw new InvalidDataException("Another GMPDT process is running from this folder.");
                }
                catch (InvalidOperationException) when (process.HasExited) { }
                catch (System.ComponentModel.Win32Exception) { } // Unrelated inaccessible process.
            }
        }
    }

    private static string UniqueSibling(string install, string kind) =>
        Path.Combine(Path.GetDirectoryName(install)!, ".gmpdt-" + kind + "-" + Guid.NewGuid().ToString("N"));

    internal static string Swap(string install, string payload)
    {
        string backup = UniqueSibling(install, "previous");
        Directory.Move(install, backup);
        try
        {
            Directory.Move(payload, install);
            return backup;
        }
        catch
        {
            // Do not delete anything even if a separate process creates the old location.
            Directory.Move(backup, install);
            throw;
        }
    }

    internal static void RollBack(string install, string backup)
    {
        string failed = UniqueSibling(install, "failed");
        Directory.Move(install, failed);
        try { Directory.Move(backup, install); }
        catch
        {
            Directory.Move(failed, install);
            throw;
        }
    }

    private static bool Launch(string install, string rid, string result)
    {
        string launcher = Path.Combine(install, PackageTree.Launcher(rid));
        if (!PackageTree.IsRegularFile(launcher))
            return false;
        var info = new ProcessStartInfo(launcher)
        {
            WorkingDirectory = install,
            UseShellExecute = false
        };
        info.Environment[ResultEnv] = result;
        info.Environment.Remove(ReenableMcp);
        if (Environment.GetEnvironmentVariable(ReenableMcp) == "1")
            info.ArgumentList.Add("--enable-mcp");
        using Process? child = Process.Start(info);
        return child != null && !child.WaitForExit(1600);
    }

    private static bool TryReopenOld(Request request)
    {
        try
        {
            using (InstallLease.AcquireForUpdater(request.Install))
            {
                EnsureNoOtherPackageProcess(request.Install);
                PackageTree.Validate(request.Install, request.OldCommit, request.Rid, allowExtraFiles: true);
            }
            return Launch(request.Install, request.Rid, "failed");
        }
        catch (Exception exception) when (Expected(exception)) { return false; }
    }

    private static void RecordResult(string ready, string status)
    {
        // The launch scratch stays private to the user. Never write to or append to an
        // existing result file; it could be a link. No paths or raw exception details.
        try
        {
            using var result = new FileStream(Path.Combine(Path.GetDirectoryName(ready)!, ResultName),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            result.Write(Encoding.ASCII.GetBytes(status + "\n"));
        }
        catch (Exception exception) when (Expected(exception)) { }
    }

    private static bool Expected(Exception exception) => exception is IOException
        or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
        or System.ComponentModel.Win32Exception or OperationCanceledException;

    private static int HelperSelfTest()
    {
        if (PackageTree.PlatformRid != null && PackageTree.IsCommit(new('a', 40)) &&
            !PackageTree.IsCommit(new('g', 40)) && !PackageTree.IsCommit("4e2e3d1"))
        {
            Console.WriteLine("GMPDT updater is available.");
            return 0;
        }
        return 1;
    }
}
