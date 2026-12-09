// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class FileDropTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static JsonElement State(MainWindow window) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })));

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
    public void Drop_Path_Extraction_Without_Data_Is_Empty()
    {
        Assert.Empty(MainWindow.GetLocalDropPaths(null));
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
        var canvas = window.FindControl<DocumentView>("View");
        var point = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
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

            for (int elapsed = 0; elapsed < 2000 && State(window).GetProperty("tabs").GetArrayLength() == 1; elapsed += 20)
                await Task.Delay(20);
            var tabs = State(window).GetProperty("tabs");
            Assert.Equal(2, tabs.GetArrayLength());
            Assert.Equal(image, tabs[1].GetProperty("path").GetString());
            Assert.Equal(1, reads);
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
        var point = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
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
        var tabs = State(window).GetProperty("tabs");
        Assert.Equal(2, tabs.GetArrayLength());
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
        var point = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), window)!.Value;
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        int reads = 0;
        item.Set(DataFormat.Text, () => { reads++; return "https://example.com/image.png"; });
        transfer.Add(item);
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.DragOver, transfer, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
        Assert.Equal(0, reads);
        Assert.Equal(1, State(window).GetProperty("tabs").GetArrayLength());
    }

    [AvaloniaFact]
    public async Task Dropped_Files_Open_In_New_Tabs_And_Keep_The_Existing_Document()
    {
        using var session = new Session();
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

            var before = State(session.Window).GetProperty("tabs");
            Assert.Equal(1, before.GetArrayLength());
            Assert.Equal("Untitled", before[0].GetProperty("name").GetString());

            // The unsupported file, folder and URL must be skipped before intake.
            var filtered = MainWindow.FilterDroppedLocalFiles(new[] { first, root, unsupported, "https://example.com/x.png", second });
            await session.Window.OpenDroppedFilesAsync(filtered);

            var tabs = State(session.Window).GetProperty("tabs");
            Assert.Equal(3, tabs.GetArrayLength());
            Assert.Equal("Untitled", tabs[0].GetProperty("name").GetString());
            Assert.Equal(Path.GetFileName(first), tabs[1].GetProperty("name").GetString());
            Assert.Equal(Path.GetFileName(second), tabs[2].GetProperty("name").GetString());
            Assert.Equal(first, tabs[1].GetProperty("path").GetString());
            Assert.True(tabs[2].GetProperty("active").GetBoolean());
            Assert.Equal(16, tabs[1].GetProperty("width").GetInt32());
            Assert.Equal(20, tabs[2].GetProperty("width").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
