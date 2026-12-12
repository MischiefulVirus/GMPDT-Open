// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using SD = System.Drawing;
using Xunit;

namespace Gmpdt.UiTests;

public class PencilBrushParityTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int White = unchecked((int)0xFFFFFFFF);
    private const int Red = unchecked((int)0xFFFF0000);

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
        }
    }

    private static Document DocumentOf(MainWindow window) =>
        (Document)typeof(MainWindow).GetField("doc", Private).GetValue(window);

    private static void SetField<T>(MainWindow window, string name, T value) =>
        typeof(MainWindow).GetField(name, Private).SetValue(window, value);

    private static void Invoke(MainWindow window, string name, params object[] args) =>
        typeof(MainWindow).GetMethod(name, Private).Invoke(window, args);

    [Fact]
    public void Pencil_Segment_Is_Continuous_One_Pixel_And_Ignores_Antialiasing()
    {
        using var bitmap = new SD.Bitmap(200, 30);
        using (var graphics = SD.Graphics.FromImage(bitmap))
        {
            graphics.Clear(SD.Color.White);
            // The pencil path never receives a diameter and forces aliased drawing,
            // so a 100px brush setting cannot change this result.
            graphics.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            MainWindow.PencilSegment(graphics, new SD.PointF(5.2f, 14.7f), new SD.PointF(194.8f, 14.7f), SD.Color.Red);
        }

        var pixels = Px.Get(bitmap);
        const int row = 14;
        for (int x = 6; x <= 193; x++)
            Assert.Equal(Red, pixels[row * 200 + x]);
        for (int x = 6; x <= 193; x++)
        {
            Assert.Equal(White, pixels[(row - 1) * 200 + x]);
            Assert.Equal(White, pixels[(row + 1) * 200 + x]);
        }
    }

    [Fact]
    public void Pencil_Single_Pixel_Dab_Floors_The_Pointer()
    {
        using var bitmap = new SD.Bitmap(12, 12);
        using (var graphics = SD.Graphics.FromImage(bitmap))
        {
            graphics.Clear(SD.Color.White);
            MainWindow.PencilSegment(graphics, new SD.PointF(4.9f, 7.9f), new SD.PointF(4.1f, 7.1f), SD.Color.Red);
        }

        var pixels = Px.Get(bitmap);
        Assert.Equal(Red, pixels[7 * 12 + 4]);
        Assert.Equal(White, pixels[7 * 12 + 5]);
        Assert.Equal(White, pixels[6 * 12 + 4]);
    }

    [AvaloniaFact]
    public void Pencil_Right_Pointer_Event_Paints_With_Secondary_Color()
    {
        using var s = new Session();
        var window = s.Window;
        var view = window.FindControl<DocumentView>("View");
        view.Fit();
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }

        var doc = DocumentOf(window);
        SetField(window, "tool", PaintTool.Pencil);
        SetField(window, "secondary", SD.Color.FromArgb(255, 255, 0, 0));

        const int x = 400, y = 300;
        var rect = view.ImageRect;
        var local = new Point(rect.X + x * view.Zoom, rect.Y + y * view.Zoom);
        var point = view.TranslatePoint(local, window);
        Assert.NotNull(point);
        window.MouseDown(point.Value, MouseButton.Right);
        window.MouseUp(point.Value, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        var pixels = Px.Get(doc.Active.Bmp);
        Assert.Equal(Red, pixels[y * doc.W + x]);
    }

    [AvaloniaFact]
    public void Brush_Release_After_History_Replaces_The_Bitmap_Does_Not_Paint_Or_Commit()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = DocumentOf(window);
        var view = window.FindControl<DocumentView>("View");
        SetField(window, "tool", PaintTool.Brush);
        doc.Active.Bmp.SetPixel(12, 12, SD.Color.Red);
        doc.Active.Dirty = true;
        doc.Commit("Before brush");
        var oldBitmap = doc.Active.Bmp;
        view.Fit();
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }

        Point OnCanvas(int x, int y) => view.TranslatePoint(
            new Point(view.ImageRect.X + x * view.Zoom, view.ImageRect.Y + y * view.Zoom), window)!.Value;
        window.MouseDown(OnCanvas(150, 150), MouseButton.Left);
        Assert.True((bool)typeof(MainWindow).GetField("painting", Private)!.GetValue(window)!);
        doc.Undo();  // History can replace the active layer while the pointer is still held.
        Assert.NotSame(oldBitmap, doc.Active.Bmp);
        int restoredIndex = doc.HI;
        var restored = Px.Get(doc.Active.Bmp);
        window.MouseUp(OnCanvas(195, 158), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.False((bool)typeof(MainWindow).GetField("painting", Private)!.GetValue(window)!);
        Assert.Equal(restoredIndex, doc.HI);
        Assert.Equal(restored, Px.Get(doc.Active.Bmp));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StrokeCommitKeepsTheDirtyRegionAndRemainsUndoable(bool pencil)
    {
        using var session = new Session();
        var window = session.Window;
        var doc = DocumentOf(window);
        var view = window.FindControl<DocumentView>("View");
        doc.AddLayer();
        SetField(window, "tool", pencil ? PaintTool.Pencil : PaintTool.Brush);
        SetField(window, "primary", SD.Color.Red);
        view.RestoreViewport((1, 20, 20));
        using (window.CaptureRenderedFrame()) { }
        const int x = 150, y = 130;
        var before = doc.Composite().GetPixel(x, y).ToArgb();
        SD.Rectangle? dirty = null;

        void CaptureDirty() => dirty = doc.DisplayRegionSince(doc.DisplayRevision - 1);
        doc.Changed += CaptureDirty;
        try
        {
            Invoke(window, "BeginStroke", new SD.PointF(x, y), false);
            Invoke(window, "FinishStroke");
        }
        finally { doc.Changed -= CaptureDirty; }

        Assert.NotNull(dirty);
        Assert.True(dirty.Value.Contains(x, y));
        Assert.InRange(dirty.Value.Width, 1, 64);
        int after = doc.Composite().GetPixel(x, y).ToArgb();
        Assert.NotEqual(before, after);
        doc.Undo();
        Assert.Equal(before, doc.Composite().GetPixel(x, y).ToArgb());
        doc.Redo();
        Assert.Equal(after, doc.Composite().GetPixel(x, y).ToArgb());
        doc.MarkSaved();
    }

    [Fact]
    public void Pencil_Right_Button_Selects_Secondary_Color()
    {
        var secondary = SD.Color.FromArgb(255, 255, 0, 0);
        Assert.Equal(secondary, MainWindow.PencilColor(true, SD.Color.Black, secondary));
        Assert.Equal(SD.Color.Black, MainWindow.PencilColor(false, SD.Color.Black, secondary));
    }

    [AvaloniaFact]
    public void Pencil_Long_Right_Drag_At_Width_100_Has_No_Gaps_And_One_Undo()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = DocumentOf(window);
        SetField(window, "tool", PaintTool.Pencil);
        SetField(window, "primary", SD.Color.Black);
        SetField(window, "secondary", SD.Color.FromArgb(255, 255, 0, 0));
        window.FindControl<NumericUpDown>("BrushSize").Value = 100;
        Dispatcher.UIThread.RunJobs();

        int before = doc.Hist.Count;
        Invoke(window, "BeginStroke", new SD.PointF(10.2f, 20.8f), true);
        Invoke(window, "PaintTo", new SD.PointF(180.9f, 20.8f));
        Invoke(window, "FinishStroke");
        Dispatcher.UIThread.RunJobs();

        var pixels = Px.Get(doc.Active.Bmp);
        const int row = 20;
        for (int x = 11; x <= 179; x++)
            Assert.Equal(Red, pixels[row * doc.W + x]);
        Assert.Equal(White, pixels[(row - 1) * doc.W + 100]);
        Assert.Equal(White, pixels[(row + 1) * doc.W + 100]);
        Assert.Equal(before + 1, doc.Hist.Count);
        Assert.Equal("Pencil", doc.Hist[doc.HI].Name);
    }

    [AvaloniaFact]
    public void Pencil_Masked_Stroke_Restores_Outside_Selection_And_Commits_Once()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = DocumentOf(window);
        SetField(window, "tool", PaintTool.Pencil);
        SetField(window, "primary", SD.Color.Black);
        var mask = new byte[doc.W * doc.H];
        for (int y = 0; y < doc.H; y++)
            for (int x = 0; x < 90; x++)
                mask[y * doc.W + x] = 255;
        doc.Mask = mask;

        int before = doc.Hist.Count;
        Invoke(window, "BeginStroke", new SD.PointF(10, 50.2f), false);
        Invoke(window, "PaintTo", new SD.PointF(180, 50.2f));
        Invoke(window, "FinishStroke");
        Dispatcher.UIThread.RunJobs();

        var pixels = Px.Get(doc.Active.Bmp);
        const int row = 50;
        for (int x = 10; x < 90; x++)
            Assert.Equal(unchecked((int)0xFF000000), pixels[row * doc.W + x]);
        for (int x = 90; x <= 180; x++)
            Assert.Equal(White, pixels[row * doc.W + x]);
        Assert.Equal(before + 1, doc.Hist.Count);
    }

    [Fact]
    public void Brush_Smoothing_Advances_By_One_Minus_Stabilization_Then_Applies_Raw_Release()
    {
        var round = BrushPreset.Builtins.Single(preset => preset.Name == "Round");
        var inker = BrushPreset.Builtins.Single(preset => preset.Name == "Fine Inker");
        var raw = new[]
        {
            new SD.PointF(0, 0),
            new SD.PointF(10, 0),
            new SD.PointF(20, 0),
            new SD.PointF(30, 0),
        };

        SD.PointF[] Path(BrushPreset preset, bool smoothing)
        {
            var path = new List<SD.PointF> { raw[0] };
            var filtered = raw[0];
            foreach (var point in raw.Skip(1))
            {
                filtered = MainWindow.BrushFilterPoint(filtered, point, preset, smoothing);
                path.Add(filtered);
            }
            path.Add(raw[^1]); // PaintBrush.Up adds the raw release point.
            return path.ToArray();
        }

        var smoothedRound = Path(round, true);
        var rawRound = Path(round, false);

        // Round stabilization is .35, so a 10px move advances 65% of the way.
        Assert.Equal(6.5, smoothedRound[1].X, 3);
        Assert.Equal(15.275, smoothedRound[2].X, 3);
        Assert.Equal(30, smoothedRound[^1].X, 3);
        Assert.Equal(30, rawRound[^1].X, 3);
        Assert.False(smoothedRound.SequenceEqual(rawRound));

        // Switching presets changes stabilization to .60: the same move advances 4px.
        var smoothedInker = Path(inker, true);
        Assert.Equal(4.0, smoothedInker[1].X, 3);
        Assert.False(smoothedInker.SequenceEqual(smoothedRound));
    }

    [AvaloniaFact]
    public void Brush_Round_Smoothing_On_And_Off_Produce_Different_Stroke_Pixels()
    {
        var stroke = new[]
        {
            new SD.PointF(40, 80),
            new SD.PointF(90, 20),
            new SD.PointF(140, 80),
            new SD.PointF(190, 20),
        };

        int[] Capture(bool smoothing)
        {
            using var s = new Session();
            var window = s.Window;
            var doc = DocumentOf(window);
            SetField(window, "tool", PaintTool.Brush);
            SetField(window, "brushPreset", BrushPreset.Builtins.Single(preset => preset.Name == "Round"));
            SetField(window, "primary", SD.Color.Black);
            window.FindControl<NumericUpDown>("BrushSize").Value = 12;
            window.FindControl<ToggleButton>("BrushSmoothing").IsChecked = smoothing;
            Dispatcher.UIThread.RunJobs();

            Invoke(window, "BeginStroke", stroke[0], false);
            foreach (var point in stroke.Skip(1)) Invoke(window, "PaintTo", point);
            Invoke(window, "AddBrushReleasePoint", stroke[^1]);
            Invoke(window, "FinishStroke");
            Dispatcher.UIThread.RunJobs();
            return Px.Get(doc.Active.Bmp);
        }

        var smoothed = Capture(true);
        var raw = Capture(false);

        Assert.False(smoothed.SequenceEqual(raw), "smoothing must change the rasterized curve");
        Assert.Contains(smoothed, pixel => pixel != White);
        Assert.Contains(raw, pixel => pixel != White);
    }

    [AvaloniaFact]
    public void Smooth_Stroke_Toggle_Defaults_On_And_Preset_Change_Updates_Stabilization()
    {
        using var s = new Session();
        var window = s.Window;
        var toggle = window.FindControl<ToggleButton>("BrushSmoothing");
        Assert.NotNull(toggle);
        Assert.True(toggle.IsChecked);
        Assert.True(window.FindControl<StackPanel>("BrushOptions").IsVisible);

        var list = window.FindControl<ListBox>("BrushPaneList");
        list.SelectedItem = list.Items.OfType<ListBoxItem>()
            .Single(item => AutomationProperties.GetName(item) == "Fine Inker");
        Dispatcher.UIThread.RunJobs();

        var selected = (BrushPreset)typeof(MainWindow).GetField("brushPreset", Private).GetValue(window);
        Assert.Equal(0.60f, selected.Stabilization, 2);
        var details = window.FindControl<TextBlock>("BrushPaneDetails");
        Assert.Contains("Stabilization:", details.Text);
    }
}
