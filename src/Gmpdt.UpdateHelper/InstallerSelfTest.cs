// SPDX-License-Identifier: GPL-3.0-or-later
namespace PaintClone.Updater;

/// <summary>Exercises swaps only inside a newly-created, isolated test fixture.</summary>
internal static class InstallerSelfTest
{
    private static readonly string Older = new('a', 40);
    private static readonly string Newer = new('b', 40);

    internal static int Run()
    {
        string? rid = PackageTree.PlatformRid;
        if (rid == null)
            return 1;
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("gmpdt-update-check-");
        try
        {
            string install = Path.Combine(fixture.FullName, "Editor with spaces");
            string staged = Path.Combine(fixture.FullName, "Candidate");
            if (InstallLease.AcquireForEditor(install) != null || fixture.EnumerateFileSystemInfos().Any())
                throw new InvalidOperationException("The unpackaged editor created a lease.");
            MakePackage(install, Older, rid);
            MakePackage(staged, Newer, rid);
            PackageTree.Validate(install, Older, rid);
            PackageTree.Validate(staged, Newer, rid);
            Reject<InvalidDataException>(() => PackageTree.Validate(staged, Older, rid));

            string userDocument = Path.Combine(install, "my-project.gmpdt");
            File.WriteAllText(userDocument, "test document; never move this");
            Reject<InvalidDataException>(() => PackageTree.Validate(install, Older, rid));
            PackageTree.Validate(install, Older, rid, allowExtraFiles: true);
            Equal(File.ReadAllText(userDocument), "test document; never move this");
            File.Delete(userDocument); // Own disposable fixture only.
            using (var editor = InstallLease.AcquireForEditor(install) ?? throw new IOException("Missing editor lease."))
            using (var other = InstallLease.AcquireForEditor(install) ?? throw new IOException("Missing second editor lease."))
                Reject<IOException>(() => InstallLease.AcquireForUpdater(install).Dispose());
            using (InstallLease.AcquireForUpdater(install))
                Reject<InstallBusyException>(() => InstallLease.AcquireForEditor(install)?.Dispose());

            Reject<IOException>(() => Program.Swap(install, Path.Combine(fixture.FullName, "not-staged")));
            PackageTree.Validate(install, Older, rid);
            string backup = Program.Swap(install, staged);
            PackageTree.Validate(install, Newer, rid);
            PackageTree.Validate(backup, Older, rid);
            Program.RollBack(install, backup);
            PackageTree.Validate(install, Older, rid);
            string retained = fixture.EnumerateDirectories(".gmpdt-failed-*").Single().FullName;
            PackageTree.Validate(retained, Newer, rid);

            if (OperatingSystem.IsLinux())
            {
                string shortcut = Path.Combine(fixture.FullName, "linked-install");
                Directory.CreateSymbolicLink(shortcut, install);
                Reject<InvalidDataException>(() => PackageTree.Validate(shortcut, Older, rid));
            }

            Console.WriteLine("GMPDT updater: package checks, install lease, swap, and rollback passed.");
            return 0;
        }
        finally { fixture.Delete(recursive: true); }
    }

    private static void MakePackage(string dir, string commit, string rid)
    {
        Directory.CreateDirectory(dir);
        string[] paths = PackageTree.RequiredFiles(rid);
        foreach (string name in paths)
        {
            string file = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "stub\n");
        }
        File.WriteAllText(Path.Combine(dir, PackageTree.BuildInfo),
            $"Commit: {commit}\nRuntime: {rid}\n{PackageTree.Configuration}\n");
        File.WriteAllText(Path.Combine(dir, PackageTree.Inventory),
            string.Join('\n', paths.Order(StringComparer.Ordinal)) + "\n");
    }

    private static void Equal(string actual, string expected)
    {
        if (actual != expected)
            throw new InvalidOperationException("Fixture contents changed unexpectedly.");
    }

    private static void Reject<T>(Action attempt) where T : Exception
    {
        try { attempt(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected a {typeof(T).Name} rejection.");
    }
}
