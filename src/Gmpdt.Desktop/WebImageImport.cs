// SPDX-License-Identifier: GPL-3.0-or-later
using System;
#if MAGICK_CODECS
using System.Globalization;
using ImageMagick;
#endif
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;
using SD = System.Drawing;

namespace PaintClone
{
    /// <summary>Imports an explicitly dropped public raster image, never a page or an authenticated session.</summary>
    internal static class WebImageImport
    {
        internal const int MaxDownloadBytes = 32 * 1024 * 1024;
        private const long MaxPixels = 40_000_000;
        private static readonly HttpClient Client = new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectCallback = ConnectToPublicHostAsync,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        });

        internal static bool TryGetFileName(Uri uri, out string fileName)
        {
            fileName = null;
            if (!IsWebUri(uri)) return false;
            // CDNs often put transforms after the actual file name. Ignore query and fragment.
            foreach (string encoded in uri.AbsolutePath.Split('/').Reverse())
            {
                string segment = Uri.UnescapeDataString(encoded);
                if (segment.Length is 0 or > 255 || segment.Any(c => char.IsControl(c) || c is '/' or '\\' or ':' or '\0'))
                    continue;
                if (!ImageCodecs.CanOpen(segment)) continue;
                fileName = segment;
                return true;
            }
            return false;
        }

        private static bool IsWebUri(Uri uri)
        {
            if (uri is not { IsAbsoluteUri: true, IsDefaultPort: true } ||
                uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 ||
                uri.IsLoopback || uri.Host.Length == 0) return false;
            string host = uri.DnsSafeHost.Trim('[', ']', '.');
            if (IPAddress.TryParse(host, out var address)) return IsPublicAddress(address);
            return host.Contains('.') &&
                !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) &&
                !host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) &&
                !host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsPublicAddress(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            byte[] b = address.GetAddressBytes();
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                return b[0] != 0 && b[0] != 10 && b[0] != 127 && b[0] < 224 &&
                    !(b[0] == 100 && b[1] is >= 64 and <= 127) &&
                    !(b[0] == 169 && b[1] == 254) &&
                    !(b[0] == 172 && b[1] is >= 16 and <= 31) &&
                    !(b[0] == 192 && (b[1] == 168 || b[1] == 0 && b[2] is 0 or 2 ||
                        b[1] == 88 && b[2] == 99)) &&
                    !(b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100)) &&
                    !(b[0] == 203 && b[1] == 0 && b[2] == 113);
            }
            if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId != 0) return false;
            return (b[0] & 0xe0) == 0x20 && // global unicast only
                !(b[0] == 0x20 && (b[1] == 2 || b[1] == 1 &&
                    (b[2] < 2 || b[2] == 0x0d && b[3] == 0xb8))) &&
                !(b[0] == 0x3f && b[1] == 0xff);
        }

        private static async ValueTask<Stream> ConnectToPublicHostAsync(
            SocketsHttpConnectionContext context, CancellationToken cancellationToken)
        {
            var endpoint = context.DnsEndPoint;
            var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, cancellationToken);
            if (addresses.Length == 0 || addresses.Any(address => !IsPublicAddress(address)))
                throw new HttpRequestException("The host did not resolve exclusively to public addresses.");

            // Connect to one of the addresses just validated, rather than resolving again.
            foreach (var address in addresses)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, endpoint.Port), cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException) { socket.Dispose(); }
                catch { socket.Dispose(); throw; }
            }
            throw new HttpRequestException("The image server could not be reached.");
        }

        internal static Task<SD.Bitmap> DownloadAsync(Uri uri, CancellationToken cancellationToken = default) =>
            DownloadCoreAsync(Client, uri, cancellationToken);

        internal static async Task<SD.Bitmap> DownloadCoreAsync(
            HttpClient client, Uri uri, CancellationToken cancellationToken)
        {
            if (!TryGetFileName(uri, out var name))
                throw new InvalidDataException("The link does not identify a supported public image.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var token = timeout.Token;

            for (int redirects = 0; redirects <= 4; redirects++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Accept.ParseAdd("image/*, application/octet-stream;q=0.5");
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                {
                    if (response.Headers.Location == null || !Uri.TryCreate(uri, response.Headers.Location, out var target) ||
                        !IsWebUri(target) || uri.Scheme == "https" && target.Scheme != "https")
                        throw new InvalidDataException("The image redirected to a disallowed location.");
                    uri = target;
                    continue;
                }

                response.EnsureSuccessStatusCode();
                var mime = response.Content.Headers.ContentType?.MediaType;
                if (mime != null && (mime.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase) ||
                    !mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                        !mime.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("The link returned a page or unsupported image data.");
                long? contentLength = response.Content.Headers.ContentLength;
                if (contentLength > MaxDownloadBytes)
                    throw new InvalidDataException("The image file is too large.");
                if (contentLength is <= 0)
                    throw new InvalidDataException("The image response is empty.");

                long limit = contentLength ?? MaxDownloadBytes;
                using var body = await response.Content.ReadAsStreamAsync(token);
                using var bytes = new MemoryStream();
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    long remaining = limit - bytes.Length;
                    // A single sentinel byte distinguishes exact length from excess data.
                    int capacity = (int)Math.Min(buffer.Length, remaining + 1);
                    int read = await body.ReadAsync(buffer.AsMemory(0, capacity), token);
                    if (read == 0) break;
                    if (read > remaining)
                        throw new InvalidDataException(contentLength.HasValue
                            ? "The image response does not match its declared size."
                            : "The image file is too large.");
                    bytes.Write(buffer, 0, read);
                }
                if (contentLength.HasValue && bytes.Length != contentLength.Value)
                    throw new InvalidDataException("The image response does not match its declared size.");
                if (bytes.Length == 0)
                    throw new InvalidDataException("The image response is empty.");

                token.ThrowIfCancellationRequested();
                var bitmap = await Task.Run(() => Decode(bytes.ToArray(), Path.GetExtension(name)), token);
                // Native decoding may already be running when the timeout or caller
                // cancellation fires. Do not return a late bitmap to the editor.
                try
                {
                    token.ThrowIfCancellationRequested();
                    return bitmap;
                }
                catch (OperationCanceledException)
                {
                    bitmap.Dispose();
                    throw;
                }
            }

            throw new InvalidDataException("The image server redirected too many times.");
        }

        internal sealed class PrecisionPsdRequiresLocalFileException : NotSupportedException
        {
            internal PrecisionPsdRequiresLocalFileException()
                : base("Download this 16-bit PSD, then use File → Open to open the local file in a precision tab.") { }
        }

        private static SD.Bitmap Decode(byte[] bytes, string extension)
        {
            // Read dimensions without allocating full pixels. Never let ImageMagick sniff
            // arbitrary downloaded bytes as document, script, or URL formats.
            using var stream = new MemoryStream(bytes, writable: false);
            // This path only supports bitmap placement. Inspect the body (not its
            // extension) and fail closed rather than decode a precision PSD to 8 bit.
            if (HighDepthPng.LooksLikeSixteenBitPsd(stream))
                throw new PrecisionPsdRequiresLocalFileException();
            stream.Position = 0;
            using var codec = SKCodec.Create(stream);
            if (codec != null)
            {
                ValidateSize(codec.Info.Width, codec.Info.Height);
                using var data = new MemoryStream(bytes, writable: false);
                return new SD.Bitmap(data);
            }

#if MAGICK_CODECS
            string format = extension.ToLower(CultureInfo.InvariantCulture) switch
            {
                ".dib" => "Dib", ".avif" => "Avif", ".heic" or ".heif" => "Heic",
                ".jxl" => "Jxl", ".jp2" => "Jp2", ".j2k" => "J2k", ".qoi" => "Qoi",
                ".dds" => "Dds", ".tga" => "Tga", ".psd" => "Psd", ".psb" => "Psb",
                ".exr" => "Exr", ".hdr" => "Hdr", ".pbm" => "Pbm", ".pgm" => "Pgm",
                ".ppm" => "Ppm", ".pam" => "Pam", ".pnm" => "Pnm", ".pcx" => "Pcx",
                ".xbm" => "Xbm", ".xpm" => "Xpm", ".cur" => "Cur", ".ico" => "Ico",
                ".tif" or ".tiff" => "Tiff", _ => null,
            };
            if (!Enum.TryParse<MagickFormat>(format, true, out var rasterFormat))
                throw new InvalidDataException("The downloaded data is not a supported raster image.");

            var settings = new MagickReadSettings { Format = rasterFormat, FrameCount = 1 };
            using var source = new MemoryStream(bytes, writable: false);
            var info = new MagickImageInfo(source, settings);
            ValidateSize(info.Width, info.Height);
            source.Position = 0;
            using var image = new MagickImage(source, settings);
            image.AutoOrient();
            image.ColorSpace = ColorSpace.sRGB;
            using var normalized = new MemoryStream(image.ToByteArray(MagickFormat.Png32), writable: false);
            return new SD.Bitmap(normalized);
#else
            throw new InvalidDataException("The downloaded data is not a supported raster image.");
#endif
        }

        private static void ValidateSize(long width, long height)
        {
            if (width <= 0 || height <= 0 || width > 20000 || height > 20000 || width * height > MaxPixels)
                throw new InvalidDataException("The image dimensions exceed the web import limit.");
        }
    }
}
