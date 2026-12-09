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
using Avalonia.Input.Platform;
using Avalonia.Threading;
using PaintClone;
using SD = System.Drawing;
using Xunit;

namespace Gmpdt.UiTests;

public class ImageClipboardTests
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
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View");
            Assert.NotNull(View);
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            int count = State(Window).GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    private sealed class FakeImageClipboard : IImageClipboard
    {
        public ClipboardImage Image;
        public TaskCompletionSource<ClipboardImage> Pending;
        public byte[] WrittenPng;

        public Task<ClipboardImage> ReadImageAsync() =>
            Pending != null ? Pending.Task : Task.FromResult(Image);

        public Task WritePngAsync(byte[] png)
        {
            WrittenPng = png;
            return Task.CompletedTask;
        }
    }

    private static DataTransfer RawData(string name, byte[] bytes)
    {
        var data = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateBytesPlatformFormat(name), bytes);
        data.Add(item);
        return data;
    }

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));

    private static JsonElement State(MainWindow window) => Execute(window, "get_state");

    private static ClipboardImage SolidImage(int width, int height, int argb)
    {
        var pixels = new int[width * height];
        Array.Fill(pixels, argb);
        return new ClipboardImage(width, height, pixels);
    }

    private static ClipboardImage DecodePng(byte[] png)
    {
        Assert.NotNull(png);
        using var stream = new MemoryStream(png);
        using var bitmap = new SD.Bitmap(stream);
        return new ClipboardImage(bitmap.Width, bitmap.Height, Px.Get(bitmap));
    }

    private static byte[] EncodePng(SD.Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        return stream.ToArray();
    }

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

    [AvaloniaFact]
    public void Paste_Smaller_External_Image_Centres_On_A_New_Layer_With_One_Commit()
    {
        using var s = new Session();
        var doc = s.View.Document;
        var fake = new FakeImageClipboard { Image = SolidImage(4, 2, unchecked((int)0xFF00FF00)) };
        s.Window.ClipboardOverride = fake;

        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal("Pasted", doc.Active.Name);
        var pasted = Px.Get(doc.Active.Bmp);
        Assert.Equal(doc.W * doc.H, pasted.Length);

        int x = (doc.W - 4) / 2;
        int y = (doc.H - 2) / 2;
        Assert.Equal(unchecked((int)0xFF00FF00), pasted[y * doc.W + x]);
        Assert.Equal(0, pasted[0]);

        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Single(doc.Layers);
    }

    [AvaloniaFact]
    public void Paste_Larger_External_Image_Is_Cropped_To_The_Canvas()
    {
        using var s = new Session();
        var doc = s.View.Document;
        var fake = new FakeImageClipboard
        {
            Image = SolidImage(doc.W + 200, doc.H + 100, unchecked((int)0xFF3366CC)),
        };
        s.Window.ClipboardOverride = fake;

        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        var pasted = Px.Get(doc.Active.Bmp);
        Assert.Equal(doc.W * doc.H, pasted.Length);
        Assert.Equal(unchecked((int)0xFF3366CC), pasted[0]);
        Assert.Equal(unchecked((int)0xFF3366CC), pasted[pasted.Length - 1]);
    }

    [AvaloniaFact]
    public void Copy_Publishes_Lossless_Full_Layer_Png()
    {
        using var s = new Session();
        var doc = s.View.Document;
        var pixels = Px.Get(doc.Active.Bmp);
        pixels[10] = unchecked((int)0xFF3366CC);
        Px.Set(doc.Active.Bmp, pixels);

        var fake = new FakeImageClipboard();
        s.Window.ClipboardOverride = fake;
        s.Window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);

        PumpUntil(() => fake.WrittenPng != null, "copy should publish a PNG");
        var decoded = DecodePng(fake.WrittenPng);
        Assert.Equal(doc.W, decoded.Width);
        Assert.Equal(doc.H, decoded.Height);
        Assert.Equal(unchecked((int)0xFF3366CC), decoded.Pixels[10]);
    }

    [AvaloniaFact]
    public void Copy_With_A_Selection_Publishes_Only_The_Selection_Bounds()
    {
        using var s = new Session();
        var doc = s.View.Document;
        var pixels = Px.Get(doc.Active.Bmp);
        var mask = new byte[doc.W * doc.H];
        for (int y = 20; y < 23; y++)
            for (int x = 10; x < 14; x++)
            {
                mask[y * doc.W + x] = 255;
                pixels[y * doc.W + x] = unchecked((int)0xFF2244AA);
            }
        doc.SetSelection(mask, SelMode.Replace);
        Px.Set(doc.Active.Bmp, pixels);

        var fake = new FakeImageClipboard();
        s.Window.ClipboardOverride = fake;
        s.Window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);

        PumpUntil(() => fake.WrittenPng != null, "copy should publish a PNG");
        var decoded = DecodePng(fake.WrittenPng);
        Assert.Equal(4, decoded.Width);
        Assert.Equal(3, decoded.Height);
        Assert.Equal(unchecked((int)0xFF2244AA), decoded.Pixels[0]);
        Assert.True(doc.HasSel, "copy must not clear the selection");
    }

    [AvaloniaFact]
    public void Cut_Erases_Only_The_Selection_And_Keeps_It()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int historyBefore = doc.Hist.Count;

        var pixels = Px.Get(doc.Active.Bmp);
        var mask = new byte[doc.W * doc.H];
        for (int y = 5; y < 8; y++)
            for (int x = 5; x < 8; x++)
                mask[y * doc.W + x] = 255;
        doc.SetSelection(mask, SelMode.Replace);
        Px.Set(doc.Active.Bmp, pixels);
        int outside = pixels[0];

        var fake = new FakeImageClipboard();
        s.Window.ClipboardOverride = fake;
        s.Window.KeyPressQwerty(PhysicalKey.X, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        var after = Px.Get(doc.Active.Bmp);
        Assert.Equal(0, after[5 * doc.W + 5] & unchecked((int)0xFF000000));
        Assert.Equal(outside, after[0]);
        Assert.True(doc.HasSel, "cut must preserve the selection");
        Assert.Equal("Cut", doc.Hist[doc.HI].Name);
        Assert.Equal(historyBefore + 1, doc.Hist.Count);

        PumpUntil(() => fake.WrittenPng != null, "cut should publish a PNG");
        var decoded = DecodePng(fake.WrittenPng);
        Assert.Equal(3, decoded.Width);
        Assert.Equal(3, decoded.Height);
    }

    [Fact]
    public async Task Generic_Clipboard_Reads_Png_Bytes()
    {
        byte[] png;
        using (var bitmap = Px.Make(8, 6))
        {
            Px.Set(bitmap, Enumerable.Repeat(unchecked((int)0xFF6699CC), 8 * 6).ToArray());
            png = EncodePng(bitmap);
        }

        var data = RawData("image/png", png);
        var image = await AvaloniaImageClipboard.ReadTransferAsync(data);
        Assert.NotNull(image);
        Assert.Equal(8, image.Width);
        Assert.Equal(6, image.Height);
        Assert.Equal(unchecked((int)0xFF6699CC), image.Pixels[0]);
    }

    [Fact]
    public async Task Generic_Clipboard_Reads_Local_File_Uri_And_Rejects_Network_Urls()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-clip-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(7, 5))
            {
                Px.Set(bitmap, Enumerable.Repeat(unchecked((int)0xFF112233), 7 * 5).ToArray());
                bitmap.Save(path);
            }

            var data = RawData("text/uri-list", Encoding.UTF8.GetBytes("file://" + path + "\r\n"));
            var image = await AvaloniaImageClipboard.ReadTransferAsync(data);
            Assert.NotNull(image);
            Assert.Equal(7, image.Width);
            Assert.Equal(5, image.Height);
            Assert.Equal(unchecked((int)0xFF112233), image.Pixels[0]);

            var remote = RawData("text/uri-list", Encoding.UTF8.GetBytes("https://example.com/a.png\r\n"));
            Assert.Null(await AvaloniaImageClipboard.ReadTransferAsync(remote));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void Paste_Rejects_A_Result_For_A_Document_That_Is_No_Longer_Active()
    {
        using var s = new Session();
        var window = s.Window;
        var original = s.View.Document;

        var pending = new TaskCompletionSource<ClipboardImage>();
        window.ClipboardOverride = new FakeImageClipboard { Pending = pending };

        window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Execute(window, "new_image", new { width = 32, height = 32 });
        Dispatcher.UIThread.RunJobs();
        Assert.NotSame(original, s.View.Document);

        pending.SetResult(SolidImage(4, 4, unchecked((int)0xFF123456)));
        PumpFor(250);

        Assert.Single(original.Layers);
        Assert.DoesNotContain(original.Layers, layer => layer.Name == "Pasted");
        Assert.Single(s.View.Document.Layers);
    }
}
