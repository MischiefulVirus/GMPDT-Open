// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Pointer = Avalonia.Input.Pointer;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class LayerMaskPenSampleTests
{
    [AvaloniaFact]
    public void CoalescedMaskPenPointsFollowTheCornerAndKeepThePressureOfEachLeg()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            window.FindControl<MenuItem>("AddLayerMaskMenu")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            window.FindControl<NumericUpDown>("BrushSize")!.Value = 12;
            typeof(MainWindow).GetField("penPressureSettings", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, new PenPressureSettings(false, true, 1));
            view.Fit();
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
            Point At(int x, int y) => view.TranslatePoint(new Point(view.ImageRect.X + (x + .5) * view.Zoom,
                view.ImageRect.Y + (y + .5) * view.Zoom), window)!.Value;
            var corner = At(300, 330);
            var end = At(380, 330);
            using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, isPrimary: true);
            var down = RawInputModifiers.LeftMouseButton;
            int before = doc.HI;
            view.RaiseEvent(new PointerPressedEventArgs(view, pen, window, At(300, 250), 10,
                new PointerPointProperties(down, PointerUpdateKind.LeftButtonPressed, 0, .25f, 0, 0), KeyModifiers.None));

            view.RaiseEvent(SyntheticPenMove.Coalesced(view, pen, window, end, 20,
                new PointerPointProperties(down, PointerUpdateKind.Other, 0, 1, 0, 0), (corner, .25f)));
            view.RaiseEvent(new PointerReleasedEventArgs(view, pen, window, end, 30,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased, 0, 0, 0, 0),
                KeyModifiers.None, MouseButton.Left));

            byte AtPixel(int x, int y) => doc.Active.RasterMask[y * doc.W + x];
            Assert.InRange(AtPixel(300, 290), (byte)180, (byte)205); // low-pressure leg
            Assert.Equal((byte)0, AtPixel(345, 330));                 // full-pressure leg
            Assert.Equal((byte)255, AtPixel(340, 290));               // no diagonal shortcut
            Assert.Equal(before + 1, doc.HI);
            doc.Undo();
            Assert.Equal((byte)255, AtPixel(300, 290));
            Assert.Equal((byte)255, AtPixel(345, 330));
        }
        finally
        {
            doc.MarkSaved();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
