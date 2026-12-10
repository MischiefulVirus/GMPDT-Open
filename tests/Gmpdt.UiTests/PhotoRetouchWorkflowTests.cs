// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PhotoRetouchWorkflowTests
{
    private static readonly Effect WhiteBalance = Fx.FindEffect("White Balance");

    [Fact]
    public void WhiteBalance_SampledNeutralCorrectsCast_WithoutChangingAlphaOrHiddenRgb()
    {
        int neutralPatch = unchecked((int)0xFF907060);
        int[] input = [unchecked((int)0x80907060), 0x00332211, unchecked((int)0xFF493626)];
        var result = WhiteBalance.Run(input, 3, 1, [1, neutralPatch, 0, 0, 100]);
        Assert.Equal(128, result[0] >>> 24);
        var r = (result[0] >> 16) & 255; var g = (result[0] >> 8) & 255; var b = result[0] & 255;
        Assert.Equal(r, g); Assert.Equal(g, b);
        Assert.InRange(r, 114, 123); // approximately the input patch's luminance, not paper white
        Assert.Equal(input[1], result[1]);
        Assert.Equal(input, WhiteBalance.Run(input, 3, 1, [0, neutralPatch, 0, 0, 100]));
        Assert.Equal(input, WhiteBalance.Run(input, 3, 1, [1, neutralPatch, 80, -70, 0]));
        Assert.Equal(input, WhiteBalance.Run(input, 3, 1, [1, 0, 0, 0, 100]));
        Assert.Contains(WhiteBalance, MainWindow.AdjustmentChoices());
    }

    [AvaloniaFact]
    public void WhiteBalance_AdjustmentsMenu_AppliesAndUndoesWarmth()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 8, height = 8 }));
            var doc = window.FindControl<DocumentView>("View").Document;
            int before = unchecked((int)0xff808080);
            Px.Set(doc.Active.Bmp, Enumerable.Repeat(before, 64).ToArray());
            doc.Touch(); doc.Commit("Test neutral"); doc.MarkSaved();
            int history = doc.HI;
            var menu = window.FindControl<MenuItem>("AdjustMenu");
            var entry = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "White Balance"));
            entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Wait(() => window.OwnedWindows.Any(w => w.Title == "White Balance"));
            var dialog = window.OwnedWindows.Single(w => w.Title == "White Balance");
            using (dialog.CaptureRenderedFrame()) { }
            var warmth = dialog.GetVisualDescendants().OfType<Slider>().First(s => s.Minimum == -100);
            warmth.Value = 65;
            var apply = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Apply"));
            Wait(() => apply.IsEnabled);
            Assert.Equal(before, Px.Get(doc.Active.Bmp)[0]); // preview must not commit
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => !window.OwnedWindows.Contains(dialog) && doc.HI == history + 1);
            int warm = Px.Get(doc.Active.Bmp)[0];
            Assert.True(((warm >> 16) & 255) > (warm & 255));
            doc.Undo();
            Assert.Equal(before, Px.Get(doc.Active.Bmp)[0]);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            var doc = window.FindControl<DocumentView>("View")?.Document;
            doc?.MarkSaved();
            window.Close();
        }
    }

    private static void Wait(Func<bool> predicate)
    {
        var watch = Stopwatch.StartNew();
        while (!predicate() && watch.ElapsedMilliseconds < 6000)
        { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        Assert.True(predicate());
    }
}
