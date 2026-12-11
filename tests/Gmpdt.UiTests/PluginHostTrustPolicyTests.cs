// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

[CollectionDefinition("Plugin catalog trust", DisableParallelization = true)]
public sealed class PluginCatalogTrustCollection { }

[Collection("Plugin catalog trust")]
public sealed class PluginHostTrustPolicyTests
{
    [Fact]
    public void PackageFilePolicyAllowsRealNestedFilesAndRejectsNonPackagePaths()
    {
        using var fixture = new Fixture();
        string package = Directory.CreateDirectory(Path.Combine(fixture.DirectoryPath, "sample")).FullName;
        string resources = Directory.CreateDirectory(Path.Combine(package, "resources")).FullName;
        string resource = Path.Combine(resources, "information.txt");
        File.WriteAllText(resource, "sample plugin metadata");
        string unrelatedFolder = Directory.CreateDirectory(Path.Combine(fixture.DirectoryPath, "sample-old")).FullName;
        string unrelatedFile = Path.Combine(unrelatedFolder, "notes.txt");
        File.WriteAllText(unrelatedFile, "ordinary notes");

        Assert.Equal(resource, PluginHost.CheckedPackageFile(package, resource));
        Assert.Throws<InvalidDataException>(() => PluginHost.CheckedPackageFile(package, unrelatedFile));
        Assert.Throws<InvalidDataException>(() => PluginHost.CheckedPackageFile(package, package));
        Assert.Throws<InvalidDataException>(() => PluginHost.CheckedPackageFile(package, resources));
    }

