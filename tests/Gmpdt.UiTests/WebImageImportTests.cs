// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class WebImageImportTests
{
    [Theory]
    [InlineData("https://example.net/photos/flower.JPG?download=1", "flower.JPG")]
    [InlineData("https://static.wikia.nocookie.net/piapro-studio/images/e/e4/MIKU_SP.png/revision/latest/scale-to-width-down/1200?cb=20250831090636", "MIKU_SP.png")]
    [InlineData("https://images.example.org/paint%20test.webp#preview", "paint test.webp")]
    public void Recognizes_A_Local_Codec_Name_Inside_A_Public_Url_Path(string url, string expected)
    {
        Assert.True(WebImageImport.TryGetFileName(new Uri(url), out var name));
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData("file:///home/photo.png")]
    [InlineData("https://localhost/photo.png")]
    [InlineData("https://server.local/photo.png")]
    [InlineData("http://192.168.10.2/photo.jpg")]
    [InlineData("http://169.254.169.254/photo.png")]
    [InlineData("https://[::ffff:127.0.0.1]/photo.png")]
    [InlineData("https://example.net:9999/photo.png")]
    [InlineData("https://user:pass@example.net/photo.png")]
    [InlineData("https://example.net/view?image=test.png")]
    [InlineData("https://example.net/something.svg")]
    public void Links_Outside_The_Web_Raster_Import_Contract_Are_Rejected(string url)
    {
        Assert.False(WebImageImport.TryGetFileName(new Uri(url), out _));
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("100.64.10.20", false)]
    [InlineData("10.0.2.2", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("2002:c0a8:0101::", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    public void Checks_Addresses_Before_Connecting(string address, bool accepted) =>
        Assert.Equal(accepted, WebImageImport.IsPublicAddress(IPAddress.Parse(address)));

    [Fact]
    public async Task Reads_Real_Raster_Pixels_After_A_Public_Redirect()
    {
        byte[] png;
        using (var bmp = Px.Make(9, 6))
        using (var bytes = new MemoryStream())
        {
            bmp.SetPixel(3, 2, System.Drawing.Color.FromArgb(unchecked((int)0xff2080b0)));
            bmp.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
            png = bytes.ToArray();
        }
        var handler = new Observer((request, calls) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Referrer);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            if (calls == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://cdn.example.net/render/1234");
                return redirect;
            }
            Assert.Equal("cdn.example.net", request.RequestUri!.Host);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return response;
        });
        using var client = new HttpClient(handler);
        using var result = await WebImageImport.DownloadCoreAsync(client, new Uri("https://example.net/photo.png"), TestContext.Current.CancellationToken);
        Assert.Equal((9, 6), (result.Width, result.Height));
        Assert.Equal(unchecked((int)0xff2080b0), result.GetPixel(3, 2).ToArgb());
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Decodes_WebP_When_A_Cdn_Preserves_The_Original_Png_Name()
    {
        using var pixels = new SkiaSharp.SKBitmap(11, 8);
        pixels.Erase(SkiaSharp.SKColors.Purple);
        using var image = SkiaSharp.SKImage.FromBitmap(pixels);
        using var webp = image.Encode(SkiaSharp.SKEncodedImageFormat.Webp, 100);
        using var client = new HttpClient(new Observer((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(webp.ToArray()) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/webp");
            return response;
        }));
        using var result = await WebImageImport.DownloadCoreAsync(client,
            new Uri("https://cdn.example.net/portrait.png/revision/latest/1200"),
            TestContext.Current.CancellationToken);
        Assert.Equal((11, 8), (result.Width, result.Height));
    }

    [Theory]
    [InlineData("http://127.0.0.1/photo.png")]
    [InlineData("http://cdn.example.net/photo.png")]
    public async Task Does_Not_Follow_Private_Or_Downgraded_Redirects(string target)
    {
        var handler = new Observer((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri(target);
            return response;
        });
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            WebImageImport.DownloadCoreAsync(client, new Uri("https://example.net/photo.png"), TestContext.Current.CancellationToken));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("text/html", false)]
    [InlineData("image/svg+xml", false)]
    [InlineData("image/png", false)]
    [InlineData("image/png", true)]
    public async Task Rejects_Non_Raster_Bodies_And_Oversized_Responses(string mime, bool oversized)
    {
        using var client = new HttpClient(new Observer((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html>This is not image data.</html>"),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue(mime);
            if (oversized) response.Content.Headers.ContentLength = WebImageImport.MaxDownloadBytes + 1L;
            return response;
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            WebImageImport.DownloadCoreAsync(client, new Uri("https://example.net/photo.png"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Precision_Psd_Remains_Fail_Closed_Even_With_A_Png_Url_And_Mime_Type()
    {
        byte[] header = new byte[26];
        "8BPS"u8.CopyTo(header);
        header[5] = 1; // PSD v1
        header[13] = 3;
        header[17] = header[21] = 1; // height, width
        header[23] = 16;
        header[25] = 3; // RGB
        var responseHandler = new Observer((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(header) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return response;
        });
        using var client = new HttpClient(responseHandler);
        var error = await Assert.ThrowsAsync<WebImageImport.PrecisionPsdRequiresLocalFileException>(() =>
            WebImageImport.DownloadCoreAsync(client, new Uri("https://example.net/mislabeled.png"), TestContext.Current.CancellationToken));
        Assert.Contains("Download this 16-bit PSD", error.Message);
        Assert.Contains("precision tab", error.Message);
        Assert.Equal(1, responseHandler.Calls);
    }

    private sealed class Observer(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request, ++Calls));
    }
}
