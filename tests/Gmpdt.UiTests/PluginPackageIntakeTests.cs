// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

// Use plain data, tiny budgets and disposable private directories; no executable packages.
// CopyTree is the folder installer's actual staging path, not a mock unpacker.
public sealed class PluginPackageIntakeTests
{
    [Fact]
    public void NestedResourcesAndEmptyFilesSurviveAtTheExactLimits()
    {
        using var f = new Fixture();
        string input = f.Dir("sample");
        Directory.CreateDirectory(Path.Combine(input, "art"));
        File.WriteAllBytes(Path.Combine(input, "art", "swatch.bin"), [3, 1, 4]);
        File.WriteAllBytes(Path.Combine(input, "hint.txt"), []);
        string staged = f.PathFor("staged");
        PluginPackageIntake.CopyTree(input, staged, maxBytes: 3, maxEntries: 3, maxDepth: 1);
        Assert.Equal(new byte[] { 3, 1, 4 }, File.ReadAllBytes(Path.Combine(staged, "art", "swatch.bin")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(staged, "hint.txt")));
        if (OperatingSystem.IsLinux())
        {
            const UnixFileMode otherAccess = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            Assert.Equal((UnixFileMode)0, File.GetUnixFileMode(staged) & otherAccess);
        }
    }

    [Theory]
    [InlineData(3, 3, 1)] // Four bytes, inside separate small files.
    [InlineData(4, 2, 1)] // The directory counts as an entry too.
    [InlineData(4, 3, 0)]
    public void AggregateBytesEntryCountAndDepthEachHaveAHardLimit(int bytes, int entries, int depth)
    {
        using var f = new Fixture();
        string input = f.Dir("sample");
        Directory.CreateDirectory(Path.Combine(input, "art"));
        File.WriteAllBytes(Path.Combine(input, "notes"), [1, 2]);
        File.WriteAllBytes(Path.Combine(input, "art", "swatch"), [3, 4]);
        string staging = f.PathFor(PluginPackageIntake.StagingPrefix + Guid.NewGuid().ToString("N"));
        try { Assert.Throws<InvalidDataException>(() => PluginPackageIntake.CopyTree(input, staging, bytes, entries, depth)); }
        finally { PluginPackageIntake.CleanupStaging(f.Root, staging); }
        Assert.False(Directory.Exists(staging));
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(Path.Combine(input, "notes")));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(4, 4, true)]
    [InlineData(3, 4, false)]
    [InlineData(5, 4, false)]
    public void CopyReadsAnExactExtentAndNeverWritesTheUnexpectedByte(int actual, int declared, bool valid)
    {
        var data = Enumerable.Range(1, actual).Select(i => (byte)i).ToArray();
        using var input = new MemoryStream(data);
        using var output = new MemoryStream();
        long budget = 10; byte[] buffer = new byte[2];
        void Copy() => PluginPackageIntake.CopyExact(input, output, declared, ref budget, buffer);
        if (valid) Copy(); else Assert.Throws<InvalidDataException>(Copy);
        Assert.Equal(data.Take(Math.Min(actual, declared)), output.ToArray());
        Assert.Equal(10 - output.Length, budget);
    }

    [Fact]
    public void OverBudgetFileDoesNotReadOrWriteEitherStream()
    {
        using var input = new MemoryStream([1, 2, 3, 4]);
        using var output = new MemoryStream();
        long budget = 3;
        Assert.Throws<InvalidDataException>(() => PluginPackageIntake.CopyExact(input, output, 4, ref budget, new byte[2]));
        Assert.Equal(0, input.Position); Assert.Equal(0, output.Length); Assert.Equal(3, budget);
    }

    [Fact]
    public void SourceAndInstallRootMustBeDisjointButSiblingNamesMayShareAPrefix()
    {
        using var f = new Fixture();
        string root = f.PathFor("shop");
        string child = Path.Combine(root, "sample");
        Assert.Throws<InvalidDataException>(() => PluginPackageIntake.RequireDisjoint(root, root));
        Assert.Throws<InvalidDataException>(() => PluginPackageIntake.RequireDisjoint(root, child));
        Assert.Throws<InvalidDataException>(() => PluginPackageIntake.RequireDisjoint(child, root));
        PluginPackageIntake.RequireDisjoint(root, f.PathFor("shop-notes"));
    }

    [Fact]
    public void CleanupCanOnlyRemoveItsOwnNamedStagingFolder()
    {
        using var f = new Fixture();
        string ordinary = f.Dir("source");
        string nested = Directory.CreateDirectory(Path.Combine(ordinary, ".install-" + Guid.NewGuid().ToString("N"))).FullName;
        Assert.Throws<InvalidDataException>(() => PluginPackageIntake.CleanupStaging(f.Root, ordinary));
        Assert.Throws<InvalidDataException>(() => PluginPackageIntake.CleanupStaging(f.Root, nested));
        Assert.True(Directory.Exists(nested));
    }

    [Fact]
    public void OrdinaryFileIsReopenedWithItsBytesAndOriginalIsUnchanged()
    {
        using var f = new Fixture(); string path = f.PathFor("plain.dat");
        File.WriteAllBytes(path, [2, 7]);
        using var source = PluginPackageIntake.OpenRegularRead(path);
        Assert.False(source.CanWrite); Assert.Equal(2, source.Length);
        Assert.Equal(2, source.ReadByte()); Assert.Equal(7, source.ReadByte()); Assert.Equal(-1, source.ReadByte());
    }

    [Fact]
    public void WindowsStagingPreservesDownloadMarkerAndCountsItsBytes()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var f = new Fixture();
        string src = f.Dir("source"), path = Path.Combine(src, "sample.txt");
        File.WriteAllText(path, "hi", new UTF8Encoding(false));
        byte[] zone = Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");
        File.WriteAllBytes(path + ":Zone.Identifier", zone);
        string output = f.PathFor("staged");
        PluginPackageIntake.CopyTree(src, output, maxBytes: 2 + zone.Length);
        Assert.Equal(zone, File.ReadAllBytes(Path.Combine(output, "sample.txt") + ":Zone.Identifier"));
        Assert.Throws<InvalidDataException>(() => PluginPackageIntake.CopyTree(src, f.PathFor("short-budget"), maxBytes: 2));
    }

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = Directory.CreateTempSubdirectory("gmpdt-folder-intake-").FullName;
        internal string PathFor(string name) => Path.Combine(Root, name);
        internal string Dir(string name) => Directory.CreateDirectory(PathFor(name)).FullName;
        public void Dispose() => Directory.Delete(Root, true);
    }
}
