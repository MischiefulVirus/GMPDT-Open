// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class LayerFileActionsTests
{
    private const int Ink = unchecked((int)0xff2fa578);

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; } = new();
        public Document Document { get; }

        public Session()
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            var view = Window.FindControl<DocumentView>("View");
            Document = view.Document;
            view.Focus();
        }

        public void Key(PhysicalKey key)
        {
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            if (Window.IsVisible) Window.Close();
        }
    }

    private static string TempPath(string extension) =>
        Path.Combine(Path.GetTempPath(), "layer test " + Guid.NewGuid().ToString("N") + extension);

    private static void WriteRaster(string path, int width, int height)
    {
        using var image = Px.Make(width, height);
        image.SetPixel(0, 0, SD.Color.FromArgb(Ink));
        DocumentIo.Export(image, path);
    }

    [AvaloniaFact]
    public async Task Import_Previews_At_The_Origin_And_Creates_One_Named_Layer_Only_On_Finish()
    {
        using var session = new Session();
        var doc = session.Document;
        var oldLayer = doc.Active;
        int history = doc.HI;
        string path = TempPath(".png");
        try
        {
            WriteRaster(path, 4, 3);
            Assert.True(await session.Window.ImportLayerFromFileAsync(path));
            Assert.Equal(new SD.RectangleF(0, 0, 4, 3), session.Window.PlacementBounds);
            Assert.Same(oldLayer, doc.Active);
            Assert.Single(doc.Layers);
            Assert.Equal(history, doc.HI);
            Assert.False(doc.Dirty);

            session.Key(PhysicalKey.Escape);
            Assert.False(session.Window.HasPlacement);
            Assert.Single(doc.Layers);
            Assert.Equal(history, doc.HI);
            Assert.False(doc.Dirty);

            Assert.True(await session.Window.ImportLayerFromFileAsync(path));
            session.Key(PhysicalKey.Enter);
            Assert.False(session.Window.HasPlacement);
            Assert.Equal(2, doc.Layers.Count);
            Assert.Equal(Path.GetFileNameWithoutExtension(path), doc.Active.Name);
            Assert.Equal(Ink, doc.Active.Bmp.GetPixel(0, 0).ToArgb());
            Assert.Equal(history + 1, doc.HI);
            doc.Undo();
            Assert.Single(doc.Layers);
            Assert.Equal(history, doc.HI);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Import_File_Picker_Does_Not_Retarget_To_A_Different_Layer(bool switchLayer)
    {
        using var session = new Session();
        var doc = session.Document;
        doc.AddLayer();
        var target = doc.Active;
        int history = doc.HI;
        string path = TempPath(".png");
        try
        {
            WriteRaster(path, 4, 3);
            var picked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var import = session.Window.ImportLayerWithPickerAsync(() => picked.Task);
            Assert.False(import.IsCompleted);
            if (switchLayer)
            {
                session.Window.ExecuteAutomation("select_layer", JsonSerializer.SerializeToElement(new { index = 0 }));
                Assert.NotSame(target, doc.Active);
            }
            picked.SetResult(path);

            Assert.Equal(!switchLayer, await import);
            Assert.Equal(!switchLayer, session.Window.HasPlacement);
            Assert.Equal(history, doc.HI);
            Assert.Equal(2, doc.Layers.Count);
            if (switchLayer)
                Assert.Contains("active layer changed", session.Window.FindControl<TextBlock>("StatusLeft").Text);
            else
                session.Key(PhysicalKey.Escape);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task An_Oversized_Layer_Resizes_Only_On_Finish_And_Undoes_Together()
    {
        using var session = new Session();
        var doc = session.Document;
        int width = doc.W, height = doc.H, history = doc.HI;
        string path = TempPath(".png");
        try
        {
            WriteRaster(path, width + 4, height + 3);
            var task = session.Window.ImportLayerFromFileAsync(path);
            var prompt = Assert.Single(session.Window.OwnedWindows);
            Assert.Equal("Image is larger than the canvas", prompt.Title);
            var panel = Assert.IsType<StackPanel>(prompt.Content);
            var buttons = Assert.IsType<StackPanel>(panel.Children[1]);

            Assert.Equal((width, height), (doc.W, doc.H));
            Assert.False(session.Window.HasPlacement);
            var resize = Assert.IsType<Button>(buttons.Children[0]);
            Assert.Equal("Resize canvas", resize.Content);
            resize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.True(await task);
            Assert.Equal((width, height), (doc.W, doc.H));
            Assert.Equal(new SD.RectangleF(0, 0, width + 4, height + 3), session.Window.PlacementBounds);
            Assert.Equal(history, doc.HI);

            session.Key(PhysicalKey.Enter);
            Assert.Equal((width + 4, height + 3), (doc.W, doc.H));
            Assert.Equal(2, doc.Layers.Count);
            Assert.Equal(history + 1, doc.HI);
            doc.Undo();
            Assert.Equal((width, height), (doc.W, doc.H));
            Assert.Single(doc.Layers);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Oversized_Import_Does_Not_Stage_If_Its_Target_Changes_During_Confirmation(bool editSameLayer)
    {
        using var session = new Session();
        var doc = session.Document;
        doc.AddLayer();
        var originalLayer = doc.Active;
        int width = doc.W, height = doc.H;
        string path = TempPath(".png");
        try
        {
            WriteRaster(path, width + 4, height + 3);
            var import = session.Window.ImportLayerFromFileAsync(path);
            var prompt = Assert.Single(session.Window.OwnedWindows);
            Assert.Equal("Image is larger than the canvas", prompt.Title);

            // Another command can update the document while the modal is awaiting its answer.
            session.Window.ExecuteAutomation(editSameLayer ? "set_layer" : "select_layer",
                editSameLayer ? JsonSerializer.SerializeToElement(new { name = "Edited during confirmation" }) :
                    JsonSerializer.SerializeToElement(new { index = 0 }));
            if (editSameLayer) Assert.Same(originalLayer, doc.Active);
            else Assert.NotSame(originalLayer, doc.Active);
            int history = doc.HI;

            var panel = Assert.IsType<StackPanel>(prompt.Content);
            var buttons = Assert.IsType<StackPanel>(panel.Children[1]);
            var resize = Assert.IsType<Button>(buttons.Children[0]);
            Assert.Equal("Resize canvas", resize.Content);
            resize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.False(await import);
            Assert.False(session.Window.HasPlacement);
            Assert.Equal((width, height), (doc.W, doc.H));
            Assert.Equal(2, doc.Layers.Count);
            Assert.Equal(history, doc.HI);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void An_OpenRaster_Project_Is_Not_Implicitly_Flattened_By_Import_From_File()
    {
        using var session = new Session();
        var doc = session.Document;
        int history = doc.HI;
        string path = TempPath(".ora");
        try
        {
            using (var layered = new Document(4, 3, white: true))
                DocumentIo.Save(layered, path);

            Assert.ThrowsAny<Exception>(() => { _ = session.Window.ImportLayerFromFileAsync(path); });
            Assert.False(session.Window.HasPlacement);
            Assert.Single(doc.Layers);
            Assert.Equal(history, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Flip_Mirrors_Only_The_Active_Raster_Preserves_Selection_And_Undoes_Once(bool horizontal)
    {
        using var session = new Session();
        var doc = session.Document;
        var bottom = doc.Active;
        bottom.Bmp.SetPixel(0, 0, SD.Color.Red);
        doc.AddLayer();
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.FromArgb(Ink));
        doc.Touch();
        doc.Commit("Prepare active layer");
        doc.SelectAll();
        doc.Commit("Select All", pixels: false, selectionOnly: true);
        int history = doc.HI;
        var originalMask = doc.Mask.ToArray();

        string label = horizontal ? "Flip Layer Horizontal" : "Flip Layer Vertical";
        var command = Assert.Single(session.Window.GetLogicalDescendants().OfType<MenuItem>(),
            item => item.Header is string header && header.Replace("_", "") == label);
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(label, doc.Hist[doc.HI].Name);
        Assert.Equal(SD.Color.Red.ToArgb(), bottom.Bmp.GetPixel(0, 0).ToArgb());
        Assert.Equal(0, doc.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.Equal(Ink, doc.Active.Bmp.GetPixel(horizontal ? doc.W - 1 : 0, horizontal ? 0 : doc.H - 1).ToArgb());
        Assert.Equal(originalMask, doc.Mask);

        doc.Undo();
        Assert.Equal(history, doc.HI);
        Assert.Equal(Ink, doc.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.Equal(originalMask, doc.Mask);
    }
}
