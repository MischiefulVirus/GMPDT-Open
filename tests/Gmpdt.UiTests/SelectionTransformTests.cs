// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class SelectionTransformTests
{
    private const int Ink = unchecked((int)0xffd22834);
    private const int X = 180, Y = 150, Size = 60, Dx = 90, Dy = 40;

    private sealed class Session : IDisposable
    {
        internal readonly MainWindow Window = new();
        internal DocumentView View { get; }
        internal Document Doc => View.Document;

        internal Session(byte coverage = 255)
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View");
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            var mask = new byte[Doc.W * Doc.H];
            var pixels = new int[mask.Length];
            for (int y = Y; y < Y + Size; y++)
                for (int x = X; x < X + Size; x++)
                {
                    int i = y * Doc.W + x;
                    pixels[i] = Ink;
                    mask[i] = coverage;
                }
            Px.Set(Doc.Active.Bmp, pixels);
            Doc.SetSelection(mask, SelMode.Replace);
            Doc.Commit("Fixture");
            Doc.MarkSaved();
            View.Focus();
        }

        internal int AlphaAt(int x, int y) => Doc.Active.Bmp.GetPixel(x, y).A;
        internal void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Drag(int x, int y, int dx, int dy, bool copy = false)
        {
            var r = View.ImageRect;
            var start = View.TranslatePoint(new Point(r.X + x * View.Zoom, r.Y + y * View.Zoom), Window)!.Value;
            var end = View.TranslatePoint(new Point(r.X + (x + dx) * View.Zoom, r.Y + (y + dy) * View.Zoom), Window)!.Value;
            var keys = copy ? RawInputModifiers.Control : RawInputModifiers.None;
            Window.MouseDown(start, MouseButton.Left, keys);
            Window.MouseMove(end, keys | RawInputModifiers.LeftMouseButton);
            Window.MouseUp(end, MouseButton.Left, keys);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            var args = JsonSerializer.SerializeToElement(new { index = 0, discard = true });
            Window.ExecuteAutomation("close_tab", args);
            if (Window.IsVisible) Window.Close();
        }
    }

    [AvaloniaFact]
    public void Move_Pixels_Previews_Without_Mutating_Document_Then_Commits_Once()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        Assert.Equal("Move Selected Pixels", s.Window.FindControl<TextBlock>("CurrentTool").Text);
        var mask = s.Doc.Mask;
        int history = s.Doc.HI;
        s.Drag(X + 25, Y + 25, Dx, Dy);
        Assert.True(s.Window.HasSelectionTransform);
        Assert.Same(mask, s.Doc.Mask);
        Assert.False(s.Doc.Dirty);
        Assert.Equal(history, s.Doc.HI);
        Assert.Equal(255, s.AlphaAt(X + 25, Y + 25));
        Assert.Equal(0, s.AlphaAt(X + 25 + Dx, Y + 25 + Dy));

        s.Key(PhysicalKey.Enter);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Transform Selected Pixels", s.Doc.Hist[s.Doc.HI].Name);
        Assert.Equal(0, s.AlphaAt(X + 25, Y + 25));
        Assert.Equal(255, s.AlphaAt(X + 25 + Dx, Y + 25 + Dy));
        Assert.Equal(255, s.Doc.Mask[(Y + 25 + Dy) * s.Doc.W + X + 25 + Dx]);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, s.Doc.HI);
        Assert.Equal(255, s.AlphaAt(X + 25, Y + 25));
    }

    [AvaloniaFact]
    public void Ctrl_Move_Duplicates_Selection_Coverage_And_Keeps_Source()
    {
        using var s = new Session(128);
        s.Key(PhysicalKey.M);
        s.Drag(X + 25, Y + 25, Dx, Dy, copy: true);
        s.Key(PhysicalKey.Enter);
        Assert.Equal("Transform Copy of Selected Pixels", s.Doc.Hist[s.Doc.HI].Name);
        Assert.Equal(255, s.AlphaAt(X + 25, Y + 25));
        Assert.InRange(s.AlphaAt(X + 25 + Dx, Y + 25 + Dy), 127, 129);
        Assert.Equal(128, s.Doc.Mask[(Y + 25 + Dy) * s.Doc.W + X + 25 + Dx]);
    }

    [AvaloniaFact]
    public void Move_Selection_Cancels_Cleanly_And_Changes_Only_Mask_On_Finish()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        s.Key(PhysicalKey.M);
        Assert.Equal("Move Selection", s.Window.FindControl<TextBlock>("CurrentTool").Text);
        var pixels = Px.Get(s.Doc.Active.Bmp);
        var mask = s.Doc.Mask;
        int history = s.Doc.HI;

        s.Drag(X + 25, Y + 25, Dx, Dy);
        Assert.True(s.Window.HasSelectionTransform);
        Assert.Same(mask, s.Doc.Mask);
        s.Key(PhysicalKey.Escape);
        Assert.False(s.Window.HasSelectionTransform);
        Assert.Same(mask, s.Doc.Mask);
        Assert.Equal(history, s.Doc.HI);
        Assert.False(s.Doc.Dirty);

        s.Drag(X + 25, Y + 25, Dx, Dy);
        s.Key(PhysicalKey.Enter);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Transform Selection", s.Doc.Hist[s.Doc.HI].Name);
        Assert.Equal(0, s.Doc.Mask[(Y + 25) * s.Doc.W + X + 25]);
        Assert.Equal(255, s.Doc.Mask[(Y + 25 + Dy) * s.Doc.W + X + 25 + Dx]);
        Assert.True(pixels.SequenceEqual(Px.Get(s.Doc.Active.Bmp)));
        Assert.False(s.Doc.Dirty);
    }
    [AvaloniaFact]
    public void Moving_Then_Resizing_A_Selection_Uses_The_Original_Corner_Handles()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        s.Key(PhysicalKey.M);
        var original = s.Doc.Mask;
        s.Drag(X + 25, Y + 25, Dx, Dy);
        Assert.True(s.Window.HasSelectionTransform);
        s.Drag(X + Dx + Size, Y + Dy + Size, 30, 20);
        Assert.Same(original, s.Doc.Mask);
        s.Key(PhysicalKey.Enter);
        Assert.Equal(255, s.Doc.Mask[(Y + Dy + Size + 10) * s.Doc.W + X + Dx + Size + 20]);
        Assert.Equal(0, s.Doc.Mask[(Y + Dy + Size + 25) * s.Doc.W + X + Dx + Size + 35]);
        Assert.False(s.Doc.Dirty);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Horizontal_Flip_Commits_When_Bounds_Return_To_Their_Starting_Position(bool movePixels)
    {
        using var s = new Session();
        const int sourceX = X + 14, flippedX = X + Size - 15, y = Y + 20;
        const int stripe = unchecked((int)0xff268624);
        if (movePixels)
            s.Doc.Active.Bmp.SetPixel(sourceX, y, SD.Color.FromArgb(stripe));
        else
        {
            var mask = (byte[])s.Doc.Mask.Clone();
            mask[y * s.Doc.W + sourceX] = 128;
            s.Doc.SetSelection(mask, SelMode.Replace);
        }
        s.Doc.Commit("Asymmetric Fixture", pixels: movePixels, selectionOnly: !movePixels);
        s.Doc.MarkSaved();
        var bounds = s.Doc.SelBounds();
        int history = s.Doc.HI;

        s.Key(PhysicalKey.M);
        if (!movePixels) s.Key(PhysicalKey.M);
        s.Drag(X + Size / 2, Y + Size / 2, 0, 0);
        s.Drag(X + Size, Y, -2 * Size, 0);
        s.Drag(X - Size / 2, Y + Size / 2, Size, 0);
        Assert.True(s.Window.HasSelectionTransform);
        Assert.Equal(history, s.Doc.HI);
        s.Key(PhysicalKey.Enter);

        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal(bounds, s.Doc.SelBounds());
        if (movePixels)
        {
            Assert.Equal(stripe, s.Doc.Active.Bmp.GetPixel(flippedX, y).ToArgb());
            Assert.Equal(Ink, s.Doc.Active.Bmp.GetPixel(sourceX, y).ToArgb());
        }
        else
        {
            Assert.Equal(128, s.Doc.Mask[y * s.Doc.W + flippedX]);
            Assert.Equal(255, s.Doc.Mask[y * s.Doc.W + sourceX]);
            Assert.False(s.Doc.Dirty);
        }
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, s.Doc.HI);
        if (movePixels)
            Assert.Equal(stripe, s.Doc.Active.Bmp.GetPixel(sourceX, y).ToArgb());
        else
            Assert.Equal(128, s.Doc.Mask[y * s.Doc.W + sourceX]);
    }

    [AvaloniaFact]
    public void Resizing_From_Inside_A_Handle_Does_Not_Jump_To_The_Pointer()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        s.Key(PhysicalKey.M);
        s.Drag(X + Size / 2, Y + Size / 2, 0, 0);
        s.Drag(X + Size - 4, Y + Size - 4, 5, 3);
        s.Key(PhysicalKey.Enter);
        Assert.Equal(new SD.Rectangle(X, Y, Size + 5, Size + 3), s.Doc.SelBounds());
    }
}
