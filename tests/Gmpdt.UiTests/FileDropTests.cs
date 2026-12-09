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
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class FileDropTests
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
            if (Window.IsVisible) Window.Close();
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

    private static DataTransfer TransferWithBytes(string format, byte[] bytes)
    {
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateBytesPlatformFormat(format), bytes);
        transfer.Add(item);
        return transfer;
    }

    private static Point CanvasCenter(MainWindow window, DocumentView canvas) =>
        canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;

    private static string FileUri(string path) =>
        new UriBuilder { Scheme = Uri.UriSchemeFile, Path = path }.Uri.AbsoluteUri;

    [Fact]
    public void Drop_Filter_Accepts_Only_Supported_Local_Files()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-drop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string image = Path.Combine(root, "dropped image.png");
        string unsupported = Path.Combine(root, "notes.txt");
        string missing = Path.Combine(root, "missing.png");
        string url = "https://example.com/image.png";
        try
        {
            using (var bitmap = Px.Make(8, 6)) DocumentIo.Export(bitmap, image);
            File.WriteAllText(unsupported, "not an image");

            string[] accepted = MainWindow.FilterDroppedLocalFiles(new[]
            {
                image,
                root,
                unsupported,
                missing,
                url,
                null,
                "",
                image,
            });

            Assert.Equal(new[] { image }, accepted);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Drop_Filter_Rejects_Remote_File_Uris_And_Network_Schemes()
    {
        string local = Path.Combine(Path.GetTempPath(), "gmpdt uri " + Guid.NewGuid().ToString("N") + ".png");
        using (var bitmap = Px.Make(4, 4)) DocumentIo.Export(bitmap, local);
        try
        {
            string localUri = FileUri(local);
            string text = string.Join("\r\n", new[]
            {
                "copy",
                localUri,
                "https://example.com/image.png",
                "ftp://example.com/image.png",
                "file://remote-host.example/share/image.png",
                "file:///tmp/bad%ZZ.png",
            });

            string[] paths = MainWindow.ParseDropUriList(text);

            Assert.Equal(new[] { local }, paths);
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public void Drop_Uri_List_Decode_Failure_Has_A_Clear_Status()
    {
        string[] paths = MainWindow.ParseDropUriList("file:///tmp/bad%ZZ.png", out string error);

        Assert.Empty(paths);
        Assert.NotNull(error);
        Assert.Contains("could not be read", error);
    }

    [Fact]
    public void Drop_Path_Extraction_Without_Data_Is_Empty()
    {
        Assert.Empty(MainWindow.GetLocalDropPaths(null));
    }

    [Fact]
    public void Drop_Uri_List_Extraction_Reads_Local_Files_From_The_Transfer()
    {
        string local = Path.Combine(Path.GetTempPath(), "gmpdt typed uri " + Guid.NewGuid().ToString("N") + ".png");
        using (var bitmap = Px.Make(5, 3)) DocumentIo.Export(bitmap, local);
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes("copy\r\n" + FileUri(local) + "\r\n");
            var transfer = TransferWithBytes("text/uri-list", bytes);

            Assert.Equal(new[] { local }, MainWindow.GetLocalDropPaths(transfer));
        }
        finally
        {
            File.Delete(local);
        }
    }

    [AvaloniaFact]
    public void Enabling_Drop_Is_Idempotent_And_Allows_The_Window_And_Canvas()
    {
        using var session = new Session();
        var canvas = session.Window.FindControl<DocumentView>("View");
        Assert.NotNull(canvas);

        session.Window.EnableLocalFileDrop();
        session.Window.EnableLocalFileDrop();

        Assert.True(DragDrop.GetAllowDrop(session.Window));
        Assert.True(DragDrop.GetAllowDrop(canvas));
    }

    [AvaloniaFact]
    public async Task File_Drag_Only_Requests_Payload_On_Drop_And_Opens_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        var canvas = window.FindControl<DocumentView>("View");
        var point = CanvasCenter(window, canvas);
        string image = Path.Combine(Path.GetTempPath(), "gmpdt real drop " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(9, 11)) DocumentIo.Export(bitmap, image);
            using var file = await window.StorageProvider.TryGetFileFromPathAsync(image);
            Assert.NotNull(file);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            int reads = 0;
            item.Set(DataFormat.File, () => { reads++; return file; });
            transfer.Add(item);

            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.DragOver, transfer, DragDropEffects.Copy);
            Assert.Equal(0, reads);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the dropped file did not open a tab");
            var tabs = State(window).GetProperty("tabs");
            Assert.Equal(2, tabs.GetArrayLength());
            Assert.Equal(image, tabs[1].GetProperty("path").GetString());
            Assert.Equal(1, reads);
        }
        finally { File.Delete(image); }
    }

    [AvaloniaFact]
    public async Task Uri_List_Drop_Opens_A_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        var canvas = window.FindControl<DocumentView>("View");
        string image = Path.Combine(Path.GetTempPath(), "gmpdt uri drop " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(7, 5)) DocumentIo.Export(bitmap, image);
            byte[] bytes = Encoding.UTF8.GetBytes(FileUri(image) + "\r\n");
            var transfer = TransferWithBytes("text/uri-list", bytes);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the uri-list drop did not open a tab");
            Assert.Equal(image, State(window).GetProperty("tabs")[1].GetProperty("path").GetString());
        }
        finally { File.Delete(image); }
    }

    [AvaloniaFact]
    public async Task Default_Destination_Stages_A_Movable_Pending_Placement()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = path => Task.FromResult(MainWindow.DefaultDropDestination(path));
        var canvas = window.FindControl<DocumentView>("View");
        string image = Path.Combine(Path.GetTempPath(), "gmpdt place " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(12, 9)) DocumentIo.Export(bitmap, image);
            using var file = await window.StorageProvider.TryGetFileFromPathAsync(image);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.File, () => file);
            transfer.Add(item);

            int before = TabCount(window);
            // Pan the image off-screen so the drop point maps outside the canvas; WinForms falls
            // back to (0,0) instead of using the negative image coordinate.
            window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            canvas.PanX = 100000;
            canvas.PanY = 100000;
            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => window.HasPlacement, "the drop did not stage a pending placement");

            // A staged placement is pending, not a committed tab or layer.
            Assert.Equal(before, TabCount(window));
            var bounds = window.PlacementBounds;
            // Off-canvas drops use the WinForms (0,0) fallback instead of negative coordinates.
            Assert.Equal(0f, bounds.X);
            Assert.Equal(0f, bounds.Y);

            // Cancel so teardown does not commit the draft into a dirty document.
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.HasPlacement);
        }
        finally { File.Delete(image); }
    }

    [AvaloniaFact]
    public async Task Cancel_On_Destination_Breaks_The_Batch()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        int asked = 0;
        window.DropDestinationOverride = _ => { asked++; return Task.FromResult<string>(null); };
        var canvas = window.FindControl<DocumentView>("View");
        string first = Path.Combine(Path.GetTempPath(), "gmpdt cancel a " + Guid.NewGuid().ToString("N") + ".png");
        string second = Path.Combine(Path.GetTempPath(), "gmpdt cancel b " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(6, 6)) DocumentIo.Export(bitmap, first);
            using (var bitmap = Px.Make(6, 6)) DocumentIo.Export(bitmap, second);
            using var fileA = await window.StorageProvider.TryGetFileFromPathAsync(first);
            using var fileB = await window.StorageProvider.TryGetFileFromPathAsync(second);
            var transfer = new DataTransfer();
            var itemA = new DataTransferItem();
            itemA.Set(DataFormat.File, () => fileA);
            var itemB = new DataTransferItem();
            itemB.Set(DataFormat.File, () => fileB);
            transfer.Add(itemA);
            transfer.Add(itemB);

            int before = TabCount(window);
            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
            PumpFor(200);

            Assert.Equal(1, asked);
            Assert.Equal(before, TabCount(window));
            Assert.False(window.HasPlacement);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [AvaloniaFact]
    public async Task OpenRaster_Default_Opens_A_Layered_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = path => Task.FromResult(MainWindow.DefaultDropDestination(path));
        var canvas = window.FindControl<DocumentView>("View");
        string ora = Path.Combine(Path.GetTempPath(), "gmpdt layers " + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            using (var source = new Document(10, 8, false))
            {
                source.AddLayer(false);
                using (var g = System.Drawing.Graphics.FromImage(source.Active.Bmp))
                    g.Clear(System.Drawing.Color.Red);
                source.Commit("Second Layer");
                DocumentIo.Save(source, ora);
            }

            Assert.Equal(MainWindow.FileDropNewImageTab, MainWindow.DefaultDropDestination(ora));

            using var file = await window.StorageProvider.TryGetFileFromPathAsync(ora);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.File, () => file);
            transfer.Add(item);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the OpenRaster drop did not open a tab");
            var state = State(window);
            Assert.Equal(ora, state.GetProperty("tabs")[1].GetProperty("path").GetString());
            Assert.Equal(2, state.GetProperty("layers").GetArrayLength());
        }
        finally { File.Delete(ora); }
    }

    [AvaloniaFact]
    public async Task Desktop_Drop_Shows_The_Windows_Destination_Choices_Before_Placement()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        string image = Path.Combine(Path.GetTempPath(), "gmpdt destination " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bmp = Px.Make(24, 18)) DocumentIo.Export(bmp, image);
            using var file = await window.StorageProvider.TryGetFileFromPathAsync(image);
            Assert.NotNull(file);
            var item = new DataTransferItem();
            item.SetFile(file);
            var transfer = new DataTransfer();
            transfer.Add(item);
            var point = CanvasCenter(window, session.View);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => window.OwnedWindows.Any(dialog => dialog.Title == "Place " + Path.GetFileName(image)),
                "a desktop drop should open the destination chooser");
            var chooser = Assert.Single(window.OwnedWindows);
            var picker = Assert.Single(chooser.GetVisualDescendants().OfType<ComboBox>());
            Assert.Equal(new[] { "New layer", "Active layer", "New image tab" }, picker.Items.Cast<string>());
            Assert.Equal(0, picker.SelectedIndex);
            Assert.False(window.HasPlacement);
            Assert.False(session.View.Document.Dirty);
            var ok = chooser.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "OK"));
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => window.HasPlacement, "accepting placement should start, not commit, the draft");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(window.HasPlacement);
            Assert.False(session.View.Document.Dirty);
        }
        finally { File.Delete(image); }
    }

    [AvaloniaFact]
    public void Embedded_Image_Drop_Opens_A_Tab_Without_A_File()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        var canvas = window.FindControl<DocumentView>("View");
        var point = CanvasCenter(window, canvas);
        using var pixels = Px.Make(8, 6);
        using var encoded = new MemoryStream();
        pixels.Save(encoded, System.Drawing.Imaging.ImageFormat.Png);
        encoded.Position = 0;
        using var image = new Avalonia.Media.Imaging.Bitmap(encoded);
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.SetBitmap(image);
        transfer.Add(item);
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
        PumpUntil(() => TabCount(window) == 2, "the embedded bitmap did not open a tab");
        var tabs = State(window).GetProperty("tabs");
        Assert.Equal(8, tabs[1].GetProperty("width").GetInt32());
        Assert.Equal(6, tabs[1].GetProperty("height").GetInt32());
    }

    [AvaloniaFact]
    public void Web_Link_Drag_Is_Rejected_Without_Reading_Text()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        var canvas = window.FindControl<DocumentView>("View");
        var point = CanvasCenter(window, canvas);
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        int reads = 0;
        item.Set(DataFormat.Text, () => { reads++; return "https://example.com/image.png"; });
        transfer.Add(item);
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.DragOver, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
        PumpFor(100);
        Assert.Equal(0, reads);
        Assert.Equal(1, TabCount(window));
    }

    [AvaloniaFact]
    public async Task Dropped_Files_Without_A_Document_Open_In_New_Tabs_Without_A_Dialog()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        int asked = 0;
        window.DropDestinationOverride = _ => { asked++; return Task.FromResult<string>(null); };
        var canvas = window.FindControl<DocumentView>("View");
        string root = Path.Combine(Path.GetTempPath(), "gmpdt drop " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string first = Path.Combine(root, "first image.png");
        string second = Path.Combine(root, "second image.png");
        string unsupported = Path.Combine(root, "notes.txt");
        try
        {
            using (var bitmap = Px.Make(16, 12)) DocumentIo.Export(bitmap, first);
            using (var bitmap = Px.Make(20, 10)) DocumentIo.Export(bitmap, second);
            File.WriteAllText(unsupported, "not an image");

            // Close the initial blank document so the no-document fallback is taken.
            Execute(window, "close_tab", new { index = 0, discard = true });
            Assert.Equal(0, TabCount(window));

            using var fileA = await window.StorageProvider.TryGetFileFromPathAsync(first);
            using var fileB = await window.StorageProvider.TryGetFileFromPathAsync(unsupported);
            using var fileC = await window.StorageProvider.TryGetFileFromPathAsync(second);
            var transfer = new DataTransfer();
            foreach (var file in new[] { fileA, fileB, fileC })
            {
                var item = new DataTransferItem();
                var captured = file;
                item.Set(DataFormat.File, () => captured);
                transfer.Add(item);
            }

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the no-document fallback did not open both images");
            var tabs = State(window).GetProperty("tabs");
            Assert.Equal(Path.GetFileName(first), tabs[0].GetProperty("name").GetString());
            Assert.Equal(Path.GetFileName(second), tabs[1].GetProperty("name").GetString());
            Assert.Equal(first, tabs[0].GetProperty("path").GetString());
            Assert.Equal(second, tabs[1].GetProperty("path").GetString());
            Assert.Equal(16, tabs[0].GetProperty("width").GetInt32());
            Assert.Equal(20, tabs[1].GetProperty("width").GetInt32());
            Assert.Equal(0, asked);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
