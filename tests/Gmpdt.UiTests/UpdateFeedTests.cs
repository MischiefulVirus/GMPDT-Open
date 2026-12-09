// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Net;
using System.Text.Json;
using PaintClone.Updater;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class UpdateFeedTests
{
    private const string Old = "1234567a1234567a1234567a1234567a1234567a";
    private const string New = "abcdef0babcdef0babcdef0babcdef0babcdef0b";
    private const string Tag = "unified-abcdef0";
    private const string Root = "https://github.com/lowonopsec/GMPDT-Open/releases/download/" + Tag + "/";

    [Theory]
    [InlineData("win-x64", "GMPDT-win-x64.zip")]
    [InlineData("linux-x64", "GMPDT-linux-x64.tar.gz")]
    public async Task ReturnsExactObservedNewerPackage(string runtime, string expectedPackage)
    {
        using FakeGithub github = new(Release(), TagRef(), Comparison());
        using HttpClient http = new(github);
        UpdateRelease update = Assert.IsType<UpdateRelease>(
            await new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(Old, runtime), TestContext.Current.CancellationToken));
        Assert.Equal(Tag, update.Tag);
        Assert.Equal(New, update.Commit);
        Assert.Equal(Root + expectedPackage, update.PackageUri.AbsoluteUri);
        Assert.Equal(Root + "SHA256SUMS.txt", update.ChecksumsUri.AbsoluteUri);
        Assert.Equal(100L, update.PackageSize);
        Assert.Equal(256L, update.ChecksumsSize);
        Assert.Equal(new string('a', 64), update.PackageSha256);
        Assert.Equal(new string('b', 64), update.ChecksumsSha256);
        Assert.Equal(new[] {
            "/repos/lowonopsec/GMPDT-Open/releases/latest",
            "/repos/lowonopsec/GMPDT-Open/git/ref/tags/" + Tag,
            $"/repos/lowonopsec/GMPDT-Open/compare/{Old}...{New}?per_page=1&page=2"
        }, github.Requests);
    }

    [Fact]
    public async Task SameBuildIsNotAnUpdateEvenIfReleasedLater()
    {
        using FakeGithub github = new(Release(), TagRef());
        using HttpClient http = new(github);
        Assert.Null(await new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(New, "win-x64"), TestContext.Current.CancellationToken));
        Assert.Equal(2, github.Requests.Count);
    }

    [Theory]
    [InlineData("behind")]
    [InlineData("diverged")]
    [InlineData("identical")]
    public async Task NonDescendantIsNeverOffered(string comparison)
    {
        using FakeGithub github = new(Release(), TagRef(), Comparison(status: comparison));
        using HttpClient http = new(github);
        Assert.Null(await new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(Old, "linux-x64"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectsWrongCommitOrMergeBase()
    {
        using FakeGithub incorrectTag = new(Release(), TagRef(Old));
        using HttpClient tagClient = new(incorrectTag);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateFeed(tagClient).CheckAsync(new InstalledUpdateBuild(Old, "linux-x64"), TestContext.Current.CancellationToken));
        using FakeGithub incorrectBase = new(Release(), TagRef(), Comparison(mergeBase: New));
        using HttpClient compareClient = new(incorrectBase);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateFeed(compareClient).CheckAsync(new InstalledUpdateBuild(Old, "linux-x64"), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task NeverOffersDraftOrPrerelease(bool draft, bool prerelease)
    {
        using FakeGithub github = new(Release(draft: draft, prerelease: prerelease));
        using HttpClient http = new(github);
        Assert.Null(await new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(Old, "linux-x64"), TestContext.Current.CancellationToken));
        Assert.Single(github.Requests);
    }

    [Theory]
    [InlineData("wrong-host")]
    [InlineData("wrong-tag")]
    [InlineData("missing-digest")]
    [InlineData("oversized")]
    [InlineData("not-uploaded")]
    [InlineData("duplicate")]
    public async Task UnverifiedOrAmbiguousAssetsDoNotReachInstaller(string problem)
    {
        const string linux = "GMPDT-linux-x64.tar.gz";
        object candidate = Asset(linux);
        object badCandidate = problem switch
        {
            "wrong-host" => Asset(linux, url: "https://other.example/payload"),
            "wrong-tag" => Asset(linux, url: Root.Replace(Tag, "unified-1234567") + linux),
            "missing-digest" => Asset(linux, digest: ""),
            "oversized" => Asset(linux, size: long.MaxValue),
            "not-uploaded" => Asset(linux, state: "new"),
            _ => candidate
        };
        object manifest = Asset("SHA256SUMS.txt", 256, digest: "sha256:" + new string('b', 64));
        object[] assets = problem == "duplicate" ? new[] { candidate, badCandidate, manifest } : new[] { badCandidate, manifest };
        using FakeGithub github = new(Release(assets), TagRef(), Comparison());
        using HttpClient http = new(github);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(Old, "linux-x64"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NoPublishedReleaseDoesNotOfferAnUpdate()
    {
        using FakeGithub github = new(new HttpResponseMessage(HttpStatusCode.NotFound));
        using HttpClient http = new(github);
        Assert.Null(await new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(Old, "linux-x64"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReportsThrottlingRatherThanSayingUpToDate()
    {
        HttpResponseMessage response = new(HttpStatusCode.Forbidden);
        response.Headers.Add("X-RateLimit-Remaining", "0");
        using FakeGithub github = new(response);
        using HttpClient http = new(github);
        HttpRequestException problem = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(Old, "linux-x64"), TestContext.Current.CancellationToken));
        Assert.Contains("limiting update checks", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OversizedResponseIsRejected()
    {
        using FakeGithub github = new(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 600_000)) });
        using HttpClient http = new(github);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new UpdateFeed(http).CheckAsync(new InstalledUpdateBuild(Old, "win-x64"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void AbsentMalformedOrMismatchedBuildInfoDoesNotIdentifyAnInstall()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("gmpdt-update-feed-");
        try
        {
            string marker = Path.Combine(temp.FullName, "BUILD-INFO.txt");
            Assert.Null(InstalledUpdateBuild.TryRead(temp.FullName, "linux-x64"));
            File.WriteAllText(marker, $"Commit: {Old}\r\nRuntime: linux-x64\r\nConfiguration: framework-dependent unified distribution\r\n");
            Assert.Equal(new InstalledUpdateBuild(Old, "linux-x64"), InstalledUpdateBuild.TryRead(temp.FullName, "linux-x64"));
            Assert.Null(InstalledUpdateBuild.TryRead(temp.FullName, "win-x64"));
            File.AppendAllText(marker, "unexpected\n");
            Assert.Null(InstalledUpdateBuild.TryRead(temp.FullName, "linux-x64"));
        }
        finally { temp.Delete(recursive: true); }
    }

    private static HttpResponseMessage Release(object[]? assets = null, bool draft = false, bool prerelease = false) => Json(new {
        tag_name = Tag, draft, prerelease, name = "Update Test", body = "Changes",
        assets = assets ?? new[] { Asset("GMPDT-win-x64.zip"), Asset("GMPDT-linux-x64.tar.gz"),
            Asset("SHA256SUMS.txt", 256, digest: "sha256:" + new string('b', 64)) }
    });

    private static object Asset(string name, long size = 100, string? url = null, string? digest = null, string state = "uploaded") =>
        new { name, size, state, browser_download_url = url ?? Root + name, digest = digest ?? "sha256:" + new string('a', 64) };

    private static HttpResponseMessage TagRef(string commit = New) =>
        Json(new { @ref = "refs/tags/" + Tag, @object = new { type = "commit", sha = commit } });

    private static HttpResponseMessage Comparison(string status = "ahead", string mergeBase = Old) =>
        Json(new { status, ahead_by = 1, behind_by = 0, base_commit = new { sha = Old }, merge_base_commit = new { sha = mergeBase } });

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value))
    };

    private sealed class FakeGithub(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        internal List<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https", request.RequestUri!.Scheme);
            Assert.Equal("api.github.com", request.RequestUri.Host);
            Assert.NotEmpty(request.Headers.UserAgent);
            Requests.Add(request.RequestUri.PathAndQuery);
            Assert.NotEmpty(_responses);
            return Task.FromResult(_responses.Dequeue());
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                foreach (HttpResponseMessage response in _responses)
                    response.Dispose();
            base.Dispose(disposing);
        }
    }
}
