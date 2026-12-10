// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone.Updater;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Guards the packaging contract the in-app updater depends on: the exact
/// 3-line BUILD-INFO.txt format (no extra Version line — InstalledUpdateBuild
/// rejects any other shape) and UpdateStaging.ValidatePayload's required
/// files + inventory equality. The same rules are enforced for release
/// archives by scripts/validate-updater-package.py in CI.
/// </summary>
public sealed class ReleasePackagingTests
{
    private const string Commit = "87cfb823f6d9ce98d8188d7055ac4bd910349809";

    private static string CreatePayload(string rid, bool includeVersionLine, bool includeInventory = true)
    {
        string dir = Directory.CreateTempSubdirectory("gmpdt-packaging-").FullName;
        string suffix = rid == "win-x64" ? ".exe" : "";
        string[] files =
        [
            rid == "win-x64" ? "GMPDT.exe" : "GMPDT",
            "GMPDT.Linux.dll", "GMPDT.Linux.deps.json", "GMPDT.Linux.runtimeconfig.json",
            "mcp/GMPDT.Mcp" + suffix, "mcp/GMPDT.Mcp.dll",
            "updater/GMPDT.UpdateHelper" + suffix, "updater/GMPDT.UpdateHelper.dll",
            "updater/GMPDT.UpdateHelper.deps.json", "updater/GMPDT.UpdateHelper.runtimeconfig.json",
            "BUILD-INFO.txt",
        ];
        foreach (string rel in files)
        {
            string path = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Array.Empty<byte>());
        }
        File.WriteAllText(Path.Combine(dir, "BUILD-INFO.txt"),
            includeVersionLine
                ? $"Commit: {Commit}\nRuntime: {rid}\nVersion: 2.0.0\nConfiguration: framework-dependent unified distribution\n"
                : $"Commit: {Commit}\nRuntime: {rid}\nConfiguration: framework-dependent unified distribution\n");
        if (includeInventory)
        {
            var names = files.Concat(new[] { "PACKAGE-FILES.txt" }).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            File.WriteAllText(Path.Combine(dir, "PACKAGE-FILES.txt"), string.Join("\n", names) + "\n");
        }
        return dir;
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    public void ThreeLineBuildInfoIsAcceptedByUpdaterAndStaging(string rid)
    {
        string dir = CreatePayload(rid, includeVersionLine: false);
        try
        {
            var build = InstalledUpdateBuild.TryRead(dir, rid);
            Assert.NotNull(build);
            Assert.Equal(Commit, build!.Commit);
            UpdateStaging.ValidatePayload(dir, Commit, rid); // must not throw
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    public void VersionLineIsToleratedForInstalledBuildButRejectedForStaging(string rid)
    {
        // Recovery path for installs from the first 2.0.0 manual archives
        // (4-line BUILD-INFO): recognition is tolerant, but new packages
        // being staged must still be strict 3-line.
        string dir = CreatePayload(rid, includeVersionLine: true);
        try
        {
            var build = InstalledUpdateBuild.TryRead(dir, rid);
            Assert.NotNull(build);
            Assert.Equal(Commit, build!.Commit);
            Assert.Throws<InvalidDataException>(() => UpdateStaging.ValidatePayload(dir, Commit, rid));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void MissingInventoryIsRejected()
    {
        string dir = CreatePayload("win-x64", includeVersionLine: false, includeInventory: false);
        try
        {
            Assert.ThrowsAny<Exception>(() => UpdateStaging.ValidatePayload(dir, Commit, "win-x64"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
