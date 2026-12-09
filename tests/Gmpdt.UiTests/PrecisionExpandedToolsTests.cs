// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionExpandedToolsTests
{
    [AvaloniaFact]
    public async Task RealGradientDragEditsExactSamplesAndUndoesOnce()
    {
        var main = new MainWindow { Width = 1320, Height = 975 };
        HighDepthPngPane? pane = null;
        try
        {
            main.Show();
            var start = new HighDepthProject(HighDepthPng.Blank(24, 12), "Paint");
            main.OpenPrecisionTab(start, "Gradient.gmp16");
            pane = Pane(main);
            Find<ComboBox>(pane, "16-bit PNG mode").SelectedItem = "Gradient";
            Find<TextBox>(pane, "16-bit gradient start color").Text = "1234ABCD6789";
            Find<TextBox>(pane, "16-bit gradient end color").Text = "1236ABCD6789";
            Render(main);
            var preview = Find<Image>(pane, "PNG inspection preview");
            Point Pos(double x, double y) => preview.TranslatePoint(new Point(x * preview.Bounds.Width / 24,
                y * preview.Bounds.Height / 12), main)!.Value;
            main.MouseDown(Pos(2.5, 4.5), MouseButton.Left, RawInputModifiers.None);
            main.MouseMove(Pos(10.5, 4.5), RawInputModifiers.LeftMouseButton);
            Assert.Same(start, pane.CurrentProject); // drag guide is display-only
            main.MouseUp(Pos(10.5, 4.5), MouseButton.Left, RawInputModifiers.None);
            for (int i = 0; i < 150 && pane.IsBusy; i++)
                await Task.Delay(20, TestContext.Current.CancellationToken);
            Assert.False(pane.IsBusy);
            var result = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.Equal((ushort)0x1234, result[0].Image.Pixel(2, 4).R);
            Assert.Equal((ushort)0x1235, result[0].Image.Pixel(6, 4).R);
            Assert.Equal((ushort)0x1236, result[0].Image.Pixel(10, 4).R);
            Assert.Equal(ushort.MaxValue, result[0].Image.Pixel(6, 4).A);
            pane.StepHistory(undoing: true);
            Assert.Same(start, pane.CurrentProject);
            Assert.False(pane.CanUndo);
        }
        finally
        {
            if (pane?.HasUnsavedChanges == true) pane.StepHistory(undoing: true);
            main.Close();
        }
    }

    [AvaloniaFact]
    public void PrecisionLayerClippingAndBrushPresetRestoreWithoutReducingSamples()
    {
        var main = new MainWindow { Width = 1320, Height = 975 };
        HighDepthPngPane? pane = null;
        try
        {
            main.Show();
            var top = new HighDepthPng.PaintStroke(HighDepthPng.Blank(16, 10),
                (0x1235, 0xABCD, 0x6789), 65535, 1, erase: false);
            top.DrawSegment(3.5, 4.5, 3.5, 4.5);
            var initial = new HighDepthProject(HighDepthPng.Blank(16, 10), "Transparent base").Add(top.Image, "Ink");
            main.OpenPrecisionTab(initial, "Clip.gmp16");
            pane = Pane(main);
            Render(main);
            var clip = pane.GetLogicalDescendants().OfType<CheckBox>()
                .Single(c => Equals(c.Content, "Clip to Layer Below"));
            var point = clip.TranslatePoint(new Point(clip.Bounds.Width / 2, clip.Bounds.Height / 2), main)!.Value;
            main.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            main.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            var clipped = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.True(clipped[1].Clipped);
            Assert.Equal((ushort)0, clipped.Composite().Pixel(3, 4).A);
            Assert.Equal((ushort)0x1235, clipped[1].Image.Pixel(3, 4).R);

            using var bytes = new MemoryStream();
            new PrecisionBrushPreset(11.5, 513, 0xABCD).Save(bytes);
            bytes.Position = 0;
            pane.SetPrecisionBrushPreset(PrecisionBrushPreset.Load(bytes));
            var restored = pane.CapturePrecisionBrushPreset();
            Assert.Equal(11.5, restored.Diameter);
            Assert.Equal(513, restored.Opacity);
            Assert.Equal(0xABCD, restored.Hardness);
            Assert.Same(clipped, pane.CurrentProject); // brush changes do not edit document history
            pane.StepHistory(undoing: true);
            Assert.Same(initial, pane.CurrentProject);
        }
        finally
        {
            if (pane?.HasUnsavedChanges == true) pane.StepHistory(undoing: true);
            main.Close();
        }
    }

    private static HighDepthPngPane Pane(MainWindow main) =>
        Assert.IsType<HighDepthPngPane>(main.FindControl<ContentControl>("PrecisionTabHost")!.Content);

    private static T Find<T>(HighDepthPngPane pane, string name) where T : Control =>
        pane.GetLogicalDescendants().OfType<T>().Single(c => AutomationProperties.GetName(c) == name);

    private static void Render(MainWindow main)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = main.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }
}
