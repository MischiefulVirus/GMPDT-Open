// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class WebImageResponseAccountingTests
{
    private static readonly System.Uri ImageUri = new("https://images.example.net/drawing.png");

    [Theory]
    [InlineData(-4)]
    [InlineData(4)]
    public async Task Declared_length_must_match_the_raster_body(int adjustment)
    {
        byte[] png = CreatePng();
        long declared = png.Length + adjustment;
        using var body = new UnbufferedBody(png);
        using var client = new HttpClient(new ImageResponse(body, declared));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => WebImageImport.DownloadCoreAsync(
            client, ImageUri, TestContext.Current.CancellationToken));

        Assert.Contains("declared size", error.Message);
        Assert.Equal(System.Math.Min(png.LongLength, declared + 1), body.BytesRead);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_normal_raster_can_be_read_with_or_without_a_declared_length(bool useLength)
    {
        byte[] png = CreatePng();
        using var body = new UnbufferedBody(png);
        using var client = new HttpClient(new ImageResponse(body, useLength ? png.LongLength : null));

        using var bitmap = await WebImageImport.DownloadCoreAsync(client, ImageUri, TestContext.Current.CancellationToken);

        Assert.Equal((3, 2), (bitmap.Width, bitmap.Height));
        Assert.Equal(png.LongLength, body.BytesRead);
    }

    private static byte[] CreatePng()
    {
        using var bitmap = Px.Make(3, 2);
        using var bytes = new MemoryStream();
        bitmap.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
        return bytes.ToArray();
    }

    private sealed class ImageResponse(UnbufferedBody body, long? contentLength) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            response.Content.Headers.ContentLength = contentLength;
            return Task.FromResult(response);
        }
    }

    private sealed class UnbufferedBody(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override bool CanSeek => false;
        internal long BytesRead { get; private set; }

        public override ValueTask<int> ReadAsync(System.Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = base.Read(buffer.Span);
            BytesRead += read;
            return ValueTask.FromResult(read);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = base.Read(buffer, offset, count);
            BytesRead += read;
            return Task.FromResult(read);
        }
    }
}
