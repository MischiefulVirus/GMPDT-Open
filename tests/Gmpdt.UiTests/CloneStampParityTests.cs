// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CloneStampParityTests
{
    [AvaloniaFact]
    public void CloneStamp_ControlSamplesWithoutEditing_ThenClonesThroughSelectionInOneUndo()
    {
        using var session = new Session();
        var doc = session.Doc;
        var mask = new byte[doc.W * doc.H];
        mask[50 * doc.W + 81] = 255;
        mask[50 * doc.W + 85] = 128;
        mask[50 * doc.W + 91] = 255;
        doc.Mask = mask;
        doc.Commit("Fixture", selectionOnly: true);
        doc.MarkSaved();
        int history = doc.HI;
        session.ChooseCloneStamp();

        session.Click(81, 50);
        Assert.Equal(history, doc.HI); // no source yet
        session.Click(30, 50, true);
        Assert.Equal(history, doc.HI);
        Assert.False(doc.Dirty);
        Assert.NotNull(session.Window.CloneStampSource);
        Assert.InRange(session.Window.CloneStampSource.Value.X, 29.9f, 30.6f);
        Assert.InRange(session.Window.CloneStampSource.Value.Y, 49.9f, 50.6f);

        session.Drag(81, 91, 50);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal("Clone Stamp", doc.Hist[doc.HI].Name);
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(81, 50).ToArgb());
        Assert.Equal(Px.Lerp(SD.Color.White.ToArgb(), SD.Color.Red.ToArgb(), 128),
            doc.Active.Bmp.GetPixel(85, 50).ToArgb());
        Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(87, 50).ToArgb());
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(91, 50).ToArgb());

        doc.Undo();
        Assert.False(doc.Dirty);
        Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(81, 50).ToArgb());
        Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(91, 50).ToArgb());
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(30, 50).ToArgb());
    }

    [AvaloniaFact]
    public void CloneStamp_UsesImmutableSourceForOverlap_AndResamplesAtEachNewStroke()
    {
        using var session = new Session();
        var doc = session.Doc;
        // Source overlaps destination: after the first dab, pixels at x=34 and x=35
        // are red on the canvas but must remain blue in the active stroke's snapshot.
        using (var g = SD.Graphics.FromImage(doc.Active.Bmp))
        {
            using var ink = new SD.SolidBrush(SD.Color.Blue);
            g.FillRectangle(ink, 34, 47, 4, 7);
        }
        doc.Touch();
        doc.Commit("Fixture");
        doc.MarkSaved();
        session.ChooseCloneStamp();
        session.Click(30, 50, true);
        session.Drag(34, 40, 50);
        Assert.Equal(SD.Color.Blue.ToArgb(), doc.Active.Bmp.GetPixel(40, 50).ToArgb());

        // The same bookmarked source snaps back to the new down point.
        session.Click(90, 50, button: MouseButton.Right);
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(90, 50).ToArgb());
    }

    [AvaloniaFact]
    public void CloneStamp_AlphaLockPreservesTheDestinationAlpha()
    {
        using var session = new Session();
        var doc = session.Doc;
        doc.Active.Bmp.SetPixel(81, 50, SD.Color.FromArgb(70, 0, 0, 255));
        doc.Active.Settings = doc.Active.Settings with { AlphaLock = true };
        doc.Touch();
        doc.Commit("Fixture", preserveLayerAlpha: false);
        doc.MarkSaved();

        session.ChooseCloneStamp();
        session.Click(30, 50, true);
        session.Click(81, 50);
        Assert.Equal(70, doc.Active.Bmp.GetPixel(81, 50).A);
        Assert.Equal(255, doc.Active.Bmp.GetPixel(81, 50).R);
    }

    [Fact]
    public void CloneStamp_SourceOutsideImageDoesNotRepeatEdgePixels()
    {
        using var target = new SD.Bitmap(16, 16);
        using var source = new SD.Bitmap(16, 16);
        using (var g = SD.Graphics.FromImage(source))
            g.Clear(SD.Color.Red);
        MainWindow.DrawCloneStampSegment(target, source, new SD.PointF(-8, 0),
            new SD.PointF(8, 8), new SD.PointF(8, 8), 6, false);
        Assert.Equal(0, target.GetPixel(6, 8).A);
        Assert.Equal(SD.Color.Red.ToArgb(), target.GetPixel(9, 8).ToArgb());
    }

    [AvaloniaFact]
    public void HealCheckbox_BorrowsTextureButMatchesDestinationToneThroughTheSelection_AndUndoes()
    {
        using var session = new Session();
        var doc = session.Doc;
        var bmp = doc.Active.Bmp;
        var sourceBase = SD.Color.FromArgb(90, 100, 110);
        var detail = SD.Color.FromArgb(100, 90, 130);
        var targetBase = SD.Color.FromArgb(160, 140, 112);
        var blemish = SD.Color.FromArgb(230, 40, 70);
        using (var graphics = SD.Graphics.FromImage(bmp))
        using (var source = new SD.SolidBrush(sourceBase))
        using (var target = new SD.SolidBrush(targetBase))
        {
            graphics.FillRectangle(source, 18, 38, 26, 26);
            graphics.FillRectangle(target, 68, 38, 28, 26);
        }
        for (int dx = 0; dx < 3; ++dx)
        {
            bmp.SetPixel(30 + dx, 50, detail);
            bmp.SetPixel(81 + dx, 50, blemish);
        }
        var selection = new byte[doc.W * doc.H];
        selection[50 * doc.W + 81] = 255;
        selection[50 * doc.W + 82] = 128;
        doc.Mask = selection;
        doc.Touch(); doc.Commit("Healing fixture"); doc.MarkSaved();
        int history = doc.HI;
        session.ChooseCloneStamp();
        var heal = session.Window.FindControl<CheckBox>("CloneStampHeal");
        Assert.True(heal.IsVisible); Assert.NotEqual(true, heal.IsChecked);
        heal.IsChecked = true;
        session.Window.FindControl<NumericUpDown>("BrushSize").Value = 8;
        session.Click(30, 50, true);
        Assert.Equal(history, doc.HI);
        session.Click(81, 50);
        int repaired = SD.Color.FromArgb(170, 130, 132).ToArgb();
        Assert.Equal(repaired, bmp.GetPixel(81, 50).ToArgb());
        Assert.Equal(Px.Lerp(blemish.ToArgb(), repaired, 128), bmp.GetPixel(82, 50).ToArgb());
        Assert.Equal(blemish.ToArgb(), bmp.GetPixel(83, 50).ToArgb());
        Assert.Equal(detail.ToArgb(), bmp.GetPixel(30, 50).ToArgb());
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal("Sampled Healing", doc.Hist[doc.HI].Name);
        doc.Undo();
        Assert.Equal(blemish.ToArgb(), doc.Active.Bmp.GetPixel(81, 50).ToArgb());
    }

    [Fact]
    public void SampledHealing_LeavesTransparentDestinationAndOutsideDonorUnchanged()
    {
        using var image = new SD.Bitmap(20, 15);
        using (var graphics = SD.Graphics.FromImage(image)) graphics.Clear(SD.Color.SeaGreen);
        image.SetPixel(12, 8, SD.Color.Transparent);
        image.SetPixel(13, 8, SD.Color.FromArgb(76, 180, 20, 20));
        image.SetPixel(5, 8, SD.Color.FromArgb(255, 130, 140, 125));
        var baseline = Px.Get(image);
        var stroke = new SampledHealStroke(image, null);
        var click = new SD.PointF(12.5f, 8.5f);
        Assert.False(stroke.Draw(new SD.PointF(-30, 0), click, click, 6));
        Assert.Equal(baseline, Px.Get(image));
        Assert.True(stroke.Draw(new SD.PointF(-8, 0), click, click, 6));
        Assert.Equal(0, image.GetPixel(12, 8).A);
        Assert.Equal(76, image.GetPixel(13, 8).A);
    }

    private sealed class Session : System.IDisposable
    {
        internal MainWindow Window { get; } = new();
        internal DocumentView View { get; }
        internal Document Doc => View.Document;

        internal Session()
        {
            Window.Show();
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            using (var g = SD.Graphics.FromImage(Doc.Active.Bmp))
            using (var ink = new SD.SolidBrush(SD.Color.Red))
                g.FillRectangle(ink, 26, 46, 19, 9);
            Doc.Touch();
            Doc.Commit("Fixture");
            Doc.MarkSaved();
            View.Focus();
        }

        internal void ChooseCloneStamp()
        {
            Window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Clone Stamp", Window.FindControl<TextBlock>("CurrentTool")!.Text);
        }

        private Point At(int x, int y)
        {
            var bounds = View.ImageRect;
            return View.TranslatePoint(new Point(bounds.X + (x + .25) * View.Zoom,
                bounds.Y + (y + .25) * View.Zoom), Window)!.Value;
        }

        internal void Click(int x, int y, bool control = false, MouseButton button = MouseButton.Left)
        {
            var mods = control ? RawInputModifiers.Control : RawInputModifiers.None;
            var at = At(x, y);
            Window.MouseDown(at, button, mods);
            Window.MouseUp(at, button, mods);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Drag(int fromX, int toX, int y)
        {
            Window.MouseDown(At(fromX, y), MouseButton.Left);
            Window.MouseMove(At(toX, y), RawInputModifiers.LeftMouseButton);
            Window.MouseUp(At(toX, y), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            Window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            if (Window.IsVisible) Window.Close();
        }
    }
}
