// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace Gmpdt.UiTests;

public sealed class BrushLabPenInputTests
{
    private sealed class PadSession : IDisposable
    {
        internal const int Width = 144, Height = 112;
        internal readonly BrushLabSurface Pad = new(Width, Height, interactive: true);
        internal readonly Window Window = new() { Width = Width, Height = Height };

        internal PadSession()
        {
            Window.Content = Pad;
            Pad.Configure(new BrushPreset("Pressure fixture", Stabilization: 0), new(true, false, 1), 24, 100);
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
        }

        internal Point At(int x, int y) => Pad.TranslatePoint(
            new Point(x * Pad.Bounds.Width / Width, y * Pad.Bounds.Height / Height), Window)!.Value;

        internal static PointerPointProperties Properties(PointerUpdateKind kind, float pressure, bool down) =>
            new(down ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None, kind, 0, pressure, 0, 0);

        internal void Press(Pointer pen, Point position) => Pad.RaiseEvent(new PointerPressedEventArgs(
            Pad, pen, Window, position, 10, Properties(PointerUpdateKind.LeftButtonPressed, .16f, true), KeyModifiers.None));

        internal void Move(Pointer pen, Point position, ulong time, float pressure, params (Point Position, float Pressure)[] history)
        {
            var properties = Properties(PointerUpdateKind.Other, pressure, true);
            if (history.Length == 0)
            {
                Pad.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, Pad, pen, Window, position,
                    time, properties, KeyModifiers.None));
                return;
            }

            Pad.RaiseEvent(SyntheticPenMove.Coalesced(Pad, pen, Window, position, time, properties, history));
        }

        internal void Release(Pointer pen, Point position, bool barrel = false) => Pad.RaiseEvent(
            new PointerReleasedEventArgs(Pad, pen, Window, position, barrel ? 15UL : 50UL,
                Properties(barrel ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased, 0, barrel),
                KeyModifiers.None, barrel ? MouseButton.Right : MouseButton.Left));

        public void Dispose() { Window.Close(); Pad.Dispose(); }
    }

    [AvaloniaFact]
    public void CoalescedPressurePeakAndCornersMatchIndividuallyDeliveredPoints()
    {
        using var session = new PadSession();
        int[] Draw(bool coalesced)
        {
            session.Pad.Clear();
            using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, true);
            var a = session.At(18, 84);
            var b = session.At(50, 28);
            var c = session.At(84, 28);
            var d = session.At(118, 84);
            session.Press(pen, a);
            if (coalesced)
                session.Move(pen, d, 40, .16f, (b, 1f), (c, 1f));
            else
            {
                session.Move(pen, b, 20, 1);
                session.Move(pen, c, 30, 1);
                session.Move(pen, d, 40, .16f);
            }
            session.Release(pen, d);
            return session.Pad.ReadPixels();
        }

        var split = Draw(false);
        var batched = Draw(true);
        Assert.Equal(split, batched);
        Assert.True((batched[21 * PadSession.Width + 67] >>> 24) > 0); // thick section away from center
        Assert.Equal(0, batched[84 * PadSession.Width + 67] >>> 24); // no shortcut between endpoints
    }

    [AvaloniaFact]
    public void BarrelReleaseDoesNotEndTipStrokeAndTipLiftStopsPainting()
    {
        using var session = new PadSession();
        using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, true);
        session.Press(pen, session.At(16, 50));
        session.Release(pen, session.At(16, 50), barrel: true);
        Assert.Same(session.Pad, pen.Captured);
        session.Move(pen, session.At(96, 50), 30, 1);
        session.Release(pen, session.At(96, 50));
        Assert.Null(pen.Captured);
        var finished = session.Pad.ReadPixels();
        Assert.True((finished[50 * PadSession.Width + 80] >>> 24) > 0);
        session.Move(pen, session.At(96, 90), 60, 1);
        Assert.Equal(finished, session.Pad.ReadPixels());
    }
}
