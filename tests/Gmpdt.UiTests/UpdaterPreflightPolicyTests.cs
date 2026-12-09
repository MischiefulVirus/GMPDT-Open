// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using PaintClone.Updater;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class UpdaterPreflightPolicyTests
{
    [Fact]
    public async Task PreflightChecksInventoryWithoutLaunchingAHelper()
    {
        var rid = PackageTree.PlatformRid;
        if (rid is null)
            return; // In-app updates are supported on the two x64 package targets.
        var installed = new InstalledUpdateBuild(new string('a', 40), rid);
        var ct = TestContext.Current.CancellationToken;
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("gmpdt-preflight-policy-");
        try
        {
            string[] paths = PackageTree.RequiredFiles(rid);
            foreach (string name in paths)
            {
                string file = Path.Combine(fixture.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "ordinary non-executable fixture\n");
            }
            File.WriteAllText(Path.Combine(fixture.FullName, PackageTree.BuildInfo),
                $"Commit: {installed.Commit}\nRuntime: {rid}\n{PackageTree.Configuration}\n");
            File.WriteAllText(Path.Combine(fixture.FullName, PackageTree.Inventory),
                string.Join('\n', paths.Order(StringComparer.Ordinal)) + "\n");

            // This is a read-only inventory check; the fixture helper is just a text file.
            await MainWindow.VerifyPortableInstallAsync(fixture.FullName, installed, ct);

            string document = Path.Combine(fixture.FullName, "my-document.ora");
            File.WriteAllText(document, "keep this document\n");
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
                MainWindow.VerifyPortableInstallAsync(fixture.FullName, installed, ct));
            Assert.Equal("keep this document\n", File.ReadAllText(document));
        }
        finally
        {
            fixture.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CancelledPreflightDoesNotInspectTheInstallDirectory()
    {
        var rid = PackageTree.PlatformRid;
        if (rid is null)
            return;
        var installed = new InstalledUpdateBuild(new string('a', 40), rid);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        string uninspected = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MainWindow.VerifyPortableInstallAsync(uninspected, installed, cancel.Token));
    }
}
