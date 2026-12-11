// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone.Updater;

internal sealed record InstalledUpdateBuild(string Commit, string Runtime)
{
    internal string Tag => "unified-" + Commit[..7];

    internal static InstalledUpdateBuild? TryRead(string installDirectory)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return null;
        string? runtime = OperatingSystem.IsWindows() ? "win-x64"
            : OperatingSystem.IsLinux() ? "linux-x64"
            : null;
        return runtime is null ? null : TryRead(installDirectory, runtime);
    }

    internal static InstalledUpdateBuild? TryRead(string installDirectory, string expectedRuntime)
    {
        if (!UpdateFeed.IsRuntime(expectedRuntime))
            return null;
        const string commitPrefix = "Commit: ";
        try
        {
            using FileStream file = File.OpenRead(Path.Combine(installDirectory, "BUILD-INFO.txt"));
            if (file.Length is <= 0 or > 4096)
                return null;
            using StreamReader reader = new(file);
            string? line = reader.ReadLine();
            if (line is null || !line.StartsWith(commitPrefix, StringComparison.Ordinal) ||
                !UpdateFeed.IsLowerHex(line.AsSpan(commitPrefix.Length), 40) ||
                reader.ReadLine() != "Runtime: " + expectedRuntime)
                return null;
            // Tolerate the optional "Version: " line emitted by the first
            // 2.0.0 manual archives so those installs can still update.
            // New packages remain strict (3 lines) via UpdateStaging.
            string? third = reader.ReadLine();
            if (third is not null && third.StartsWith("Version: ", StringComparison.Ordinal))
                third = reader.ReadLine();
            if (third != "Configuration: framework-dependent unified distribution" ||
                reader.ReadLine() is not null)
                return null;
            return new InstalledUpdateBuild(line[commitPrefix.Length..], expectedRuntime);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}

internal sealed record UpdateRelease(
    string Tag, string Commit, string Name, string Notes, Uri PageUri,
    Uri PackageUri, long PackageSize, string PackageSha256,
    Uri ChecksumsUri, long ChecksumsSize, string ChecksumsSha256);

internal sealed class UpdateFeed
{
    private const string RepositoryPath = "lowonopsec/GMPDT-Open";
    private const string Api = "https://api.github.com/repos/" + RepositoryPath + "/";
    private const string Public = "https://github.com/" + RepositoryPath + "/releases/";
    private const string TagPrefix = "unified-";
    private const int MaxReleaseJson = 512 * 1024;
    private const int MaxTagJson = 16 * 1024;
    private const int MaxCompareJson = 8 * 1024 * 1024;
    private static readonly HttpClient DefaultClient = new(new HttpClientHandler { AllowAutoRedirect = false });
    private readonly HttpClient _client;

    internal UpdateFeed(HttpClient? client = null) => _client = client ?? DefaultClient;

    internal async Task<UpdateRelease?> CheckAsync(InstalledUpdateBuild installed, CancellationToken cancellationToken = default)
    {
        if (!IsLowerHex(installed.Commit, 40) || !IsRuntime(installed.Runtime))
            throw new ArgumentException("Unrecognized GMPDT installation.", nameof(installed));

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        CancellationToken token = deadline.Token;

        using JsonDocument? release = await ReadAsync("releases/latest", MaxReleaseJson, token, allowNotFound: true).ConfigureAwait(false);
        if (release is null)
            return null;
        JsonElement data = release.RootElement;
        string? tag = String(data, "tag_name");
        if (!IsFalse(data, "draft") || !IsFalse(data, "prerelease") ||
            tag is null || !tag.StartsWith(TagPrefix, StringComparison.Ordinal) ||
            !IsLowerHex(tag.AsSpan(TagPrefix.Length), 7))
            return null;

        // A short tag is not an identity. Resolve it to the exact immutable source commit.
        using JsonDocument? tagData = await ReadAsync("git/ref/tags/" + tag, MaxTagJson, token).ConfigureAwait(false);
        JsonElement tagRef = tagData!.RootElement;
        JsonElement target = Member(tagRef, "object");
        string? commit = String(target, "sha");
        if (String(tagRef, "ref") != "refs/tags/" + tag ||
            String(target, "type") != "commit" || !IsLowerHex(commit, 40) ||
            commit![..7] != tag[TagPrefix.Length..])
            throw InvalidMetadata("release tag does not match its commit");
        if (commit == installed.Commit)
            return null;

        // Compare whole hashes rather than GitHub release dates or short hash ordering.
        // Fetch only one commit on the second page; GitHub lists changed files on page 1 only.
        using JsonDocument? compare = await ReadAsync($"compare/{installed.Commit}...{commit}?per_page=1&page=2", MaxCompareJson, token).ConfigureAwait(false);
        JsonElement history = compare!.RootElement;
        if (String(Member(history, "base_commit"), "sha") != installed.Commit)
            throw InvalidMetadata("comparison base does not match the installed commit");
        if (String(history, "status") is "behind" or "diverged" or "identical")
            return null;
        if (String(history, "status") != "ahead" ||
            String(Member(history, "merge_base_commit"), "sha") != installed.Commit ||
            Int64(history, "ahead_by") is null or <= 0 || Int64(history, "behind_by") != 0)
            throw InvalidMetadata("could not verify that the update follows the installed build");

        string packageName = installed.Runtime == "win-x64" ? "GMPDT-win-x64.zip" : "GMPDT-linux-x64.tar.gz";
        JsonElement assets = Member(data, "assets");
        if (assets.ValueKind != JsonValueKind.Array)
            throw InvalidMetadata("missing release assets");

        var package = ReadRequiredAsset(assets, tag, packageName, 256L * 1024 * 1024);
        var checksums = ReadRequiredAsset(assets, tag, "SHA256SUMS.txt", 64 * 1024);
        string title = Limit(String(data, "name"), 160).Trim();
        return new UpdateRelease(tag, commit, title.Length == 0 ? tag : title,
            Limit(String(data, "body"), 12_000), new Uri(Public + "tag/" + tag),
            package.Uri, package.Size, package.Digest, checksums.Uri, checksums.Size, checksums.Digest);
    }

    internal static bool IsRuntime(string? runtime) => runtime is "win-x64" or "linux-x64";

    internal static bool IsLowerHex(ReadOnlySpan<char> value, int length)
    {
        if (value.Length != length)
            return false;
        foreach (char character in value)
            if (character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
                return false;
        return true;
    }

    private async Task<JsonDocument?> ReadAsync(string path, int limit, CancellationToken token, bool allowNotFound = false)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, Api + path);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("GMPDT-Updater/1.0");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using HttpResponseMessage response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode == HttpStatusCode.TooManyRequests ||
            response.StatusCode == HttpStatusCode.Forbidden && response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) &&
            System.Linq.Enumerable.Contains(values, "0"))
            throw new HttpRequestException("GitHub is limiting update checks. Try again later.", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit)
            throw InvalidMetadata("response exceeded its size limit");

        using Stream body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using MemoryStream buffer = new();
        byte[] bytes = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(bytes, token).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + read > limit)
                throw InvalidMetadata("response exceeded its size limit");
            buffer.Write(bytes, 0, read);
        }
        buffer.Position = 0;
        return await JsonDocument.ParseAsync(buffer, new JsonDocumentOptions { MaxDepth = 32 }, token).ConfigureAwait(false);
    }

    private static (Uri Uri, long Size, string Digest) ReadRequiredAsset(JsonElement assets, string tag, string name, long maxSize)
    {
        JsonElement match = default;
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if (String(asset, "name") != name)
                continue;
            if (match.ValueKind != JsonValueKind.Undefined)
                throw InvalidMetadata($"duplicate asset {name}");
            match = asset;
        }
        string expectedUrl = Public + "download/" + tag + "/" + name;
        string? digest = String(match, "digest");
        const string digestPrefix = "sha256:";
        long? size = Int64(match, "size");
        if (String(match, "state") != "uploaded" ||
            String(match, "browser_download_url") != expectedUrl ||
            size is null or <= 0 || size > maxSize ||
            digest is null || !digest.StartsWith(digestPrefix, StringComparison.Ordinal) ||
            !IsLowerHex(digest.AsSpan(digestPrefix.Length), 64))
            throw InvalidMetadata($"missing or invalid asset {name}");
        return (new Uri(expectedUrl), size.Value, digest[digestPrefix.Length..]);
    }

    private static InvalidDataException InvalidMetadata(string reason) => new("Invalid GMPDT update information: " + reason + ".");
    private static JsonElement Member(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement found) ? found : default;
    private static string? String(JsonElement value, string name) =>
        Member(value, name) is { ValueKind: JsonValueKind.String } found ? found.GetString() : null;
    private static long? Int64(JsonElement value, string name) =>
        Member(value, name) is { ValueKind: JsonValueKind.Number } found && found.TryGetInt64(out long result) ? result : null;
    private static bool IsFalse(JsonElement value, string name) => Member(value, name).ValueKind == JsonValueKind.False;
    private static string Limit(string? text, int maxLength) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= maxLength ? text : text[..maxLength];
}
