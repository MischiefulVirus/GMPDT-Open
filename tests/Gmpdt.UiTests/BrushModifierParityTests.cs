// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BrushModifierParityTests
{
    [AvaloniaTheory]
    [InlineData(PhysicalKey.B, "Paintbrush")]
    [InlineData(PhysicalKey.P, "Pencil")]
    public void AltClickSamplesWithoutSwitchingToolsOrPainting(PhysicalKey key, string tool)
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = Prepare(window, key);
            var doc = view.Document;
            int history = doc.HI;
            var swatch = window.FindControl<Button>("PrimarySwatch")!;
            Assert.NotEqual(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(swatch.Background).Color);
            var point = CanvasPoint(window, view);
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.Alt);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.Alt);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(swatch.Background).Color);
            Assert.Equal(tool, window.FindControl<TextBlock>("CurrentTool")!.Text);
            Assert.Equal(history, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AltRightDragResizesOnlyTheBrushAndEscapeRestoresTheOriginalSize()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = Prepare(window, PhysicalKey.B);
            var size = window.FindControl<NumericUpDown>("BrushSize")!;
            size.Value = 24m;
            int history = view.Document.HI;
            var start = CanvasPoint(window, view);
            var end = start + new Vector(32, 0);

            window.MouseDown(start, MouseButton.Right);
            window.MouseMove(end, RawInputModifiers.RightMouseButton);
            window.MouseUp(end, MouseButton.Right);
            Assert.Equal(24m, size.Value);

            window.MouseDown(start, MouseButton.Right, RawInputModifiers.Alt);
            window.MouseMove(end, RawInputModifiers.Alt | RawInputModifiers.RightMouseButton);
            Assert.Equal(40m, size.Value);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.Alt);
            window.MouseUp(end, MouseButton.Right, RawInputModifiers.Alt);
            Assert.Equal(24m, size.Value);

            window.MouseDown(start, MouseButton.Right, RawInputModifiers.Alt);
            window.MouseMove(end, RawInputModifiers.Alt | RawInputModifiers.RightMouseButton);
            // The gesture remains captured even when Alt is released first.
            window.MouseUp(end, MouseButton.Right);
            Assert.Equal(40m, size.Value);
            Assert.Equal("Paintbrush", window.FindControl<TextBlock>("CurrentTool")!.Text);
            Assert.Equal(history, view.Document.HI);
            Assert.False(view.Document.Dirty);
        }
        finally { window.Close(); }
    }

    private static DocumentView Prepare(MainWindow window, PhysicalKey key)
    {
        Dispatcher.UIThread.RunJobs();
        using var _ = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        var view = window.FindControl<DocumentView>("View")!;
        view.Focus();
        window.KeyPressQwerty(key, RawInputModifiers.None);
        return view;
    }

    private static Point CanvasPoint(Window window, DocumentView view) =>
        view.TranslatePoint(new Point(view.PanX + 160 * view.Zoom, view.PanY + 100 * view.Zoom), window)!.Value;
}
