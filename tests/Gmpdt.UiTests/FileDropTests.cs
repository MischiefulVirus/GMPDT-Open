// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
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

    private static DataTransfer TransferWithBytes(string format, byte[] bytes)
    {
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateBytesPlatformFormat(format), bytes);
        transfer.Add(item);
        return transfer;
    }

    private static DataTransfer TransferWithString(string format, string value)
    {
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateStringPlatformFormat(format), value);
        transfer.Add(item);
        return transfer;
    }

    private static Point CanvasCenter(MainWindow window, DocumentView canvas) =>
        canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;

    private static string FileUri(string path) =>
        new UriBuilder { Scheme = Uri.UriSchemeFile, Path = path }.Uri.AbsoluteUri;

    private static string FileUri(string path, string host) =>
        new UriBuilder { Scheme = Uri.UriSchemeFile, Host = host, Path = path }.Uri.AbsoluteUri;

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

    [Fact]
    public void Drop_Uri_List_Accepts_Exact_Local_Hostname()
    {
        string local = Path.Combine(Path.GetTempPath(), "gmpdt host " + Guid.NewGuid().ToString("N") + ".png");
        using (var bitmap = Px.Make(4, 4)) DocumentIo.Export(bitmap, local);
        try
        {
            string text = "copy\r\n" + FileUri(local, Environment.MachineName) + "\r\n";

            string[] paths = MainWindow.ParseDropUriList(text);

            Assert.Equal(new[] { local }, paths);
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public void Drop_Uri_List_Decodes_Percent_Escaped_Path()
    {
        string local = Path.Combine(
            Path.GetTempPath(),
            "gmpdt percent " + Guid.NewGuid().ToString("N") + " \u00fc with space.png");
        using (var bitmap = Px.Make(4, 4)) DocumentIo.Export(bitmap, local);
        try
        {
            string uri = FileUri(local);
            Assert.Contains("%", uri);

            Assert.Equal(new[] { local }, MainWindow.ParseDropUriList(uri));
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public void Drop_Uri_List_Still_Rejects_Another_Host_When_This_Machine_Is_Local()
    {
        string remote = FileUri("/tmp/elsewhere.png", "remote-host.example");

        string[] paths = MainWindow.ParseDropUriList(remote, out string error);

        Assert.Empty(paths);
        Assert.Equal("Only local files can be dropped here.", error);
    }

    [Fact]
    public void Drop_Filter_Reports_Rejection_Reasons()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt reject " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string unsupported = Path.Combine(root, "notes.txt");
        string missing = Path.Combine(root, "missing.png");
        try
        {
            File.WriteAllText(unsupported, "not an image");

            string[] accepted = MainWindow.FilterDroppedLocalFiles(new[]
            {
                unsupported,
                missing,
                root,
                "https://example.com/image.png",
                "",
            }, out string[] reasons);

            Assert.Empty(accepted);
            Assert.Contains("unsupported", reasons);
            Assert.Contains("not-found", reasons);
            Assert.Contains("directory", reasons);
            Assert.Contains("url", reasons);
            Assert.Contains("empty", reasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Uri_List_As_Text_Opens_A_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        var canvas = window.FindControl<DocumentView>("View");
        string image = Path.Combine(Path.GetTempPath(), "gmpdt text uri " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(7, 5)) DocumentIo.Export(bitmap, image);
            var transfer = TransferWithString("text/uri-list", "copy\r\n" + FileUri(image) + "\r\n");

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the text-shaped uri-list drop did not open a tab");
            Assert.Equal(image, State(window).GetProperty("tabs")[1].GetProperty("path").GetString());
        }
        finally { File.Delete(image); }
    }

    [AvaloniaFact]
    public async Task Gnome_Copied_Files_Bytes_Open_A_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        var canvas = window.FindControl<DocumentView>("View");
        string image = Path.Combine(Path.GetTempPath(), "gmpdt gnome uri " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(7, 5)) DocumentIo.Export(bitmap, image);
            byte[] bytes = Encoding.UTF8.GetBytes("copy\r\n" + FileUri(image) + "\r\n");
            var transfer = TransferWithBytes("x-special/gnome-copied-files", bytes);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the GNOME copied-files drop did not open a tab");
            Assert.Equal(image, State(window).GetProperty("tabs")[1].GetProperty("path").GetString());
        }
        finally { File.Delete(image); }
    }

    [AvaloniaFact]
    public async Task Host_Qualified_Uri_List_Drop_Opens_A_Tab()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        var canvas = window.FindControl<DocumentView>("View");
        string image = Path.Combine(Path.GetTempPath(), "gmpdt host uri " + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(7, 5)) DocumentIo.Export(bitmap, image);
            byte[] bytes = Encoding.UTF8.GetBytes(FileUri(image, Environment.MachineName) + "\r\n");
            var transfer = TransferWithBytes("text/uri-list", bytes);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the host-qualified uri-list drop did not open a tab");
            Assert.Equal(image, State(window).GetProperty("tabs")[1].GetProperty("path").GetString());
        }
        finally { File.Delete(image); }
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

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Active_Layer_Drop_Opens_A_Separate_Tab_If_The_Target_Changes(bool editSameLayer)
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        var choice = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool chooserOpened = false;
        window.DropDestinationOverride = _ => { chooserOpened = true; return choice.Task; };
        string image = Path.Combine(Path.GetTempPath(), "gmpdt-drop-stale-" + Guid.NewGuid().ToString("N") + ".png");

        try
        {
            var original = session.View.Document;
            Execute(window, "add_layer", new { name = "Original target" });
            using (var bitmap = Px.Make(12, 9)) DocumentIo.Export(bitmap, image);
            using var file = await window.StorageProvider.TryGetFileFromPathAsync(image);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.File, file);
            transfer.Add(item);

            var point = CanvasCenter(window, session.View);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
            PumpUntil(() => chooserOpened, "the file drop did not reach its destination chooser");
            if (editSameLayer)
                Execute(window, "set_layer", new { name = "Edited during drop" });
            else
                Execute(window, "select_layer", new { index = 0 });
            int historyIndex = original.HI;
            int activeLayer = original.Cur;
            choice.SetResult(MainWindow.FileDropActiveLayer);

            PumpUntil(() => TabCount(window) == 2 || window.HasPlacement, "the drop did not resolve");
            Assert.False(window.HasPlacement);
            Assert.Equal(image, session.View.Document.FilePath);
            Assert.Equal(historyIndex, original.HI);
            Assert.Equal(activeLayer, original.Cur);
            Assert.Equal(2, original.Layers.Count);
            original.MarkSaved();
        }
        finally
        {
            choice.TrySetResult(null);
            session.View.Document?.MarkSaved();
            File.Delete(image);
        }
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
            item.Set(DataFormat.File, file);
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
            item.Set(DataFormat.File, file);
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
        Assert.True(session.View.Document.Dirty);
        Assert.Null(session.View.Document.FilePath);
        var tabs = State(window).GetProperty("tabs");
        Assert.Equal(8, tabs[1].GetProperty("width").GetInt32());
        Assert.Equal(6, tabs[1].GetProperty("height").GetInt32());
    }

    [AvaloniaFact]
    public void Web_Link_Drag_Hover_Does_Not_Read_Text()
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
        PumpFor(100);
        // Hover negotiates the offer as metadata only; the payload is read exclusively on drop.
        Assert.Equal(0, reads);
        Assert.Equal(1, TabCount(window));
    }

    [AvaloniaFact]
    public async Task Drop_Trace_Is_Off_By_Default()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        var canvas = window.FindControl<DocumentView>("View");
        string image = Path.Combine(Path.GetTempPath(), "gmpdt quiet trace " + Guid.NewGuid().ToString("N") + ".png");
        var lines = new System.Collections.Generic.List<string>();
        string previousEnv = Environment.GetEnvironmentVariable("GMPDT_DROP_TRACE");
        var previousSink = MainWindow.DropTraceSink;
        try
        {
            using (var bitmap = Px.Make(6, 4)) DocumentIo.Export(bitmap, image);
            Environment.SetEnvironmentVariable("GMPDT_DROP_TRACE", null);
            MainWindow.DropTraceSink = lines.Add;
            byte[] bytes = Encoding.UTF8.GetBytes(FileUri(image) + "\r\n");
            var transfer = TransferWithBytes("text/uri-list", bytes);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the quiet trace drop did not open a tab");
            Assert.Empty(lines);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GMPDT_DROP_TRACE", previousEnv);
            MainWindow.DropTraceSink = previousSink;
            File.Delete(image);
        }
    }

    [AvaloniaFact]
    public async Task Drop_Trace_Reports_Formats_And_Counts_Without_Content()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        window.DropDestinationOverride = _ => Task.FromResult(MainWindow.FileDropNewImageTab);
        var canvas = window.FindControl<DocumentView>("View");
        string marker = "gmpdt-secret-drop-" + Guid.NewGuid().ToString("N");
        string image = Path.Combine(Path.GetTempPath(), marker + ".png");
        var lines = new System.Collections.Generic.List<string>();
        string previousEnv = Environment.GetEnvironmentVariable("GMPDT_DROP_TRACE");
        var previousSink = MainWindow.DropTraceSink;
        try
        {
            using (var bitmap = Px.Make(6, 4)) DocumentIo.Export(bitmap, image);
            Environment.SetEnvironmentVariable("GMPDT_DROP_TRACE", "1");
            MainWindow.DropTraceSink = lines.Add;
            byte[] bytes = Encoding.UTF8.GetBytes("copy\r\n" + FileUri(image) + "\r\n");
            var transfer = TransferWithBytes("text/uri-list", bytes);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => TabCount(window) == 2, "the traced drop did not open a tab");

            string trace = string.Join("\n", lines);
            Assert.Contains("formats=", trace);
            Assert.DoesNotContain("formats=(unavailable)", trace);
            Assert.DoesNotContain("formats=(none)", trace);
            Assert.Contains("candidates=1 accepted=1", trace);
            Assert.DoesNotContain(marker, trace);
            Assert.DoesNotContain(Path.GetTempPath(), trace);
            Assert.False(trace.Contains("file:", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GMPDT_DROP_TRACE", previousEnv);
            MainWindow.DropTraceSink = previousSink;
            File.Delete(image);
        }
    }

    [AvaloniaFact]
    public async Task Drop_Trace_Reports_Rejection_Reasons_Without_Paths()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        var canvas = window.FindControl<DocumentView>("View");
        string root = Path.Combine(Path.GetTempPath(), "gmpdt trace reject " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string unsupported = Path.Combine(root, "secret-notes.txt");
        var lines = new System.Collections.Generic.List<string>();
        string previousEnv = Environment.GetEnvironmentVariable("GMPDT_DROP_TRACE");
        var previousSink = MainWindow.DropTraceSink;
        try
        {
            File.WriteAllText(unsupported, "not an image");
            Environment.SetEnvironmentVariable("GMPDT_DROP_TRACE", "1");
            MainWindow.DropTraceSink = lines.Add;
            byte[] bytes = Encoding.UTF8.GetBytes(FileUri(unsupported) + "\r\n");
            var transfer = TransferWithBytes("text/uri-list", bytes);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
            PumpFor(200);

            string trace = string.Join("\n", lines);
            Assert.Contains("candidates=1 accepted=0", trace);
            Assert.Contains("rejected=unsupported:1", trace);
            Assert.DoesNotContain("secret-notes", trace);
            Assert.DoesNotContain(root, trace);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GMPDT_DROP_TRACE", previousEnv);
            MainWindow.DropTraceSink = previousSink;
            Directory.Delete(root, recursive: true);
        }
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

    [Fact]
    public void Drop_Filter_Accepts_Installable_Packages_And_Plugin_Folders_While_Rejecting_Plain_Directories()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-drop-pkg-" + Guid.NewGuid().ToString("N"));
        string plainDir = Path.Combine(root, "plain-folder");
        string pluginDir = Path.Combine(root, "sample-plugin");
        Directory.CreateDirectory(plainDir);
        Directory.CreateDirectory(pluginDir);
        string manifest = Path.Combine(pluginDir, "plugin.json");
        string codec = Path.Combine(root, "legacy.gmpdtcodecs");
        string brushes = Path.Combine(root, "pack.gmpbrushes");
        string abr = Path.Combine(root, "tips.abr");
        string palette = Path.Combine(root, "swatches.gpl");
        try
        {
            File.WriteAllText(manifest, "{}");
            File.WriteAllText(codec, "{}");
            File.WriteAllText(brushes, "{}");
            File.WriteAllText(abr, "");
            File.WriteAllText(palette, "GIMP Palette\n");

            string[] accepted = MainWindow.FilterDroppedLocalFiles(new[]
            {
                plainDir,
                pluginDir,
                codec,
                brushes,
                abr,
                palette,
            }, out string[] reasons);

            Assert.Equal(new[] { pluginDir, codec, brushes, abr, palette }, accepted);
            Assert.Equal(new[] { "directory" }, reasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Dropping_Codec_Pack_Onto_MainWindow_Installs_After_Confirmation()
    {
        var packagesDir = Environment.GetEnvironmentVariable("GMPDT_CODEC_PACKAGES");
        var sourcePack = !string.IsNullOrEmpty(packagesDir)
            ? Path.Combine(packagesDir, "gmpdt-legacy-image-formats.gmpdtcodecs") : null;
        if (sourcePack == null || !File.Exists(sourcePack)) return;
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        var canvas = window.FindControl<DocumentView>("View");
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-drop-codec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string packFile = Path.Combine(root, "drop-test.gmpdtcodecs");
        InstalledCodecPackage installed = null;
        try
        {
            File.Copy(sourcePack, packFile);

            using var file = await window.StorageProvider.TryGetFileFromPathAsync(packFile);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.File, file);
            transfer.Add(item);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => window.OwnedWindows.Any(w => w.Title == "Install codec package"),
                "codec pack confirmation dialog did not open");
            var confirm = window.OwnedWindows.Single(w => w.Title == "Install codec package");
            var ok = confirm.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"));
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PumpUntil(() =>
            {
                installed = CodecPluginRegistry.Default.List()
                    .FirstOrDefault(p => p.Manifest.Id == "gmpdt-legacy-image-formats");
                return installed != null;
            }, "dropped codec pack was not installed");
        }
        finally
        {
            if (installed != null) CodecPluginRegistry.Default.Remove(installed.Manifest.Id);
            PluginHost.Load(null, true, null);
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Dropping_Codec_Pack_With_Long_Preview_Keeps_Consent_Buttons_In_View()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-long-codec-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "long-preview.gmpdtcodecs");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var stream = zip.CreateEntry("manifest.json").Open())
            {
                // Only a display fixture. It contains no payload or executable code.
                JsonSerializer.Serialize(stream, new
                {
                    schemaVersion = 2,
                    id = "codec-consent-layout-fixture",
                    name = "Codec Consent Layout Fixture With a Deliberately Long Package Name",
                    version = "2.0.0",
                    publisher = "A Synthetic Publisher Name That Also Takes Up Multiple Lines",
                    publisherId = "fixture",
                    license = "GPL-3.0-or-later",
                    codecApi = "1.0",
                    entryAssembly = "Fixture.dll",
                    codecs = Enumerable.Range(0, 64).Select(i => new
                    {
                        id = $"fixture.long_codec_name_for_test_{i:00}",
                        displayName = $"Fixture codec {i:00}",
                        extensions = new[] { $".f{i:00}" },
                        canDecode = true,
                        canEncode = false,
                    }).ToArray(),
                    files = new[] { new { path = "Fixture.dll", sha256 = new string('0', 64) } },
                });
            }
            using var file = await window.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.File, file);
            transfer.Add(item);

            var point = CanvasCenter(window, session.View);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => window.OwnedWindows.Any(w => w.Title == "Install codec package"),
                "long codec preview did not open");
            var confirm = window.OwnedWindows.Single(w => w.Title == "Install codec package");
            Assert.True(confirm.CanResize);
            confirm.Width = confirm.MinWidth;
            confirm.Height = confirm.MinHeight;
            Dispatcher.UIThread.RunJobs();
            var scroll = confirm.GetVisualDescendants().OfType<ScrollViewer>().Single();
            Assert.True(scroll.Viewport.Height > 0);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            var warning = confirm.GetVisualDescendants().OfType<TextBlock>()
                .Single(t => t.Text?.Contains("the Exchange scan is not a guarantee") == true);
            Assert.DoesNotContain(warning.GetVisualAncestors(), v => ReferenceEquals(v, scroll));
            var warningEnd = warning.TranslatePoint(new Point(warning.Bounds.Width, warning.Bounds.Height), confirm)!.Value;
            Assert.True(warning.Bounds.Height > 0 && warningEnd.Y <= confirm.ClientSize.Height);

            Button cancel = null;
            foreach (string label in new[] { "OK", "Cancel" })
            {
                var button = confirm.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
                if (label == "Cancel") cancel = button;
                Point topLeft = button.TranslatePoint(default, confirm)!.Value;
                Point bottomRight = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), confirm)!.Value;
                Assert.True(button.Bounds.Height > 0 && topLeft.X >= 0 && topLeft.Y >= 0);
                Assert.True(bottomRight.X <= confirm.ClientSize.Width && bottomRight.Y <= confirm.ClientSize.Height,
                    $"{label} lies outside the dialog: {bottomRight}, client: {confirm.ClientSize}");
            }

            var hit = cancel.TranslatePoint(new Point(cancel.Bounds.Width / 2, cancel.Bounds.Height / 2), confirm)!.Value;
            confirm.MouseDown(hit, MouseButton.Left);
            confirm.MouseUp(hit, MouseButton.Left);
            PumpUntil(() => !confirm.IsVisible, "visible Cancel button did not dismiss codec consent");
            Assert.DoesNotContain(CodecPluginRegistry.Default.List(), p => p.Manifest.Id == "codec-consent-layout-fixture");
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Dropping_Plugin_Folder_Onto_MainWindow_Installs_Without_Enabling()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        var canvas = window.FindControl<DocumentView>("View");
        string pluginsRoot = Path.Combine(Path.GetTempPath(), "gmpdt-drop-plugins-root-" + Guid.NewGuid().ToString("N"));
        string sourceRoot = Path.Combine(Path.GetTempPath(), "gmpdt-drop-plugin-src-" + Guid.NewGuid().ToString("N"));
        string pluginFolder = Path.Combine(sourceRoot, "demo-plugin");
        Directory.CreateDirectory(pluginsRoot);
        Directory.CreateDirectory(pluginFolder);
        string pluginId = "demo.drop.p" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(Path.Combine(pluginFolder, "plugin.json"), JsonSerializer.Serialize(new
            {
                id = pluginId,
                name = "Drop Demo Plugin",
                version = "1.0.0",
                apiVersion = 1,
                assembly = "Demo.dll",
                entryType = "Demo.Plugin",
                description = "Drop test plugin",
            }));
            File.WriteAllBytes(Path.Combine(pluginFolder, "Demo.dll"), new byte[] { 1, 2, 3, 4 });
            PluginHost.Start(pluginsRoot, preferences: true, noPlugins: false, sessionEnabled: null);

            var transfer = TransferWithBytes("text/uri-list", Encoding.UTF8.GetBytes(FileUri(pluginFolder) + "\r\n"));

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => window.OwnedWindows.Any(w => w.Title == "Install GMPDT plugin"),
                "plugin install confirmation dialog did not open (owned: " +
                string.Join(", ", window.OwnedWindows.Select(w => w.Title)) + ")");
            var confirm = window.OwnedWindows.Single(w => w.Title == "Install GMPDT plugin");
            confirm.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PumpUntil(() => window.OwnedWindows.Any(w => w.Title == "Plugin installed" || w.Title == "Could not install plugin"),
                "plugin install result dialog did not open");
            if (window.OwnedWindows.FirstOrDefault(w => w.Title == "Could not install plugin") is { } errWin)
            {
                string errText = string.Join(" | ", errWin.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Fail("Unexpected plugin install error: " + errText);
            }
            var done = window.OwnedWindows.Single(w => w.Title == "Plugin installed");
            done.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.True(Directory.Exists(Path.Combine(pluginsRoot, pluginId)));
            var installed = Assert.Single(PluginHost.Packages, p => p.Manifest?.Id == pluginId);
            Assert.False(installed.Enabled);
        }
        finally
        {
            PluginHost.Load(null, true, null);
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            if (Directory.Exists(pluginsRoot)) Directory.Delete(pluginsRoot, true);
            if (Directory.Exists(sourceRoot)) Directory.Delete(sourceRoot, true);
        }
    }

    [AvaloniaFact]
    public async Task Dropping_Palette_Onto_MainWindow_Imports_Without_Destination_Dialog()
    {
        using var session = new Session();
        var window = session.Window;
        window.EnableLocalFileDrop();
        var canvas = window.FindControl<DocumentView>("View");
        int destinationPromptCount = 0;
        window.DropDestinationOverride = _ =>
        {
            destinationPromptCount++;
            return Task.FromResult(MainWindow.FileDropNewImageTab);
        };

        string root = Path.Combine(Path.GetTempPath(), "gmpdt-drop-pal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string palettePath = Path.Combine(root, "drop-swatches.gpl");
        try
        {
            File.WriteAllText(palettePath, "GIMP Palette\nName: Drop Swatches\n255 0 0 Red\n0 255 0 Green\n");

            using var file = await window.StorageProvider.TryGetFileFromPathAsync(palettePath);
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.File, file);
            transfer.Add(item);

            var point = CanvasCenter(window, canvas);
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);

            PumpUntil(() => window.FindControl<TextBlock>("StatusLeft")?.Text?.Contains("Imported palette") == true,
                "palette drop did not report import status");
            Assert.Equal(0, destinationPromptCount);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
