// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class ReferenceImageTests
{
    [AvaloniaFact]
    public async Task ReferenceBoard_switches_images_preserves_view_and_samples_transformed_original_pixels()
    {
        var owner = new MainWindow();
        owner.Show();
        var document = owner.FindControl<DocumentView>("View").Document;
        int history = document.HI;
        var folder = Directory.CreateTempSubdirectory("gmpdt-reference-");
        string firstPath = Path.Combine(folder.FullName, "first reference.png");
        string secondPath = Path.Combine(folder.FullName, "second reference.png");
        string invalidPath = Path.Combine(folder.FullName, "broken reference.png");
        try
        {
            WriteImage(firstPath, 12, 7, SD.Color.Red);
            WriteImage(secondPath, 9, 13, SD.Color.Blue);
            File.WriteAllText(invalidPath, "not an image");

            await owner.ShowReferenceImageAsync(firstPath);
            var board = Assert.Single(owner.OwnedWindows);
            Assert.Equal("Reference Board • first reference.png", board.Title);
            Assert.True(board.IsVisible);
            Assert.True(board.Topmost);
            Assert.False(board.ShowInTaskbar);
            Assert.True(owner.IsEnabled);
            using (board.CaptureRenderedFrame()) { }
            var view = board.GetVisualDescendants().OfType<StudioImageViewport>().Single();
            var picker = board.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "ReferencePicker");
            Assert.Equal(new PixelSize(12, 7), view.Preview.PixelSize);
            Click(board, "Zoom in");
            Click(board, "Rotate");
            Click(board, "Mirror");
            var camera = view.ViewCamera;

            await Assert.ThrowsAsync<InvalidDataException>(() => owner.ShowReferenceImageAsync(invalidPath));
            Assert.Same(board, Assert.Single(owner.OwnedWindows));
            Assert.Equal(camera, view.ViewCamera);

            await owner.ShowReferenceImageAsync(secondPath);
            Assert.Same(board, Assert.Single(owner.OwnedWindows));
            Assert.Equal(2, picker.Items.Count);
            Assert.Equal("Reference Board • second reference.png", board.Title);
            Assert.Equal(new PixelSize(9, 13), view.Preview.PixelSize);
            picker.SelectedIndex = 0;
            Assert.Equal(new PixelSize(12, 7), view.Preview.PixelSize);
            Assert.Equal(camera, view.ViewCamera);
            await owner.ShowReferenceImageAsync(firstPath);
            Assert.Equal(2, picker.Items.Count);

            var colorToggle = board.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Pick color"));
            colorToggle.IsChecked = true;
            using (board.CaptureRenderedFrame()) { }
            var target = view.TranslatePoint(view.ImageTransform().Transform(new Point(6.5, 3.5)), board)!.Value;
            board.MouseDown(target, MouseButton.Left);
            board.MouseUp(target, MouseButton.Left);
            Assert.Equal(unchecked((uint)SD.Color.Red.ToArgb()), owner.PrimaryArgb);
            Assert.Same(document, owner.FindControl<DocumentView>("View").Document);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);

            Click(board, "Remove");
            Assert.Single(picker.Items);
            Assert.Equal(new PixelSize(9, 13), view.Preview.PixelSize);
            owner.Close();
            Assert.False(board.IsVisible);
            Assert.Null(view.Preview);
        }
        finally
        {
            if (owner.IsVisible) owner.Close();
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void Navigator_preview_follows_edits_and_has_its_own_camera_without_mutating_history()
    {
        var owner = new MainWindow();
        owner.Show();
        var mainView = owner.FindControl<DocumentView>("View");
        var document = mainView.Document;
        try
        {
            using (owner.CaptureRenderedFrame()) { }
            var menu = owner.GetLogicalDescendants().OfType<MenuItem>().Single(m => AutomationProperties.GetName(m) == "Navigator");
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var window = Assert.Single(owner.OwnedWindows);
            using (window.CaptureRenderedFrame()) { }
            var view = window.GetVisualDescendants().OfType<StudioImageViewport>().Single();
            Assert.Equal(new PixelSize(document.W, document.H), view.Preview.PixelSize);
            Assert.Equal(document.Active.Bmp.GetPixel(15, 18).ToArgb(), ReadPixel(view, 15, 18));
            double editorZoom = mainView.Zoom;
            Click(window, "Zoom in");
            Click(window, "Rotate");
            Click(window, "Mirror");
            var camera = view.ViewCamera;
            Assert.Equal(editorZoom, mainView.Zoom);

            document.Active.Bmp.SetPixel(15, 18, SD.Color.Lime);
            document.Touch();
            document.Commit("Test artwork");
            owner.SyncNavigator();
            Assert.Equal(SD.Color.Lime.ToArgb(), ReadPixel(view, 15, 18));
            Assert.Equal(camera, view.ViewCamera);
            int history = document.HI;

            Click(window, "Fit");
            var locate = window.GetVisualDescendants().OfType<CheckBox>().Single(b => Equals(b.Content, "Recenter editor"));
            locate.IsChecked = true;
            using (window.CaptureRenderedFrame()) { }
            var target = view.TranslatePoint(view.ImageTransform().Transform(new Point(408.5, 305.5)), window)!.Value;
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
            Assert.Equal(editorZoom, mainView.Zoom);
            Assert.Equal(mainView.Bounds.Width / 2 - 408.5 * editorZoom, mainView.PanX, 5);
            Assert.Equal(mainView.Bounds.Height / 2 - 305.5 * editorZoom, mainView.PanY, 5);
            Assert.Equal(history, document.HI);
            Assert.Equal(SD.Color.Lime.ToArgb(), document.Active.Bmp.GetPixel(15, 18).ToArgb());
            window.Close();
            Assert.Null(view.Preview);
        }
        finally
        {
            document.MarkSaved();
            if (owner.IsVisible) owner.Close();
        }
    }

    private static int ReadPixel(StudioImageViewport view, int x, int y)
    {
        using var frame = Assert.IsType<WriteableBitmap>(view.Preview).Lock();
        return Marshal.ReadInt32(frame.Address, y * frame.RowBytes + x * 4);
    }

    private static void Click(Window owner, string label) =>
        owner.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void WriteImage(string path, int width, int height, SD.Color color)
    {
        using var bitmap = Px.Make(width, height);
        using (var graphics = SD.Graphics.FromImage(bitmap)) graphics.Clear(color);
        DocumentIo.Export(bitmap, path);
    }
}
