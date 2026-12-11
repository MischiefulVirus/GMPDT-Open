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
using Avalonia.VisualTree;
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

    private sealed class FailingImageClipboard : IImageClipboard
    {
        public Task<ClipboardImage> ReadImageAsync() => Task.FromResult<ClipboardImage>(null);

        public Task WritePngAsync(byte[] png) => Task.FromException(new InvalidOperationException("no clipboard"));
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

    private static Point ToWindow(DocumentView view, Window window, float ix, float iy)
    {
        var rect = view.ImageRect;
        Assert.True(rect.Width > 0, "image rect should be laid out");
        var local = new Point(rect.X + ix * view.Zoom, rect.Y + iy * view.Zoom);
        var point = view.TranslatePoint(local, window);
        Assert.NotNull(point);
        return point.Value;
    }

    private static void ClickButton(Window window, string label) =>
        ClickControl(window, window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label)));

    private static void ClickControl(Window window, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(point);
        window.MouseDown(point.Value, MouseButton.Left);
        window.MouseUp(point.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Paste_Begins_A_Floating_Placement_Without_Touching_The_Document()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int historyBefore = doc.Hist.Count;
        var before = Px.Get(doc.Active.Bmp);
        s.Window.ClipboardOverride = new FakeImageClipboard { Image = SolidImage(4, 2, unchecked((int)0xFF00FF00)) };

        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        PumpUntil(() => s.Window.HasPlacement, "paste should start a placement");

        Assert.Single(doc.Layers);
        Assert.Equal(historyBefore, doc.Hist.Count);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
        var bounds = s.Window.PlacementBounds;
        Assert.Equal(4f, bounds.Width);
        Assert.Equal(2f, bounds.Height);

        s.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        PumpUntil(() => !s.Window.HasPlacement, "finish should end the placement");

        Assert.Equal("Place Pasted image", doc.Hist[doc.HI].Name);
        Assert.Equal(historyBefore + 1, doc.Hist.Count);
        var after = Px.Get(doc.Active.Bmp);
        Assert.Contains(after, pixel => pixel == unchecked((int)0xFF00FF00));
    }

    [AvaloniaFact]
    public void Paste_Cancel_Restores_The_Document_Without_History()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int historyBefore = doc.Hist.Count;
        var before = Px.Get(doc.Active.Bmp);
        s.Window.ClipboardOverride = new FakeImageClipboard { Image = SolidImage(4, 2, unchecked((int)0xFFFF0000)) };

        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        PumpUntil(() => s.Window.HasPlacement, "paste should start a placement");
        s.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        PumpFor(120);

        Assert.False(s.Window.HasPlacement);
        Assert.Single(doc.Layers);
        Assert.Equal(historyBefore, doc.Hist.Count);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
    }

    [AvaloniaFact]
    public void Paste_New_Layer_Commits_On_A_New_Layer()
    {
        using var s = new Session();
        var doc = s.View.Document;
        s.Window.ClipboardOverride = new FakeImageClipboard { Image = SolidImage(3, 3, unchecked((int)0xFF3366CC)) };

        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
        PumpUntil(() => s.Window.HasPlacement, "new-layer paste should start a placement");
        Assert.Single(doc.Layers);

        s.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        PumpUntil(() => !s.Window.HasPlacement, "finish should end the placement");

        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal("Pasted image", doc.Active.Name);
        Assert.Equal("Place Pasted image", doc.Hist[doc.HI].Name);
    }

    [AvaloniaFact]
    public void Paste_As_New_Image_Opens_A_Tab_Immediately()
    {
        using var s = new Session();
        var window = s.Window;
        int tabsBefore = State(window).GetProperty("tabs").GetArrayLength();
        window.ClipboardOverride = new FakeImageClipboard { Image = SolidImage(6, 5, unchecked((int)0xFF224466)) };

        window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Alt);
        PumpUntil(() => State(window).GetProperty("tabs").GetArrayLength() == tabsBefore + 1,
            "paste as new image should open a tab");

        var pasted = s.View.Document;
        Assert.False(window.HasPlacement);
        Assert.Equal((6, 5), (pasted.W, pasted.H));
        Assert.True(pasted.Dirty);
        Assert.Null(pasted.FilePath);
        Assert.Single(pasted.Hist);
        Assert.Throws<InvalidOperationException>(() => Execute(window, "close_tab", new { index = tabsBefore }));

        window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        var prompt = Assert.Single(window.OwnedWindows, dialog => dialog.Title == "Unsaved changes");
        using (prompt.CaptureRenderedFrame()) ClickButton(prompt, "Cancel");
        Assert.Same(pasted, s.View.Document);

        var directory = Directory.CreateTempSubdirectory("gmpdt-first-paste-save-");
        try
        {
            string path = Path.Combine(directory.FullName, "pasted.ora");
            Execute(window, "save_as", new { path });
            Assert.False(pasted.Dirty);
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(unchecked((int)0xFF224466), reopened.Active.Bmp.GetPixel(0, 0).ToArgb());
            window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(tabsBefore, State(window).GetProperty("tabs").GetArrayLength());
            Assert.Empty(window.OwnedWindows);
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public void Placement_Arrow_Nudges_One_Pixel_And_Control_Ten()
    {
        using var s = new Session();
        s.Window.ClipboardOverride = new FakeImageClipboard { Image = SolidImage(4, 4, unchecked((int)0xFF00AA00)) };
        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        PumpUntil(() => s.Window.HasPlacement, "paste should start a placement");

        var start = s.Window.PlacementBounds;
        s.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Assert.Equal(start.X + 1, s.Window.PlacementBounds.X);

        s.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Control);
        Assert.Equal(start.X + 11, s.Window.PlacementBounds.X);

        s.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public void Placement_Drag_Resizes_From_A_Corner()
    {
        using var s = new Session();
        var view = s.View;
        s.Window.ClipboardOverride = new FakeImageClipboard { Image = SolidImage(40, 40, unchecked((int)0xFF00AA00)) };
        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        PumpUntil(() => s.Window.HasPlacement, "paste should start a placement");

        var bounds = s.Window.PlacementBounds;
        var corner = ToWindow(view, s.Window, bounds.Right, bounds.Bottom);
        var target = ToWindow(view, s.Window, bounds.Right + 20, bounds.Bottom + 20);
        s.Window.MouseDown(corner, MouseButton.Left);
        s.Window.MouseMove(target, RawInputModifiers.LeftMouseButton);
        s.Window.MouseUp(target, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.True(s.Window.PlacementBounds.Width > bounds.Width + 10, "corner drag should widen the placement");
        Assert.True(s.Window.PlacementBounds.Height > bounds.Height + 10, "corner drag should heighten the placement");

        s.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public void Oversized_Paste_Keep_Size_Places_The_Full_Image()
    {
        using var s = new Session();
        var doc = s.View.Document;
        s.Window.ClipboardOverride = new FakeImageClipboard
        {
            Image = SolidImage(doc.W + 120, doc.H + 60, unchecked((int)0xFF556677)),
        };

        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        PumpUntil(() => s.Window.OwnedWindows.Any(w => w.Title == "Image is larger than the canvas"),
            "oversized paste should prompt");
        var dialog = s.Window.OwnedWindows.First(w => w.Title == "Image is larger than the canvas");
        ClickButton(dialog, "Keep size");
        PumpUntil(() => s.Window.HasPlacement, "keep size should start a placement");

        var bounds = s.Window.PlacementBounds;
        Assert.Equal(doc.W + 120, bounds.Width);
        Assert.Equal(doc.H + 60, bounds.Height);

        s.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public void Oversized_Paste_Resize_Canvas_Grows_On_Commit()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int width = doc.W, height = doc.H;
        s.Window.ClipboardOverride = new FakeImageClipboard
        {
            Image = SolidImage(width + 40, height + 30, unchecked((int)0xFF778899)),
        };

        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        PumpUntil(() => s.Window.OwnedWindows.Any(w => w.Title == "Image is larger than the canvas"),
            "oversized paste should prompt");
        var dialog = s.Window.OwnedWindows.First(w => w.Title == "Image is larger than the canvas");
        ClickButton(dialog, "Resize canvas");
        PumpUntil(() => s.Window.HasPlacement, "resize should start a placement");

        Assert.Equal(width, doc.W);
        s.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        PumpUntil(() => !s.Window.HasPlacement, "finish should end the placement");

        Assert.Equal(width + 40, doc.W);
        Assert.Equal(height + 30, doc.H);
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
        PumpUntil(() => doc.Hist.Count == historyBefore + 1 && doc.Hist[doc.HI].Name == "Cut",
            "cut should commit after publishing");

        var after = Px.Get(doc.Active.Bmp);
        Assert.Equal(0, after[5 * doc.W + 5] & unchecked((int)0xFF000000));
        Assert.Equal(outside, after[0]);
        Assert.True(doc.HasSel, "cut must preserve the selection");

        PumpUntil(() => fake.WrittenPng != null, "cut should publish a PNG");
        var decoded = DecodePng(fake.WrittenPng);
        Assert.Equal(3, decoded.Width);
        Assert.Equal(3, decoded.Height);
    }

    [AvaloniaFact]
    public void Cut_Does_Not_Erase_When_Publication_Fails()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int historyBefore = doc.Hist.Count;

        var mask = new byte[doc.W * doc.H];
        for (int y = 5; y < 8; y++)
            for (int x = 5; x < 8; x++)
                mask[y * doc.W + x] = 255;
        doc.SetSelection(mask, SelMode.Replace);
        var before = Px.Get(doc.Active.Bmp);

        s.Window.ClipboardOverride = new FailingImageClipboard();
        s.Window.KeyPressQwerty(PhysicalKey.X, RawInputModifiers.Control);
        PumpFor(200);

        Assert.Equal(historyBefore, doc.Hist.Count);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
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
    public void Paste_Uses_The_Latest_System_Image_After_Copying_Inside_The_Editor()
    {
        using var s = new Session();
        var fake = new FakeImageClipboard();
        s.Window.ClipboardOverride = fake;
        s.Window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);
        PumpUntil(() => fake.WrittenPng != null, "original clipboard write should finish");

        // Another app replaces the available clipboard data.
        fake.Image = SolidImage(7, 5, unchecked((int)0xFF123456));
        s.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Alt);
        PumpUntil(() => State(s.Window).GetProperty("tabs").GetArrayLength() == 2, "paste should open a tab");
        Assert.Equal((7, 5), (s.View.Document.W, s.View.Document.H));
        Assert.Equal(unchecked((int)0xFF123456), s.View.Document.Active.Bmp.GetPixel(0, 0).ToArgb());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Paste_Does_Not_Retarget_When_The_Active_Layer_Changes_During_Clipboard_Read(bool newLayer)
    {
        using var s = new Session();
        var window = s.Window;
        var document = s.View.Document;
        Execute(window, "add_layer", new { name = "Original target" });
        var original = document.Active;
        var history = document.Hist[document.HI];
        var pending = new TaskCompletionSource<ClipboardImage>();
        window.ClipboardOverride = new FakeImageClipboard { Pending = pending };

        var modifiers = RawInputModifiers.Control | (newLayer ? RawInputModifiers.Shift : RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.V, modifiers);
        Dispatcher.UIThread.RunJobs();

        Execute(window, "select_layer", new { index = 0 });
        Assert.NotSame(original, document.Active);
        Assert.Same(history, document.Hist[document.HI]);
        pending.SetResult(SolidImage(4, 4, unchecked((int)0xFF123456)));
        PumpFor(250);

        Assert.False(window.HasPlacement);
        Assert.Contains("the active layer changed", window.FindControl<TextBlock>("StatusLeft").Text);
        Assert.Equal(2, document.Layers.Count);
        Assert.Same(history, document.Hist[document.HI]);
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

        Assert.False(window.HasPlacement);
        Assert.Single(original.Layers);
        Assert.DoesNotContain(original.Layers, layer => layer.Name == "Pasted image");
        Assert.Single(s.View.Document.Layers);
    }
}
