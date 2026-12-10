// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

/// <summary>
/// Routed, headless coverage for the explicit Linux-port web-image drop lane. The downloader is
/// always replaced by an offline fake, so no test opens a socket, and the local-file lane is
/// exercised alongside the browser text offers to pin the precedence rules.
/// </summary>
public class WebImageDropUiTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }
        public DocumentView View { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View");
            Assert.NotNull(View);
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible)
            {
                for (int i = TabCount(Window) - 1; i >= 0; i--)
                    Execute(Window, "close_tab", new { index = i, discard = true });
                Window.Close();
            }
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));

    private static JsonElement State(MainWindow window) => Execute(window, "get_state");

    private static int TabCount(MainWindow window) => State(window).GetProperty("tabs").GetArrayLength();

    private static void PumpUntil(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Assert.True(condition(), message);
    }

    private static void PumpFor(int milliseconds)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static Point CanvasCenter(MainWindow window, DocumentView canvas) =>
        canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;

    private static DataTransfer TransferWithString(string format, string value)
    {
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateStringPlatformFormat(format), value);
        transfer.Add(item);
        return transfer;
    }

    private static DataTransfer TransferWithBytes(string format, byte[] bytes)
    {
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateBytesPlatformFormat(format), bytes);
        transfer.Add(item);
        return transfer;
    }

    private static DataTransfer TransferWithBclText(string value)
    {
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.Text, value);
        transfer.Add(item);
        return transfer;
    }

    private static DataTransfer TransferWithBitmapAndText(Avalonia.Media.Imaging.Bitmap bitmap, string url)
    {
        var transfer = new DataTransfer();
        var bitmapItem = new DataTransferItem();
        bitmapItem.SetBitmap(bitmap);
        transfer.Add(bitmapItem);
        var textItem = new DataTransferItem();
        textItem.Set(DataFormat.CreateStringPlatformFormat("text/plain"), url);
        transfer.Add(textItem);
        return transfer;
    }

    private static void Drop(MainWindow window, DocumentView canvas, DataTransfer transfer)
    {
        var point = CanvasCenter(window, canvas);
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
    }

    private static Func<Uri, CancellationToken, Task<SD.Bitmap>> FakeDownload(int width, int height, Action<Uri> seen = null) =>
        (uri, _) =>
        {
            seen?.Invoke(uri);
            return Task.FromResult(Px.Make(width, height));
        };

    [AvaloniaFact]
    public void Hover_Does_Not_Start_A_Download()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        int downloads = 0;
        window.WebImageDownloadOverride = (uri, _) =>
        {
            downloads++;
            return Task.FromResult(Px.Make(10, 8));
        };

        var transfer = TransferWithString("text/plain", "https://example.com/images/cat.png");
        var point = CanvasCenter(window, session.View);
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.DragOver, transfer, DragDropEffects.Copy);
        PumpFor(120);

        Assert.Equal(0, downloads);
        Assert.Equal(1, TabCount(window));
    }

    [AvaloniaFact]
    public void Plain_Text_Url_Opens_A_New_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        Uri seen = null;
        window.WebImageDownloadOverride = FakeDownload(10, 8, uri => seen = uri);

        Drop(window, session.View, TransferWithString("text/plain", "https://example.com/images/cat.png"));

        PumpUntil(() => TabCount(window) == 2, "the text/plain web image did not open a tab");
        Assert.True(session.View.Document.Dirty);
        Assert.Null(session.View.Document.FilePath);
        Assert.Equal("https://example.com/images/cat.png", seen?.AbsoluteUri);
        var tabs = State(window).GetProperty("tabs");
        Assert.Equal(10, tabs[1].GetProperty("width").GetInt32());
        Assert.Equal(8, tabs[1].GetProperty("height").GetInt32());
    }

    [AvaloniaFact]
    public void Uri_List_Url_Opens_A_New_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        Uri seen = null;
        window.WebImageDownloadOverride = FakeDownload(12, 9, uri => seen = uri);

        Drop(window, session.View, TransferWithString("text/uri-list", "https://example.com/images/cat.png\r\n"));

        PumpUntil(() => TabCount(window) == 2, "the text/uri-list web image did not open a tab");
        Assert.Equal("https://example.com/images/cat.png", seen?.AbsoluteUri);
    }

    [AvaloniaFact]
    public void Uri_List_Url_As_Utf8_Bytes_Opens_A_New_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        Uri seen = null;
        window.WebImageDownloadOverride = FakeDownload(12, 9, uri => seen = uri);

        byte[] bytes = Encoding.UTF8.GetBytes("https://example.com/images/cat.png\r\n");
        Drop(window, session.View, TransferWithBytes("text/uri-list", bytes));

        PumpUntil(() => TabCount(window) == 2, "the byte-shaped uri-list web image did not open a tab");
        Assert.Equal("https://example.com/images/cat.png", seen?.AbsoluteUri);
    }

    [AvaloniaFact]
    public void Mozilla_Url_First_Line_Opens_A_New_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        Uri seen = null;
        window.WebImageDownloadOverride = FakeDownload(12, 9, uri => seen = uri);

        byte[] bytes = Encoding.UTF8.GetBytes("https://example.com/images/cat.png\nCat picture");
        Drop(window, session.View, TransferWithBytes("text/x-moz-url", bytes));

        PumpUntil(() => TabCount(window) == 2, "the Mozilla URL web image did not open a tab");
        Assert.Equal("https://example.com/images/cat.png", seen?.AbsoluteUri);
    }

    [AvaloniaFact]
    public void Bcl_Text_Item_Url_Opens_A_New_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        Uri seen = null;
        window.WebImageDownloadOverride = FakeDownload(12, 9, uri => seen = uri);

        Drop(window, session.View, TransferWithBclText("https://example.com/images/cat.png"));

        PumpUntil(() => TabCount(window) == 2, "the BCL text web image did not open a tab");
        Assert.Equal("https://example.com/images/cat.png", seen?.AbsoluteUri);
    }

    [AvaloniaFact]
    public void Wikia_Revision_Url_Is_Accepted_At_A_Path_Segment_Boundary()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        Uri seen = null;
        window.WebImageDownloadOverride = FakeDownload(12, 9, uri => seen = uri);

        const string wikia =
            "https://static.wikia.nocookie.net/example/images/a/ab/cat.png/revision/latest?cb=1";
        Drop(window, session.View, TransferWithString("text/plain", wikia));

        PumpUntil(() => TabCount(window) == 2, "the Wikia-style web image did not open a tab");
        Assert.Equal(wikia, seen?.AbsoluteUri);
    }

    [AvaloniaFact]
    public void Chooser_Is_Consulted_Before_The_Download()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        int chooserCalls = 0;
        int downloadCalls = 0;
        bool chooserRanFirst = false;
        window.DropDestinationOverride = _ =>
        {
            chooserCalls++;
            return Task.FromResult(MainWindow.FileDropNewLayer);
        };
        window.WebImageDownloadOverride = (uri, _) =>
        {
            downloadCalls++;
            chooserRanFirst = chooserCalls == 1 && downloadCalls == 1;
            return Task.FromResult(Px.Make(10, 8));
        };

        Drop(window, session.View, TransferWithString("text/plain", "https://example.com/images/cat.png"));

        PumpUntil(() => window.HasPlacement, "accepting the destination should stage a placement");
        Assert.True(chooserRanFirst, "the destination chooser must run before any network access");
        Assert.Equal(1, chooserCalls);
        Assert.Equal(1, downloadCalls);

        // Cancel the pending draft so teardown does not commit it.
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.HasPlacement);
    }

    [AvaloniaFact]
    public void Canceling_The_Chooser_Skips_The_Download()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        int downloads = 0;
        window.DropDestinationOverride = _ => Task.FromResult<string>(null);
        window.WebImageDownloadOverride = (uri, _) =>
        {
            downloads++;
            return Task.FromResult(Px.Make(10, 8));
        };

        int before = TabCount(window);
        Drop(window, session.View, TransferWithString("text/plain", "https://example.com/images/cat.png"));
        PumpFor(250);

        Assert.Equal(0, downloads);
        Assert.Equal(before, TabCount(window));
        Assert.False(window.HasPlacement);
    }

    [AvaloniaFact]
    public void Unsupported_Web_Urls_Are_Rejected_Without_Downloading()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        int downloads = 0;
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        window.WebImageDownloadOverride = (uri, _) =>
        {
            downloads++;
            return Task.FromResult(Px.Make(10, 8));
        };

        int before = TabCount(window);
        foreach (string url in new[]
        {
            "https://example.com/page.html",
            "https://example.com/notes.txt",
            "ftp://example.com/images/cat.png",
            "file:///tmp/cat.png",
            "not a url at all",
        })
        {
            Drop(window, session.View, TransferWithString("text/plain", url));
            PumpFor(120);
        }

        Assert.Equal(0, downloads);
        Assert.Equal(before, TabCount(window));
    }

    [AvaloniaFact]
    public async Task Local_File_Takes_Precedence_Over_A_Web_Offer()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        int downloads = 0;
        window.WebImageDownloadOverride = (uri, _) =>
        {
            downloads++;
            return Task.FromResult(Px.Make(10, 8));
        };

        string image = Path.Combine(Path.GetTempPath(), "gmpdt web precedence " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(14, 11)) DocumentIo.Export(bitmap, image);
            using var file = await window.StorageProvider.TryGetFileFromPathAsync(image);
            Assert.NotNull(file);

            var transfer = new DataTransfer();
            var fileItem = new DataTransferItem();
            fileItem.SetFile(file);
            transfer.Add(fileItem);
            var textItem = new DataTransferItem();
            textItem.Set(DataFormat.CreateStringPlatformFormat("text/plain"), "https://example.com/images/cat.png");
            transfer.Add(textItem);

            Drop(window, session.View, transfer);

            PumpUntil(() => TabCount(window) == 2, "the local file should win over the web offer");
            Assert.Equal(0, downloads);
            var tabs = State(window).GetProperty("tabs");
            Assert.Equal(image, tabs[1].GetProperty("path").GetString());
        }
        finally { File.Delete(image); }
    }

    [AvaloniaFact]
    public void Real_Pixels_Take_Precedence_Over_A_Web_Offer()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        int downloads = 0;
        window.WebImageDownloadOverride = (uri, _) =>
        {
            downloads++;
            return Task.FromResult(Px.Make(10, 8));
        };

        using var pixels = Px.Make(8, 6);
        using var encoded = new MemoryStream();
        pixels.Save(encoded, System.Drawing.Imaging.ImageFormat.Png);
        encoded.Position = 0;
        using var image = new Avalonia.Media.Imaging.Bitmap(encoded);

        Drop(window, session.View, TransferWithBitmapAndText(image, "https://example.com/images/cat.png"));

        PumpUntil(() => TabCount(window) == 2, "the real pixels should win over the web offer");
        Assert.Equal(0, downloads);
        var tabs = State(window).GetProperty("tabs");
        Assert.Equal(8, tabs[1].GetProperty("width").GetInt32());
        Assert.Equal(6, tabs[1].GetProperty("height").GetInt32());
    }

    [AvaloniaFact]
    public async Task Download_Completing_After_A_Tab_Switch_Is_Discarded()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();

        // Two tabs so the download can outlive the target by switching away from it.
        Execute(window, "new_image", new { width = 40, height = 30, name = "Other" });
        Execute(window, "select_tab", new { index = 0 });
        Assert.Equal(2, TabCount(window));

        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewLayer);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<SD.Bitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.WebImageDownloadOverride = (uri, _) =>
        {
            started.TrySetResult(true);
            return gate.Task;
        };

        Drop(window, session.View, TransferWithString("text/plain", "https://example.com/images/cat.png"));
        PumpUntil(() => started.Task.IsCompleted, "the fake downloader never started");

        // Switch to the other tab while the download is still pending.
        Execute(window, "select_tab", new { index = 1 });
        gate.TrySetResult(Px.Make(10, 8));
        PumpFor(250);

        Assert.False(window.HasPlacement, "a stale download must not stage onto the wrong document");
        Assert.Equal(2, TabCount(window));
        var state = State(window);
        Assert.False(state.GetProperty("tabs")[0].GetProperty("dirty").GetBoolean());
        Assert.True(state.GetProperty("tabs")[1].GetProperty("active").GetBoolean());
    }
}
