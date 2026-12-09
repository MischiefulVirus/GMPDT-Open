// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public class WorkspaceCommandParityTests
{
    [AvaloniaFact]
    public void ViewShortcutsMatchWindowsAndKeepHistoryClean()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            view.Focus();
            using (window.CaptureRenderedFrame()) { }
            int history = view.Document.HI;

            view.ZoomAt(new Point(250, 200), 2.5);
            window.KeyPressQwerty(PhysicalKey.Digit0, RawInputModifiers.Control);
            Assert.Equal(1, view.Zoom);
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Assert.Equal(Math.Min((view.Bounds.Width - 60) / view.Document.W,
                (view.Bounds.Height - 60) / view.Document.H), view.Zoom, 4);

            var panels = window.FindControl<MenuItem>("WorkspacePanelsMenu")!;
            Assert.True(panels.IsChecked);
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            Assert.False(panels.IsChecked);
            Assert.False(window.StudioToolsVisible);
            Assert.False(window.StudioInspectorVisible);
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            Assert.True(panels.IsChecked);
            Assert.True(window.StudioToolsVisible);
            Assert.True(window.StudioInspectorVisible);

            Assert.Equal(history, view.Document.HI);
            Assert.False(view.Document.Dirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PixelGridAffectsOnlyHighZoomCanvasAndTogglesOff()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            view.Focus();
            using (window.CaptureRenderedFrame()) { }
            var grid = window.FindControl<MenuItem>("PixelGridMenu")!;
            Assert.False(grid.IsChecked);

            // Sample the same visible image-space pixel boundary before/after on a white canvas.
            view.RestoreViewport((4, 10, 10));
            var off = ReadPixel(window, view, 4, 4.5);
            window.KeyPressQwerty(PhysicalKey.Backquote, RawInputModifiers.Control);
            Assert.True(grid.IsChecked);
            Assert.True(view.ShowPixelGrid);
            Assert.Equal(off, ReadPixel(window, view, 4, 4.5));

            view.RestoreViewport((8, 10, 10));
            var on = ReadPixel(window, view, 4, 4.5);
            window.KeyPressQwerty(PhysicalKey.Backquote, RawInputModifiers.Control);
            Assert.False(grid.IsChecked);
            Assert.True(on.Red < ReadPixel(window, view, 4, 4.5).Red);
            Assert.False(view.Document.Dirty);
        }
        finally { window.Close(); }
    }

    private static SKColor ReadPixel(Window window, DocumentView view, double x, double y)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        using var png = new MemoryStream();
        frame.Save(png);
        png.Position = 0;
        using var bitmap = SKBitmap.Decode(png);
        var screen = view.TranslatePoint(new Point(view.PanX + x * view.Zoom, view.PanY + y * view.Zoom), window)!.Value;
        return bitmap.GetPixel((int)Math.Round(screen.X), (int)Math.Round(screen.Y));
    }
}
