// SPDX-License-Identifier: GPL-3.0-or-later
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using PaintClone.Updater;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class UpdateStagingTests
{
    private static readonly string Commit = "beef001" + new string('0', 33);
    private const string DownloadRoot =
        "https://github.com/lowonopsec/GMPDT-Open/releases/download/unified-beef001/";

    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    public async Task VerifiesAndStagesPortableReleaseWithoutEditingCurrentInstall(string rid)
    {
        using var scenario = new Scenario(rid);
        string scratch;
        using (StagedUpdate staged = await scenario.RunAsync())
        {
            scratch = staged.ScratchDirectory;
            Assert.Equal(scenario.Root, Path.GetDirectoryName(scratch));
            Assert.StartsWith(".gmpdt-update-", Path.GetFileName(scratch));
            Assert.True(File.Exists(Path.Combine(staged.PayloadDirectory, "notes", "Editor guide (01).txt")));
            Assert.False(File.Exists(Path.Combine(scratch, scenario.AssetName)));
            Assert.Equal("prior installation", File.ReadAllText(Path.Combine(scenario.Installed, "keep.txt")));
            if (rid == "linux-x64" && !OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(scratch));
                foreach (string file in new[] { "GMPDT", "mcp/GMPDT.Mcp", "updater/GMPDT.UpdateHelper" })
                    Assert.True((File.GetUnixFileMode(Path.Combine(staged.PayloadDirectory, file)) &
                        UnixFileMode.UserExecute) != 0);
                Assert.False((File.GetUnixFileMode(Path.Combine(staged.PayloadDirectory, "GMPDT.Linux.dll")) &
                    UnixFileMode.UserExecute) != 0);
            }
        }
        Assert.False(Directory.Exists(scratch));
    }

    [Fact]
    public async Task BadDownloadedPackageDigestCleansScratchAndPreservesInstall()
    {
        using var scenario = new Scenario("win-x64");
        scenario.Package[5] ^= 0x45;
        await Assert.ThrowsAsync<InvalidDataException>(scenario.RunAsync);
        scenario.AssertNoScratch();
    }

    [Fact]
    public async Task RejectsIndependentChecksumDisagreementBeforeDownloadingPackage()
    {
        using var scenario = new Scenario("win-x64");
        scenario.SetManifest(new string('0', 64) + "  " + scenario.AssetName + "\n");
        await Assert.ThrowsAsync<InvalidDataException>(scenario.RunAsync);
        Assert.Single(scenario.Requested);
        scenario.AssertNoScratch();
    }

    [Fact]
    public async Task RejectsChecksumsBytesThatDisagreeWithOfficialManifestHash()
    {
        using var scenario = new Scenario("win-x64");
        scenario.Manifest[5] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(scenario.RunAsync);
        Assert.Single(scenario.Requested);
        scenario.AssertNoScratch();
    }

    [Fact]
    public async Task AcceptsOfficialAssetRedirectButRejectsUnexpectedOriginWithoutVisitingIt()
    {
        using (var scenario = new Scenario("win-x64") { RedirectHost = "release-assets.githubusercontent.com" })
        {
            using StagedUpdate staged = await scenario.RunAsync();
            Assert.Contains(scenario.Requested, uri => uri.Host == "release-assets.githubusercontent.com");
        }
        using (var scenario = new Scenario("win-x64") { RedirectHost = "example.invalid" })
        {
            await Assert.ThrowsAsync<InvalidDataException>(scenario.RunAsync);
            Assert.All(scenario.Requested, uri => Assert.Equal("github.com", uri.Host));
            scenario.AssertNoScratch();
        }
    }

    [Theory]
    [InlineData("GMPDT/../unwanted.txt")]
    [InlineData("GMPDT\\unwanted.txt")]
    [InlineData("GMPDT/Gmpdt.Linux.dll")]
    [InlineData("GMPDT/notes/unwanted.txt:stream")]
    [InlineData("GMPDT/notes/AUX.dll")]
    public async Task RejectsUnsafeOrCollidingArchivePaths(string name)
    {
        using var scenario = new Scenario("win-x64", files => files.Add(name, "unexpected"));
        await Assert.ThrowsAsync<InvalidDataException>(scenario.RunAsync);
        scenario.AssertNoScratch();
    }

    [Fact]
    public async Task RejectsZipLinksAndTarHardLinksEvenWithValidAssetDigests()
    {
        using (var zip = new Scenario("win-x64", addLink: true))
        {
            await Assert.ThrowsAsync<InvalidDataException>(zip.RunAsync);
            zip.AssertNoScratch();
        }
        using (var tar = new Scenario("linux-x64", addLink: true))
        {
            await Assert.ThrowsAsync<InvalidDataException>(tar.RunAsync);
            tar.AssertNoScratch();
        }
    }

    [Fact]
    public async Task RejectsPackageIfBuildIdentityOrInventoryDoesNotMatch()
    {
        using (var identity = new Scenario("win-x64", files => files["GMPDT/BUILD-INFO.txt"] =
            files["GMPDT/BUILD-INFO.txt"].Replace(Commit, new string('b', 40))))
        {
            await Assert.ThrowsAsync<InvalidDataException>(identity.RunAsync);
            identity.AssertNoScratch();
        }
        using (var inventory = new Scenario("linux-x64", files =>
            files["GMPDT/PACKAGE-FILES.txt"] += "missing.file\n"))
        {
            await Assert.ThrowsAsync<InvalidDataException>(inventory.RunAsync);
            inventory.AssertNoScratch();
        }
    }

    [Fact]
    public async Task WrongSizeAndCancellationNeverDisturbInstalledFiles()
    {
        using var scenario = new Scenario("linux-x64");
        await Assert.ThrowsAsync<InvalidDataException>(() => scenario.RunAsync(packageLengthOffset: 1, cancellationToken: TestContext.Current.CancellationToken));
        scenario.AssertNoScratch();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scenario.RunAsync(cancellationToken: new CancellationToken(canceled: true)));
        scenario.AssertNoScratch();
    }

    [Fact]
    public async Task AuthenticatedArchiveSealSurvivesHandoffAndRefusesChangedGuideBytes()
    {
        string rid = PackageTree.PlatformRid!;
        using var scenario = new Scenario(rid);
        using var staged = await scenario.RunAsync();
        Assert.True(PackageContentSeal.IsValid(staged.ContentSeal));
        PackageTree.ValidateStaged(staged.PayloadDirectory, Commit, rid, staged.ContentSeal);
        var guide = Path.Combine(staged.PayloadDirectory, "notes", "Editor guide (01).txt");
        byte[] bytes = File.ReadAllBytes(guide);
        bytes[0] = (byte)'P';
        File.WriteAllBytes(guide, bytes); // Benign edit, unchanged name and byte count.
        Assert.Throws<InvalidDataException>(() =>
            PackageTree.ValidateStaged(staged.PayloadDirectory, Commit, rid, staged.ContentSeal));
        Assert.Equal("prior installation", File.ReadAllText(Path.Combine(scenario.Installed, "keep.txt")));
    }

    [Fact]
    public async Task SealIncludesInventoryBytesNotOnlyItsFileSet()
    {
        string rid = PackageTree.PlatformRid!;
        using var scenario = new Scenario(rid);
        using var staged = await scenario.RunAsync();
        var path = Path.Combine(staged.PayloadDirectory, PackageTree.Inventory);
        var reversed = File.ReadAllLines(path).Reverse();
        File.WriteAllText(path, string.Join('\n', reversed) + "\n");
        PackageTree.Validate(staged.PayloadDirectory, Commit, rid); // Same valid inventory set.
        Assert.Throws<InvalidDataException>(() =>
            PackageTree.ValidateStaged(staged.PayloadDirectory, Commit, rid, staged.ContentSeal));
    }

    [Fact]
    public async Task HelperRequiresAValidExpectedSealAndHonorsCancellation()
    {
        string rid = PackageTree.PlatformRid!;
        using var scenario = new Scenario(rid);
        using var staged = await scenario.RunAsync();
        Assert.Throws<InvalidDataException>(() =>
            PackageTree.ValidateStaged(staged.PayloadDirectory, Commit, rid, ""));
        Assert.Throws<InvalidDataException>(() =>
            PackageTree.ValidateStaged(staged.PayloadDirectory, Commit, rid, new string('0', 64)));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            PackageTree.ValidateStaged(staged.PayloadDirectory, Commit, rid, staged.ContentSeal, new CancellationToken(true)));
    }

    private static Dictionary<string, string> DefaultFiles(string rid)
    {
        string extension = rid == "win-x64" ? ".exe" : "";
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in new[]
        {
            "GMPDT" + extension, "GMPDT.Linux.dll", "GMPDT.Linux.deps.json", "GMPDT.Linux.runtimeconfig.json",
            "mcp/GMPDT.Mcp" + extension, "mcp/GMPDT.Mcp.dll", "updater/GMPDT.UpdateHelper" + extension,
            "updater/GMPDT.UpdateHelper.dll", "updater/GMPDT.UpdateHelper.deps.json", "updater/GMPDT.UpdateHelper.runtimeconfig.json",
            "notes/Editor guide (01).txt", "notes/" + new string('P', 100) + ".txt",
        })
            files.Add("GMPDT/" + name, "payload");
        files.Add("GMPDT/BUILD-INFO.txt", $"Commit: {Commit}\nRuntime: {rid}\nConfiguration: framework-dependent unified distribution\n");
        files.Add("GMPDT/PACKAGE-FILES.txt", "");
        files["GMPDT/PACKAGE-FILES.txt"] = string.Concat(files.Keys.OrderBy(k => k, StringComparer.Ordinal)
            .Select(k => k["GMPDT/".Length..] + "\n"));
        return files;
    }

    private static byte[] CreatePackage(string rid, Dictionary<string, string> files, bool addLink)
    {
        using var result = new MemoryStream();
        if (rid == "win-x64")
        {
            using var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true);
            foreach (var file in files)
            {
                using Stream output = zip.CreateEntry(file.Key).Open();
                output.Write(Encoding.UTF8.GetBytes(file.Value));
            }
            if (addLink)
            {
                ZipArchiveEntry link = zip.CreateEntry("GMPDT/link");
                link.ExternalAttributes = unchecked((int)0xA1FF0000);
                using Stream output = link.Open();
                output.Write("GMPDT.exe"u8);
            }
        }
        else
        {
            using var gzip = new GZipStream(result, CompressionLevel.Fastest, leaveOpen: true);
            using var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true);
            tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "GMPDT/"));
            foreach (var file in files)
            {
                using var content = new MemoryStream(Encoding.UTF8.GetBytes(file.Value));
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, file.Key) { DataStream = content });
            }
            if (addLink)
                tar.WriteEntry(new PaxTarEntry(TarEntryType.HardLink, "GMPDT/link") { LinkName = "GMPDT/GMPDT" });
        }
        return result.ToArray();
    }

    private sealed class Scenario : IDisposable
    {
        private readonly string _rid;
        private readonly string _packageDigest;
        private string _manifestDigest;
        internal string Root { get; }
        internal string Installed { get; }
        internal string AssetName => _rid == "win-x64" ? "GMPDT-win-x64.zip" : "GMPDT-linux-x64.tar.gz";
        internal byte[] Package { get; }
        internal byte[] Manifest { get; private set; }
        internal string RedirectHost { get; init; }
        internal List<Uri> Requested { get; } = [];

        internal Scenario(string rid, Action<Dictionary<string, string>> alter = null, bool addLink = false)
        {
            _rid = rid;
            Root = Directory.CreateTempSubdirectory("gmpdt-stage-test-").FullName;
            Installed = Directory.CreateDirectory(Path.Combine(Root, "live")).FullName;
            File.WriteAllText(Path.Combine(Installed, "keep.txt"), "prior installation");
            Dictionary<string, string> files = DefaultFiles(rid);
            alter?.Invoke(files);
            Package = CreatePackage(rid, files, addLink);
            _packageDigest = Hash(Package);
            SetManifest(_packageDigest + "  " + AssetName + "\n" + new string('0', 64) + "  GMPDT-source.zip\n");
        }

        internal void SetManifest(string value)
        {
            Manifest = Encoding.ASCII.GetBytes(value);
            _manifestDigest = Hash(Manifest);
        }

        private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

        internal Task<StagedUpdate> RunAsync() => RunAsync(0);

        internal async Task<StagedUpdate> RunAsync(long packageLengthOffset = 0,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken == default)
                cancellationToken = TestContext.Current.CancellationToken;
            using var client = new HttpClient(new FakeDownload(this));
            return await UpdateStaging.DownloadAsync(client, Installed,
                new Uri(DownloadRoot + AssetName), Package.Length + packageLengthOffset,
                new Uri(DownloadRoot + "SHA256SUMS.txt"), Manifest.Length, _packageDigest,
                _manifestDigest, Commit, _rid, cancellationToken);
        }

        internal void AssertNoScratch()
        {
            Assert.Empty(Directory.EnumerateDirectories(Root, ".gmpdt-update-*"));
            Assert.Equal("prior installation", File.ReadAllText(Path.Combine(Installed, "keep.txt")));
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);

        private sealed class FakeDownload(Scenario scenario) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                ct.ThrowIfCancellationRequested();
                Uri uri = request.RequestUri;
                scenario.Requested.Add(uri);
                HttpResponseMessage response;
                if (uri.AbsolutePath.EndsWith("/SHA256SUMS.txt", StringComparison.Ordinal))
                    response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(scenario.Manifest) };
                else if (uri.Host == "github.com" && scenario.RedirectHost != null)
                {
                    response = new(HttpStatusCode.Found);
                    response.Headers.Location = new Uri("https://" + scenario.RedirectHost +
                        "/github-production-release-asset/1/fixture?signature=fixture");
                }
                else
                    response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(scenario.Package) };
                response.RequestMessage = request;
                return Task.FromResult(response);
            }
        }
    }
}
