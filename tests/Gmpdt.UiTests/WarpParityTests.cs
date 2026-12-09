// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class WarpParityTests
{
    private const int Ink = unchecked((int)0xffd22834);
    private const int X = 180, Y = 150, Size = 60;

    private sealed class Session : IDisposable
    {
        internal readonly MainWindow Window = new();
        internal DocumentView View { get; }
        internal Document Doc => View.Document;

        internal Session(bool select = false)
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View");
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();

            var pixels = Px.Get(Doc.Active.Bmp);
            for (int y = Y; y < Y + Size; y++)
                for (int x = X; x < X + Size; x++)
                    pixels[y * Doc.W + x] = Ink;
            Px.Set(Doc.Active.Bmp, pixels);
            if (select)
            {
                var mask = new byte[Doc.W * Doc.H];
                for (int y = Y; y < Y + Size; y++)
                    for (int x = X; x < X + Size; x++)
                        mask[y * Doc.W + x] = 255;
                Doc.SetSelection(mask, SelMode.Replace);
            }
            Doc.Commit("Fixture");
            Doc.MarkSaved();
            View.Focus();
        }

        internal int AlphaAt(int x, int y) => Doc.Active.Bmp.GetPixel(x, y).A;

        public void Dispose()
        {
            Window.CancelWarp();
            if (Window.IsVisible) Window.Close();
        }
    }

    [AvaloniaFact]
    public void Mesh_Warp_Draft_Does_Not_Mutate_And_Cancel_Discards()
    {
        using var s = new Session();
        int history = s.Doc.HI;
        var original = s.Doc.Active.Bmp;
        var before = Px.Get(original);

        s.Window.StartWarp(false);
        var warp = s.Window.WarpEdit;
        Assert.NotNull(warp);
        Assert.True(s.Window.HasWarp);
        Assert.Equal(3, warp.Grid);
        Assert.Equal(9, warp.Knots.Length);
        Assert.Equal(400f, warp.Knots[4].X, 3);
        Assert.Equal(300f, warp.Knots[4].Y, 3);

        Assert.True(s.Window.WarpPress(new SD.PointF(0, 0)));
        s.Window.WarpMove(new SD.PointF(60, 40));
        s.Window.WarpRelease(new SD.PointF(60, 40));
        Assert.Equal(60f, warp.Knots[0].X, 3);
        Assert.Equal(40f, warp.Knots[0].Y, 3);

        Assert.True(s.Window.HasWarp);
        Assert.Same(original, s.Doc.Active.Bmp);
        Assert.Equal(history, s.Doc.HI);
        Assert.False(s.Doc.Dirty);
        Assert.True(before.SequenceEqual(Px.Get(s.Doc.Active.Bmp)));

        s.Window.CancelWarp();
        Assert.False(s.Window.HasWarp);
        Assert.Same(original, s.Doc.Active.Bmp);
        Assert.Equal(history, s.Doc.HI);
        Assert.True(before.SequenceEqual(Px.Get(s.Doc.Active.Bmp)));
    }

    [AvaloniaFact]
    public void Mesh_Warp_Commit_Replaces_Layer_With_Transparent_Raster_Then_Undo_Restores()
    {
        // A live selection must not clip the replacement: warp always replaces the layer.
        using var s = new Session(select: true);
        int history = s.Doc.HI;
        var before = Px.Get(s.Doc.Active.Bmp);
        Assert.Equal(255, s.AlphaAt(5, 5));

        s.Window.StartWarp(false);
        Assert.True(s.Window.WarpPress(new SD.PointF(0, 0)));
        s.Window.WarpMove(new SD.PointF(120, 90));
        s.Window.WarpRelease(new SD.PointF(120, 90));
        Assert.Equal(255, s.AlphaAt(5, 5)); // draft leaves the committed pixels alone

        Assert.True(s.Window.FinishWarp());
        Assert.False(s.Window.HasWarp);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Mesh Warp", s.Doc.Hist[s.Doc.HI].Name);
        Assert.True(s.Doc.Dirty);
        // The corner moved inward, so the old top-left area is uncovered/transparent even
        // though it was outside the selection.
        Assert.Equal(0, s.AlphaAt(5, 5));
        Assert.False(before.SequenceEqual(Px.Get(s.Doc.Active.Bmp)));

        s.Doc.Undo();
        Assert.Equal(history, s.Doc.HI);
        Assert.Equal(255, s.AlphaAt(5, 5));
        Assert.True(before.SequenceEqual(Px.Get(s.Doc.Active.Bmp)));
    }

    [AvaloniaFact]
    public void Mesh_Warp_Drags_Interior_Knot_Without_Moving_Others()
    {
        using var s = new Session();
        s.Window.StartWarp(false);
        var warp = s.Window.WarpEdit;
        var before = warp.Knots.ToArray();

        Assert.True(s.Window.WarpPress(new SD.PointF(400, 300)));
        s.Window.WarpMove(new SD.PointF(430, 330));
        s.Window.WarpRelease(new SD.PointF(430, 330));

        Assert.Equal(430f, warp.Knots[4].X, 3);
        Assert.Equal(330f, warp.Knots[4].Y, 3);
        for (int i = 0; i < warp.Knots.Length; i++)
            if (i != 4) Assert.Equal(before[i], warp.Knots[i]);
        s.Window.CancelWarp();
    }

    [AvaloniaFact]
    public void Mesh_Warp_Group_Move_Shifts_All_Knots()
    {
        using var s = new Session();
        s.Window.StartWarp(false);
        var warp = s.Window.WarpEdit;
        var start = warp.Knots.ToArray();

        // Away from every knot but inside the grid bounds -> whole-group move.
        Assert.True(s.Window.WarpPress(new SD.PointF(650, 450)));
        s.Window.WarpMove(new SD.PointF(675, 465));
        s.Window.WarpRelease(new SD.PointF(675, 465));

        for (int i = 0; i < warp.Knots.Length; i++)
        {
            Assert.Equal(start[i].X + 25, warp.Knots[i].X, 3);
            Assert.Equal(start[i].Y + 15, warp.Knots[i].Y, 3);
        }
        s.Window.CancelWarp();
    }

    [AvaloniaFact]
    public void Perspective_Warp_Uses_Four_Corners_And_Nudges_The_Group()
    {
        using var s = new Session();
        int history = s.Doc.HI;
        s.Window.StartWarp(true);
        var warp = s.Window.WarpEdit;
        Assert.Equal(2, warp.Grid);
        Assert.Equal(4, warp.Knots.Length);
        Assert.Equal(800f, warp.Knots[1].X, 3);

        Assert.True(s.Window.WarpPress(new SD.PointF(0, 0)));
        s.Window.WarpMove(new SD.PointF(50, 20));
        s.Window.WarpRelease(new SD.PointF(50, 20));
        Assert.Equal(50f, warp.Knots[0].X, 3);

        Assert.True(s.Window.NudgeWarp(KeyModifiers.Control, Key.Right));
        Assert.Equal(60f, warp.Knots[0].X, 3);
        Assert.Equal(810f, warp.Knots[1].X, 3); // Ctrl nudges every knot
        Assert.True(s.Window.NudgeWarp(KeyModifiers.None, Key.Down));
        Assert.Equal(21f, warp.Knots[0].Y, 3);  // 1px step with no modifier
        Assert.False(s.Window.NudgeWarp(KeyModifiers.Alt, Key.Right));
        Assert.False(s.Window.NudgeWarp(KeyModifiers.Shift, Key.Right));

        Assert.True(s.Window.FinishWarp());
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Perspective Warp", s.Doc.Hist[s.Doc.HI].Name);
        s.Doc.Undo();
        Assert.Equal(history, s.Doc.HI);
    }

    [AvaloniaFact]
    public void Warp_Finish_Without_Movement_Records_No_History()
    {
        using var s = new Session();
        int history = s.Doc.HI;
        s.Window.StartWarp(false);
        Assert.True(s.Window.HasWarp);
        Assert.True(s.Window.FinishWarp());
        Assert.False(s.Window.HasWarp);
        Assert.Equal(history, s.Doc.HI);
        Assert.False(s.Doc.Dirty);
    }

    [AvaloniaFact]
    public void Starting_Another_Warp_Finishes_The_Pending_One()
    {
        using var s = new Session();
        int history = s.Doc.HI;
        s.Window.StartWarp(false);
        Assert.True(s.Window.WarpPress(new SD.PointF(0, 0)));
        s.Window.WarpMove(new SD.PointF(40, 30));
        s.Window.WarpRelease(new SD.PointF(40, 30));

        s.Window.StartWarp(true);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Mesh Warp", s.Doc.Hist[s.Doc.HI].Name);
        Assert.True(s.Window.HasWarp);
        Assert.Equal(2, s.Window.WarpEdit.Grid);
        s.Window.CancelWarp();
    }

    [AvaloniaFact]
    public void Warp_Rejects_Adjustment_Layer()
    {
        using var s = new Session();
        s.Doc.Active.Settings = s.Doc.Active.Settings with
        {
            Adjustment = new LiveAdjustment("Test", Array.Empty<double>()),
        };
        s.Window.StartWarp(false);
        Assert.False(s.Window.HasWarp);
    }
}