    [Fact]
    public void InspectionReadsValidMetadataWithoutLoadingAnAssembly()
    {
        using var fixture = new Fixture();
        string manifestPath = Path.Combine(fixture.DirectoryPath, "plugin.json");
        var manifest = new PluginHost.Manifest("demo.sample", "Sample metadata", "1.0", PluginHost.ApiVersion,
            "sample.dll", "Sample.Plugin", "A metadata-only test.");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest));
        // This is only an existence placeholder; InspectFolder never loads it.
        using (File.Create(Path.Combine(fixture.DirectoryPath, manifest.Assembly))) { }
        Assert.Equal(manifest, PluginHost.InspectFolder(fixture.DirectoryPath));
    }

    [Fact]
    public void InspectionDoesNotReadOversizedMetadata()
    {
        using var fixture = new Fixture();
        string manifestPath = Path.Combine(fixture.DirectoryPath, "plugin.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(new { Name = new string('a', 64 * 1024) }));
        var error = Assert.Throws<InvalidDataException>(() => PluginHost.InspectFolder(fixture.DirectoryPath));
        Assert.Contains("64 KB", error.Message);
    }

    // All files are inert data. Positive approval cases demonstrate the loader checking
    // those bytes, not successful execution of a plugin, and touch only a temporary catalog.
    [Theory]
    [InlineData("sample.dll")]
    [InlineData("resources/curve.txt")]
    [InlineData("libs/side.dll")]
    [InlineData("plugin.json")]
    [InlineData("new-note.txt")]
    public void ChangedPackageDoesNotInheritItsApprovalEvenWithTheSameIdAndVersion(string path)
    {
        using var setup = new Catalog();
        setup.Approve();
        PluginHost.Refresh();
        Assert.True(Assert.Single(PluginHost.Packages).Enabled);
        Assert.Empty(PluginHost.Effects); // The placeholder is not an assembly.
        File.AppendAllText(Path.Combine(setup.Package, path), " ");
        PluginHost.Refresh();

        var changed = Assert.Single(PluginHost.Packages);
        Assert.Equal("1", changed.Manifest.Version);
        Assert.False(changed.Enabled);
        Assert.Empty(changed.Effects);
        Assert.Contains("Approval needed", changed.Status);
        Assert.DoesNotContain(Catalog.Id, PluginHost.ReadEnabled());
    }

    [Fact]
    public void ApplyingANewerCatalogStillUsesTheDigestFromTheOriginalConsent()
    {
        using var setup = new Catalog();
        var first = Assert.Single(PluginHost.Packages);
        string initial = PluginHost.Review(first);

        File.WriteAllText(Path.Combine(setup.Package, "resources", "curve.txt"), "new default curve");
        PluginHost.Refresh(); // Nothing is enabled. Read the updated metadata only.
        var updated = Assert.Single(PluginHost.Packages);
        updated.ReviewDigest = PluginHost.Review(updated);
        Assert.NotEqual(initial, updated.ReviewDigest);
        var requested = new System.Collections.Generic.Dictionary<string, string> { [Catalog.Id] = initial };
        Assert.Throws<InvalidDataException>(() => PluginHost.SaveApprovalEdits(requested));
        Assert.False(File.Exists(Path.Combine(setup.Root, "enabled.json")));
    }

    [Fact]
    public void CannotApplyConsentForStaleOrUnreviewedBytes()
    {
        using var setup = new Catalog();
        var package = Assert.Single(PluginHost.Packages);
        Assert.Throws<InvalidDataException>(() => PluginHost.SaveEnabled([Catalog.Id], [Catalog.Id]));
        package.ReviewDigest = PluginHost.Review(package);
        File.AppendAllText(Path.Combine(setup.Package, "resources", "curve.txt"), "version 2");
        Assert.Throws<InvalidDataException>(() => PluginHost.SaveEnabled([Catalog.Id], [Catalog.Id]));
        Assert.False(File.Exists(Path.Combine(setup.Root, "enabled.json")));
    }

    [Theory]
    [InlineData("[\"demo.ink\"]")]
    [InlineData("{broken")]
    [InlineData("{\"version\":2,\"packages\":{\"demo.ink\":\"invalid digest\"}}")]
    [InlineData("{\"version\":2,\"version\":2,\"packages\":{}}")]
    public void LegacyOrInvalidApprovalStateCannotEnableStartupCode(string preferences)
    {
        using var setup = new Catalog();
        File.WriteAllText(Path.Combine(setup.Root, "enabled.json"), preferences);
        PluginHost.Start(setup.Root, true, false, null);
        Assert.False(Assert.Single(PluginHost.Packages).Enabled);
        Assert.NotEmpty(PluginHost.CatalogError);
        Assert.Empty(PluginHost.Effects);
    }

    [Fact]
    public void PrivateSnapshotRetainsTheReviewedResourceNotFutureCatalogBytes()
    {
        using var setup = new Catalog();
        var package = Assert.Single(PluginHost.Packages);
        var digest = PluginHost.Review(package);
        string snapshotPath;
        using (var verified = PluginHost.VerifiedPackage.Capture(package, digest))
        {
            snapshotPath = verified.Folder;
            Assert.NotEqual(setup.Package, verified.Folder);
            File.WriteAllText(Path.Combine(setup.Package, "resources", "curve.txt"), "changed");
            Assert.Equal("curve", File.ReadAllText(Path.Combine(verified.Folder, "resources", "curve.txt")));
            Assert.Equal(digest, verified.Digest);
            Assert.Throws<InvalidDataException>(() => PluginHost.VerifiedPackage.Capture(package, digest));
        }
        Assert.False(Directory.Exists(snapshotPath));
    }

    [Fact]
    public void CooperativeUnloadLeavesTheReviewedFilesAvailableToAnOutstandingContext()
    {
        using var setup = new Catalog();
        var package = Assert.Single(PluginHost.Packages);
        using var verified = PluginHost.VerifiedPackage.Capture(package, PluginHost.Review(package));
        // No assembly is loaded. Hold the same kind of context reference an outstanding
        // render keeps, and verify refresh's Unload request does not delete its resources.
        var held = new System.Runtime.Loader.AssemblyLoadContext("gmpdt-inert-test", isCollectible: true);
        verified.RetainUntilCollected(held);
        held.Unload();
        Assert.Equal("curve", File.ReadAllText(Path.Combine(verified.Folder, "resources", "curve.txt")));
        GC.KeepAlive(held);
    }

    [Fact]
    public void SessionOptInAppliesOnlyToTheInitialLocalBuild()
    {
        using var setup = new Catalog();
        PluginHost.Load(setup.Root, false, new System.Collections.Generic.HashSet<string> { Catalog.Id });
        Assert.True(Assert.Single(PluginHost.Packages).Enabled);
        Assert.Empty(PluginHost.Effects);
        File.AppendAllText(Path.Combine(setup.Package, "sample.dll"), "changed");
        PluginHost.Refresh();
        Assert.False(Assert.Single(PluginHost.Packages).Enabled);
        Assert.False(File.Exists(Path.Combine(setup.Root, "enabled.json")));
    }

    [Fact]
    public void DesktopRecoveryFlagSkipsCatalogAndRefreshCannotTurnItBackOn()
    {
        using var setup = new Catalog();
        setup.Approve();
        App.RestoreStartupPlugins(["--NO-PLUGINS"]);
        Assert.False(PluginHost.UsePreferences);
        Assert.Empty(PluginHost.Packages);
        PluginHost.Refresh();
        Assert.Empty(PluginHost.Packages);
        Assert.Empty(PluginHost.Effects);
    }

    [Fact]
    public void InstallingDoesNotActivateOrReviveAnOlderUnusedGrant()
    {
        using var setup = new Catalog();
        setup.Approve();
        string incoming = Path.Combine(setup.Home, "incoming");
        Directory.Move(setup.Package, incoming);
        PluginHost.Refresh();
        Assert.Empty(PluginHost.Packages);
        PluginHost.InstallFolder(incoming, PluginHost.InspectFolder(incoming));
        PluginHost.Refresh();
        var installed = Assert.Single(PluginHost.Packages);
        Assert.False(installed.Enabled);
        Assert.Empty(installed.Effects);
        Assert.DoesNotContain(Catalog.Id, PluginHost.ReadEnabled());
    }

    [Fact]
    public void StagingFoldersAreNotCatalogEntries()
    {
        using var setup = new Catalog();
        Directory.Move(setup.Package, Path.Combine(setup.Root, ".install-an-incomplete-package"));
        PluginHost.Refresh();
        Assert.Empty(PluginHost.Packages);
        Assert.Null(PluginHost.CatalogError);
    }

    private sealed class Catalog : IDisposable
    {
        internal const string Id = "demo.ink";
        internal string Home { get; } = Directory.CreateTempSubdirectory("gmpdt-content-approval-").FullName;
        internal string Root => Path.Combine(Home, "catalog");
        internal string Package => Path.Combine(Root, Id);
        internal Catalog()
        {
            Directory.CreateDirectory(Path.Combine(Package, "resources"));
            Directory.CreateDirectory(Path.Combine(Package, "libs"));
            var m = new PluginHost.Manifest(Id, "Example ink", "1", PluginHost.ApiVersion,
                "sample.dll", "Sample.Ink", "Inert data only");
            File.WriteAllText(Path.Combine(Package, "plugin.json"), JsonSerializer.Serialize(m),
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true)); // The old loader accepts BOMs.
            File.WriteAllText(Path.Combine(Package, m.Assembly), "inert placeholder");
            File.WriteAllText(Path.Combine(Package, "resources", "curve.txt"), "curve");
            File.WriteAllText(Path.Combine(Package, "libs", "side.dll"), "inert data");
            PluginHost.Start(Root, true, false, null);
        }
        internal void Approve()
        {
            var package = Assert.Single(PluginHost.Packages);
            package.ReviewDigest = PluginHost.Review(package);
            PluginHost.SaveEnabled([Id], [Id]);
            Assert.Contains(Id, PluginHost.ReadEnabled());
        }
        public void Dispose()
        {
            PluginHost.Start(Path.Combine(Home, "empty"), false, true, null);
            Directory.Delete(Home, recursive: true);
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal string DirectoryPath { get; } =
            Directory.CreateTempSubdirectory("gmpdt-plugin-trust-tests-").FullName;

        public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
    }
}
