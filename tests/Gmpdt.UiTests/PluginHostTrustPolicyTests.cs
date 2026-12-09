// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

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

    private sealed class Fixture : IDisposable
    {
        internal string DirectoryPath { get; } =
            Directory.CreateTempSubdirectory("gmpdt-plugin-trust-tests-").FullName;

        public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
    }
}
