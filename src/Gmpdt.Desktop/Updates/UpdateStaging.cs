// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone.Updater;

// The unsigned GitHub release is the trust boundary. No archive is parsed until the
// official API asset digest AND the independently downloaded checksum list agree.
internal static class UpdateStaging
{
    private const string DownloadRoot = "https://github.com/lowonopsec/GMPDT-Open/releases/download/";
    private const string ChecksumsName = "SHA256SUMS.txt";
    private const string InventoryName = "PACKAGE-FILES.txt";
    private const long MaxPackageBytes = 192L * 1024 * 1024;
    private const long MaxFileBytes = PackageContentSeal.MaxFileBytes;
    private const long MaxExpandedBytes = PackageContentSeal.MaxTotalBytes;
    private const int MaxEntries = PackageContentSeal.MaxFiles;
    private const int MaxManifestBytes = 16 * 1024;
    private const int MaxInventoryBytes = 512 * 1024;
    private const int MaxPaxBytes = 16 * 1024;
    private const int BufferSize = 64 * 1024;

    internal static HttpClient CreateDownloadClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.None,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    internal static async Task<StagedUpdate> DownloadAsync(
        HttpClient client, string installDirectory, Uri packageUrl, long packageSize,
        Uri manifestUrl, long manifestSize, string apiPackageSha256, string apiManifestSha256,
        string expectedCommit, string rid, CancellationToken cancellationToken, IProgress<double> progress = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        string assetName = AssetName(rid);
        if (!IsLowerHex(expectedCommit, 40))
            throw Invalid("Invalid update build identity.");
        ValidateOfficialUrl(packageUrl, expectedCommit, assetName);
        ValidateOfficialUrl(manifestUrl, expectedCommit, ChecksumsName);
        byte[] packageDigest = ParseDigest(apiPackageSha256);
        byte[] manifestDigest = ParseDigest(apiManifestSha256);
        if (packageSize <= 0 || packageSize > MaxPackageBytes ||
            manifestSize <= 0 || manifestSize > MaxManifestBytes)
            throw Invalid("The release reports an unsupported download size.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(8));
        CancellationToken token = timeout.Token;
        try
        {
            using var manifest = new MemoryStream((int)manifestSize);
            await DownloadVerifiedAsync(client, manifestUrl, manifestSize, manifestDigest, manifest, null, token)
                .ConfigureAwait(false);
            VerifyChecksums(manifest.ToArray(), assetName, packageDigest);
            string scratch = CreateScratch(installDirectory);
            try
            {
                string archive = Path.Combine(scratch, assetName);
                string expectedSeal;
                // Extract from the very handle that received the verified bytes, not a reopened path.
                await using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                    BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await DownloadVerifiedAsync(client, packageUrl, packageSize, packageDigest, output, progress, token)
                        .ConfigureAwait(false);
                    output.Position = 0;
                    expectedSeal = rid == "win-x64"
                        ? await ExtractZipAsync(output, scratch, token).ConfigureAwait(false)
                        : await ExtractTarAsync(output, scratch, token).ConfigureAwait(false);
                }
                var staged = new StagedUpdate(scratch, expectedSeal);
                ValidatePayload(staged.PayloadDirectory, expectedCommit, rid);
                File.Delete(archive);
                progress?.Report(1);
                return staged;
            }
            catch
            {
                StagedUpdate.Cleanup(scratch);
                throw;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The GMPDT update download or verification timed out.");
        }
        catch (HttpRequestException)
        {
            // In particular, don't surface a signed release CDN URL in error UI.
            throw new IOException("The official GMPDT update could not be downloaded.");
        }
    }

    private static string AssetName(string rid) => rid switch
    {
        "win-x64" => "GMPDT-win-x64.zip",
        "linux-x64" => "GMPDT-linux-x64.tar.gz",
        _ => throw Invalid("In-app updates do not support this platform."),
    };

    internal static bool IsLowerHex(string input, int length) =>
        input is not null && input.Length == length &&
        input.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static byte[] ParseDigest(string text)
    {
        if (text?.StartsWith("sha256:", StringComparison.Ordinal) == true)
            text = text[7..];
        if (!IsLowerHex(text, 64))
            throw Invalid("The release is missing valid SHA-256 verification data.");
        return Convert.FromHexString(text);
    }

    private static void ValidateOfficialUrl(Uri uri, string commit, string filename)
    {
        if (uri is null || !uri.IsAbsoluteUri ||
            !string.Equals(uri.AbsoluteUri, DownloadRoot + "unified-" + commit[..7] + "/" + filename,
                StringComparison.Ordinal))
            throw Invalid("The update download is not an official GMPDT release asset.");
    }

    private static bool IsReleaseCdn(Uri uri) =>
        uri is not null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
        (uri.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com"
            or "github-releases.githubusercontent.com") &&
        (uri.AbsolutePath.StartsWith("/github-production-release-asset/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/github-production-release-asset-2e65be/", StringComparison.Ordinal));

    private static async Task<HttpResponseMessage> OpenDownloadAsync(HttpClient client, Uri uri, CancellationToken ct)
    {
        for (int redirects = 0; redirects <= 4; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("GMPDT-Updater/1");
            HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            // Production CreateDownloadClient disables implicit redirects; also verify a supplied
            // client/handler did not silently resolve to a different origin.
            if (response.RequestMessage?.RequestUri is Uri actual && actual != uri && !IsReleaseCdn(actual))
            {
                response.Dispose();
                throw Invalid("The update server redirected outside GitHub's release service.");
            }
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                Uri location = response.Headers.Location;
                response.Dispose();
                if (!IsReleaseCdn(location))
                    throw Invalid("The update server redirected outside GitHub's release service.");
                uri = location;
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK)
            {
                response.Dispose();
                throw new IOException("The official GMPDT update download is unavailable.");
            }
            return response;
        }
        throw Invalid("The update server redirected too many times.");
    }

