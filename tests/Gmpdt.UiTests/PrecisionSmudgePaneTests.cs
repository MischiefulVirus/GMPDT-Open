// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionSmudgePaneTests
{
    [AvaloniaFact]
    public void NativeTabSmudgePicksUpSixteenBitPaintAndCommitsOnlyOneUndo()
    {
        var main = new MainWindow();
        HighDepthPngPane? pane = null;
        try
        {
            main.Show();
            const int width = 64, height = 28, y = 12;
            var source = HighDepthPng.Blank(width, height);
            var pigment = new HighDepthPng.PaintStroke(source, (0x1235, 0xABCD, 0x6789), 65535, 1, erase: false);
            pigment.DrawSegment(5.5, y + .5, 5.5, y + .5);
            pane = Assert.IsType<HighDepthPngPane>(main.CreatePrecisionTab());
            pane.SetImage(pigment.Image, "Smudge.png");
            Dispatcher.UIThread.RunJobs();
            using (main.CaptureRenderedFrame()) { }
            var current = pane.CurrentProject;
            var brushMode = Named<ComboBox>(pane, "16-bit PNG mode");
            var color = Named<TextBox>(pane, "16-bit RGB hex color");
            Assert.Equal("Inspect", brushMode.SelectedItem);
            color.Text = "not-a-color";
            brushMode.SelectedItem = "Smudge";
            Named<NumericUpDown>(pane, "Paint diameter").Value = 1;
            Named<NumericUpDown>(pane, "Paint opacity percent").Value = 100;
            var pickup = Named<NumericUpDown>(pane, "Precision smudge pickup percent");
            Assert.True(pickup.IsVisible);
            Assert.False(color.IsEnabled);
            pickup.Value = 100;

            Dispatcher.UIThread.RunJobs();
            using (main.CaptureRenderedFrame()) { }
            var image = Named<Image>(pane, "PNG inspection preview");
            Point start = Position(5), near = Position(24), far = Position(43);
            main.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
            Assert.True(pane.IsBusy);
            main.MouseMove(near, RawInputModifiers.LeftMouseButton);
            Assert.Same(current, pane.CurrentProject);
            main.MouseMove(far, RawInputModifiers.LeftMouseButton);
            main.MouseUp(far, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.False(pane.IsBusy);
            Assert.True(pane.CanUndo);
            var sample = Assert.IsType<HighDepthProject>(pane.CurrentProject)[0].Image.Pixel(43, y);
            Assert.True(sample.A > 0);
            Assert.Equal(((ushort)0x1235, (ushort)0xABCD, (ushort)0x6789), (sample.R, sample.G, sample.B));
            Assert.Equal((ushort)0, current![0].Image.Pixel(43, y).A);
            pane.StepHistory(undoing: true);
            Assert.Same(current, pane.CurrentProject);
            Assert.False(pane.CanUndo);

            Point Position(int x) => image.TranslatePoint(new Point(
                (x + .5) * image.Bounds.Width / width, (y + .5) * image.Bounds.Height / height), main)!.Value;
        }
        finally
        {
            pane?.Dispose();
            main.Close();
        }
    }

    private static T Named<T>(HighDepthPngPane pane, string name) where T : Control =>
        pane.GetLogicalDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);
}