    private static async Task DownloadVerifiedAsync(HttpClient client, Uri url, long expectedSize, byte[] digest,
        Stream destination, IProgress<double> progress, CancellationToken ct)
    {
        using HttpResponseMessage response = await OpenDownloadAsync(client, url, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long declared && declared != expectedSize)
            throw Invalid("The update download size does not match the release metadata.");
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using Stream source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        byte[] buffer = new byte[BufferSize];
        long received = 0;
        int lastReportedPercent = -1;
        while (received < expectedSize)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, expectedSize - received)), ct)
                .ConfigureAwait(false);
            if (read == 0)
                throw Invalid("The update download was incomplete.");
            hash.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            // Progress<T> marshals to the UI thread. Report at most once per percent.
            int percent = (int)(95 * received / expectedSize);
            if (progress is not null && percent != lastReportedPercent)
            {
                progress.Report(percent / 100.0);
                lastReportedPercent = percent;
            }
        }
        if (await source.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false) != 0)
            throw Invalid("The update download exceeds its declared size.");
        if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), digest))
            throw Invalid("The update download failed SHA-256 verification.");
    }

    private static void VerifyChecksums(byte[] manifest, string assetName, byte[] expectedDigest)
    {
        if (manifest.Any(c => c != 10 && c != 13 && (c < 32 || c > 126)))
            throw Invalid("The release checksum list is invalid.");
        using var reader = new StringReader(Encoding.ASCII.GetString(manifest));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool found = false;
        while (reader.ReadLine() is string line)
        {
            if (line.Length < 67 || !line.AsSpan(64, 2).SequenceEqual("  ") ||
                !IsLowerHex(line[..64], 64) || !IsSafeComponent(line[66..]) || !seen.Add(line[66..]))
                throw Invalid("The release checksum list is invalid.");
            if (line[66..] == assetName)
            {
                if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(line[..64]), expectedDigest))
                    throw Invalid("The package digest does not match the release checksum list.");
                found = true;
            }
        }
        if (!found)
            throw Invalid("The release checksum list does not identify this platform's package.");
    }

    private static string CreateScratch(string installDirectory)
    {
        string fullInstall = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory));
        string parent = Path.GetDirectoryName(fullInstall);
        if (parent is null || !Directory.Exists(fullInstall))
            throw Invalid("This GMPDT installation cannot be updated in place.");
        for (var ancestor = new DirectoryInfo(fullInstall); ancestor is not null; ancestor = ancestor.Parent)
        {
            if ((ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
                throw Invalid("In-place updates cannot use linked installation folders.");
        }

        // Secret 128-bit name, only ever created as a direct sibling for a same-volume swap.
        string path = Path.Combine(parent, ".gmpdt-update-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
        if (Directory.Exists(path) || File.Exists(path))
            throw new IOException("Could not create a private update staging directory.");
        if (OperatingSystem.IsWindows())
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            SecurityIdentifier user = identity.User ?? throw new IOException("Could not identify the current Windows user.");
            var ACL = new DirectorySecurity();
            ACL.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            ACL.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
                AccessControlType.Allow));
            FileSystemAclExtensions.Create(new DirectoryInfo(path), ACL);
        }
        else
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw Invalid("The update staging directory cannot be a link.");
        return path;
    }

    private static async Task<string> ExtractZipAsync(Stream stream, string scratch, CancellationToken ct)
    {
        ValidateZipDirectory(stream);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var output = new ArchiveWriter(scratch, linux: false);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            bool directory = entry.FullName.EndsWith('/');
            int kind = (entry.ExternalAttributes >> 16) & 0xF000;
            int dosAttributes = entry.ExternalAttributes & 0xFFFF;
            if ((kind != 0 && kind != (directory ? 0x4000 : 0x8000)) ||
                (dosAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                (!directory && (dosAttributes & (int)FileAttributes.Directory) != 0))
                throw Invalid("The update ZIP contains a linked or unsupported file.");
            if (directory)
            {
                if (entry.Length != 0)
                    throw Invalid("The update ZIP contains a nonempty directory record.");
                output.AddDirectory(entry.FullName);
            }
            else
            {
                using Stream entryStream = entry.Open();
                await output.AddFileAsync(entry.FullName, entry.Length, entryStream, ct).ConfigureAwait(false);
            }
        }
        return output.ContentSeal.Finish();
    }

    private static void ValidateZipDirectory(Stream stream)
    {
        const int eocdSize = 22;
        if (stream.Length < eocdSize)
            throw Invalid("The update ZIP directory is missing.");
        byte[] tail = new byte[(int)Math.Min(stream.Length, 65535 + eocdSize)];
        long tailStart = stream.Length - tail.Length;
        stream.Position = tailStart;
        stream.ReadExactly(tail);
        for (int i = tail.Length - eocdSize; i >= 0; i--)
        {
            var end = tail.AsSpan(i);
            if (BinaryPrimitives.ReadUInt32LittleEndian(end) != 0x06054b50 ||
                BinaryPrimitives.ReadUInt16LittleEndian(end[20..]) != tail.Length - i - eocdSize)
                continue;
            int count = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
            long start = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
            if (BinaryPrimitives.ReadUInt16LittleEndian(end[4..]) != 0 ||
                BinaryPrimitives.ReadUInt16LittleEndian(end[6..]) != 0 ||
                BinaryPrimitives.ReadUInt16LittleEndian(end[8..]) != count ||
                count is <= 0 or > MaxEntries || size > 8 * 1024 * 1024 ||
                start + size != tailStart + i)
                throw Invalid("The update ZIP directory has unsupported bounds.");
            // Some readers enumerate by directory length, not the declared count.
            stream.Position = start;
            Span<byte> record = stackalloc byte[46];
            for (int n = 0; n < count; n++)
            {
                if (stream.Position + record.Length > start + size)
                    throw Invalid("The update ZIP directory is truncated.");
                stream.ReadExactly(record);
                if (BinaryPrimitives.ReadUInt32LittleEndian(record) != 0x02014b50)
                    throw Invalid("The update ZIP directory contains an invalid record.");
                int name = BinaryPrimitives.ReadUInt16LittleEndian(record[28..]);
                int extra = BinaryPrimitives.ReadUInt16LittleEndian(record[30..]);
                int comment = BinaryPrimitives.ReadUInt16LittleEndian(record[32..]);
                if (name is <= 0 or > 512 || extra > 1024 || comment > 1024)
                    throw Invalid("The update ZIP contains an oversized record.");
                stream.Position += name + extra + comment;
            }
            if (stream.Position != start + size)
                throw Invalid("The update ZIP directory count is inaccurate.");
            return;
        }
        throw Invalid("The update ZIP directory is missing.");
    }

    private static async Task<string> ExtractTarAsync(Stream stream, string scratch, CancellationToken ct)
    {
        // Check raw bounds first: TarReader resolves PAX path records before exposing entries.
        await using (var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true))
            await ValidateTarBoundsAsync(gzip, ct).ConfigureAwait(false);
        stream.Position = 0;
        await using var decoded = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        await using var reader = new TarReader(decoded);
        var output = new ArchiveWriter(scratch, linux: true);
        while (await reader.GetNextEntryAsync(copyData: false, cancellationToken: ct).ConfigureAwait(false)
            is TarEntry entry)
        {
            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    if (entry.Length != 0)
                        throw Invalid("The update TAR contains an invalid directory record.");
                    output.AddDirectory(entry.Name);
                    break;
                case TarEntryType.RegularFile:
                case TarEntryType.V7RegularFile:
                    await output.AddFileAsync(entry.Name, entry.Length, entry.DataStream ?? Stream.Null, ct)
                        .ConfigureAwait(false);
                    break;
                default:
                    throw Invalid("The update TAR contains a linked or unsupported file.");
            }
        }
        return output.ContentSeal.Finish();
    }

    private static async Task ValidateTarBoundsAsync(Stream decoded, CancellationToken ct)
    {
        byte[] header = new byte[512];
        byte[] buffer = new byte[BufferSize];
        long totalFiles = 0;
        int entries = 0;
        bool hasPax = false;
        while (true)
        {
            await decoded.ReadExactlyAsync(header, ct).ConfigureAwait(false);
            if (header.All(b => b == 0))
            {
                if (hasPax)
                    throw Invalid("The update TAR ends in an incomplete PAX record.");
                await decoded.ReadExactlyAsync(header, ct).ConfigureAwait(false);
                if (header.Any(b => b != 0))
                    throw Invalid("The update TAR terminator is invalid.");
                // Python's tar writer pads its final block to 10240 bytes. Read to gzip EOF
                // as well, so truncated/bad gzip streams never pass during extraction.
                int padding = 0;
                int read;
                while ((read = await decoded.ReadAsync(buffer.AsMemory(0, 10241 - padding), ct).ConfigureAwait(false)) != 0)
                {
                    padding += read;
                    if (padding > 10240 || buffer.AsSpan(0, read).IndexOfAnyExcept((byte)0) >= 0)
                        throw Invalid("The update TAR has unexpected data after its terminator.");
                }
                if (entries == 0)
                    throw Invalid("The update TAR has no files.");
                return;
            }
            if (!header.AsSpan(257, 6).SequenceEqual("ustar\0"u8))
                throw Invalid("The update TAR has an unsupported header.");
            long checksum = ReadTarOctal(header.AsSpan(148, 8));
            int computed = 0;
            for (int i = 0; i < header.Length; i++)
                computed += i is >= 148 and <= 155 ? 32 : header[i];
            if (checksum != computed)
                throw Invalid("The update TAR header checksum is invalid.");
            long length = ReadTarOctal(header.AsSpan(124, 12));
            byte kind = header[156];
            if (kind == (byte)'x')
            {
                if (hasPax || length is <= 0 or > MaxPaxBytes)
                    throw Invalid("The update TAR PAX metadata is oversized or repeated.");
                hasPax = true;
                await decoded.ReadExactlyAsync(buffer.AsMemory(0, (int)length), ct).ConfigureAwait(false);
                ValidatePax(buffer.AsSpan(0, (int)length));
                await SkipExactAsync(decoded, (512 - (length % 512)) % 512, buffer, ct).ConfigureAwait(false);
                continue;
            }
            hasPax = false;
            if (++entries > MaxEntries ||
                (kind != 0 && kind != (byte)'0' && kind != (byte)'5') ||
                (kind == (byte)'5' && length != 0) ||
                length < 0 || length > MaxFileBytes || (totalFiles += length) > MaxExpandedBytes)
                throw Invalid("The update TAR has unsupported entries or expansion bounds.");
            await SkipExactAsync(decoded, ((length + 511) / 512) * 512, buffer, ct).ConfigureAwait(false);
        }
    }

    private static long ReadTarOctal(ReadOnlySpan<byte> field)
    {
        while (!field.IsEmpty && field[0] == 32)
            field = field[1..];
        int i = 0;
        long n = 0;
        while (i < field.Length && field[i] is >= (byte)'0' and <= (byte)'7')
            n = checked((n * 8) + (field[i++] - '0'));
        if (i == 0 || field[i..].IndexOfAnyExcept((byte)0, (byte)32) >= 0)
            throw Invalid("The update TAR has an invalid numeric field.");
        return n;
    }

    private static void ValidatePax(ReadOnlySpan<byte> data)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (!data.IsEmpty)
        {
            int sep = data.IndexOf((byte)' ');
            if (sep is < 1 or > 5)
                throw Invalid("The update TAR PAX field length is invalid.");
            int length = 0;
            for (int i = 0; i < sep; i++)
            {
                if (data[i] is < (byte)'0' or > (byte)'9')
                    throw Invalid("The update TAR PAX field length is invalid.");
                length = (length * 10) + (data[i] - '0');
            }
            if (length <= sep + 3 || length > data.Length || data[length - 1] != '\n')
                throw Invalid("The update TAR PAX field is truncated.");
            var field = data[(sep + 1)..(length - 1)];
            int equals = field.IndexOf((byte)'=');
            if (equals <= 0 || field.IndexOf((byte)0) >= 0 || field.IndexOf((byte)'\n') >= 0)
                throw Invalid("The update TAR PAX field is invalid.");
            string key = Encoding.ASCII.GetString(field[..equals]);
            if (key is not ("path" or "mtime" or "atime" or "ctime" or "uid" or "gid" or "uname" or "gname") ||
                !seen.Add(key))
                throw Invalid("The update TAR PAX field is unsupported or duplicated.");
            data = data[length..];
        }
    }

    private static async Task SkipExactAsync(Stream stream, long size, byte[] buffer, CancellationToken ct)
    {
        while (size != 0)
        {
            int chunk = (int)Math.Min(buffer.Length, size);
            await stream.ReadExactlyAsync(buffer.AsMemory(0, chunk), ct).ConfigureAwait(false);
            size -= chunk;
        }
    }

    internal static void ValidatePayload(string payload, string commit, string rid)
    {
        _ = AssetName(rid);
        string launcher = rid == "win-x64" ? "GMPDT.exe" : "GMPDT";
        string suffix = rid == "win-x64" ? ".exe" : "";
        string[] required =
        [
            launcher, "GMPDT.Linux.dll", "GMPDT.Linux.deps.json", "GMPDT.Linux.runtimeconfig.json",
            "mcp/GMPDT.Mcp" + suffix, "mcp/GMPDT.Mcp.dll", InventoryName, "BUILD-INFO.txt",
            "updater/GMPDT.UpdateHelper" + suffix, "updater/GMPDT.UpdateHelper.dll",
            "updater/GMPDT.UpdateHelper.deps.json", "updater/GMPDT.UpdateHelper.runtimeconfig.json",
        ];
        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories))
            actual.Add(Path.GetRelativePath(payload, file).Replace('\\', '/'));
        if (!required.All(actual.Contains))
            throw Invalid("The extracted package is missing the editor, updater, bridge, or provenance files.");
        string info = Path.Combine(payload, "BUILD-INFO.txt");
        if (new FileInfo(info).Length > 512)
            throw Invalid("The extracted package build identity is oversized.");
        string[] lines = File.ReadAllLines(info);
        if (!IsLowerHex(commit, 40) || lines.Length != 3 ||
            lines[0] != $"Commit: {commit}" || lines[1] != $"Runtime: {rid}" ||
            lines[2] != "Configuration: framework-dependent unified distribution")
            throw Invalid("The extracted package does not match the advertised GMPDT build.");

        string inventory = Path.Combine(payload, InventoryName);
        if (new FileInfo(inventory).Length > MaxInventoryBytes)
            throw Invalid("The extracted package inventory is oversized.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in File.ReadLines(inventory, new UTF8Encoding(false, throwOnInvalidBytes: true)))
        {
            if (name.Length == 0 || !names.Add(name))
                throw Invalid("The extracted package inventory is invalid.");
        }
        if (!actual.SetEquals(names))
            throw Invalid("The extracted package does not match its file inventory.");
    }

    private static bool IsSafeComponent(string component)
    {
        if (component.Length is <= 0 or > 200 || component[0] == ' ' ||
            component[^1] is '.' or ' ' || component is "." or ".." ||
            !component.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9'
                or '-' or '_' or '.' or ' ' or '(' or ')' or '[' or ']' or '+' or '@'))
            return false;
        string stem = component.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL") &&
            !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '1' and <= '9');
    }

    private static InvalidDataException Invalid(string message) => new(message);

    private sealed class ArchiveWriter(string scratch, bool linux)
    {
        private readonly Dictionary<string, (string Spelling, bool Directory, bool Explicit)> _paths =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly byte[] _buffer = new byte[BufferSize];
        private int _entries;
        private long _total;
        internal PackageContentSeal ContentSeal { get; } = new();

        internal void AddDirectory(string name) => _ = AddPath(name, directory: true);

        internal async Task AddFileAsync(string name, long length, Stream source, CancellationToken ct)
        {
            if (length < 0 || length > MaxFileBytes || (_total += length) > MaxExpandedBytes)
                throw Invalid("The update archive expands beyond the supported size.");
            string path = AddPath(name, directory: false);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                long left = length;
                while (left != 0)
                {
                    int chunk = (int)Math.Min(left, _buffer.Length);
                    int read = await source.ReadAsync(_buffer.AsMemory(0, chunk), ct).ConfigureAwait(false);
                    if (read == 0)
                        throw Invalid("The update archive contains a truncated file.");
                    digest.AppendData(_buffer, 0, read);
                    await file.WriteAsync(_buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    left -= read;
                }
                if (await source.ReadAsync(_buffer.AsMemory(0, 1), ct).ConfigureAwait(false) != 0)
                    throw Invalid("The update archive contains a file with an incorrect size.");
            }
            ContentSeal.Add(name["GMPDT/".Length..], length, digest.GetHashAndReset());
            if (linux && !OperatingSystem.IsWindows() &&
                name is "GMPDT/GMPDT" or "GMPDT/mcp/GMPDT.Mcp" or "GMPDT/updater/GMPDT.UpdateHelper")
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        private string AddPath(string path, bool directory)
        {
            if (++_entries > MaxEntries || path.Length > 512)
                throw Invalid("The update archive contains too many entries or an oversized path.");
            if (directory && path.EndsWith('/'))
                path = path[..^1];
            string[] parts = path.Split('/');
            if (parts.Length > 20 || parts[0] != "GMPDT" || (!directory && parts.Length == 1) ||
                !parts.All(IsSafeComponent))
                throw Invalid("The update archive has an invalid file path.");

            string relative = "";
            string full = scratch;
            for (int i = 0; i < parts.Length; i++)
            {
                bool last = i == parts.Length - 1;
                bool isDirectory = !last || directory;
                relative = i == 0 ? parts[i] : relative + "/" + parts[i];
                full = Path.Combine(full, parts[i]);
                if (_paths.TryGetValue(relative, out var prior))
                {
                    if (prior.Spelling != relative || prior.Directory != isDirectory || (last && prior.Explicit))
                        throw Invalid("The update archive repeats or collides with a file path.");
                    if (last)
                        _paths[relative] = (relative, isDirectory, true);
                }
                else
                {
                    _paths.Add(relative, (relative, isDirectory, last));
                    if (isDirectory)
                        Directory.CreateDirectory(full);
                }
            }
            return full;
        }
    }
}

internal sealed class StagedUpdate(string scratchDirectory, string contentSeal) : IDisposable
{
    private bool _ownsScratch = true;

    internal string ContentSeal { get; } = contentSeal;
    internal string ScratchDirectory { get; } = scratchDirectory;
    internal string PayloadDirectory { get; } = Path.Combine(scratchDirectory, "GMPDT");

    internal void RelinquishOwnership() => _ownsScratch = false;

    public void Dispose()
    {
        if (!_ownsScratch)
            return;
        _ownsScratch = false;
        Cleanup(ScratchDirectory);
    }

    internal static void Cleanup(string scratchDirectory)
    {
        try { Directory.Delete(scratchDirectory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
