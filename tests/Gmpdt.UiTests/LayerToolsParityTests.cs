// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerToolsParityTests
{
    [AvaloniaFact]
    public void PickLayer_UsesVisibleCoverageAndClippingWithoutCreatingHistory()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var doc = view.Document;
            doc.AddLayer(false);
            doc.Active.Bmp.SetPixel(60, 60, SD.Color.Black);
            doc.AddLayer(false);
            doc.Active.Settings = doc.Active.Settings with { Clipped = true };
            doc.Active.Bmp.SetPixel(60, 60, SD.Color.Orange);
            doc.Active.Bmp.SetPixel(61, 60, SD.Color.Orange);
            doc.AddLayer(false);
            doc.Active.Bmp.SetPixel(60, 60, SD.Color.Green);
            doc.Active.Visible = false;
            doc.Cur = 0;
            doc.Commit("Fixture");
            doc.MarkSaved();
            int history = doc.HI;

            Activate(window, "Pick Layer");
            ClickCanvas(window, view, 60, 60);
            Assert.Equal(2, doc.Cur);
            Assert.Equal(1, window.FindControl<ListBox>("LayerList")!.SelectedIndex);
            ClickCanvas(window, view, 61, 60);
            Assert.Equal(0, doc.Cur);
            Assert.Equal(history, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void EraserBucket_UsesSelectionCoverageAlphaLockAndOneUndo()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var doc = view.Document;
            doc.Active.Bmp.SetPixel(60, 60, SD.Color.Black);
            doc.Active.Bmp.SetPixel(61, 60, SD.Color.Black);
            doc.Active.Bmp.SetPixel(62, 60, SD.Color.Black);
            doc.Mask = new byte[doc.W * doc.H];
            doc.Mask[60 * doc.W + 60] = 255;
            doc.Mask[60 * doc.W + 61] = 128;
            doc.Commit("Fixture");
            doc.MarkSaved();
            int history = doc.HI;

            Activate(window, "Eraser Bucket");
            Assert.True(window.FindControl<StackPanel>("ToleranceOptions")!.IsVisible);
            ClickCanvas(window, view, 60, 60);
            Assert.Equal(0, doc.Active.Bmp.GetPixel(60, 60).A);
            Assert.Equal(127, doc.Active.Bmp.GetPixel(61, 60).A);
            Assert.Equal(255, doc.Active.Bmp.GetPixel(62, 60).A);
            Assert.Equal(history + 1, doc.HI);
            Assert.Equal("Eraser Bucket", doc.Hist[doc.HI].Name);

            doc.Undo();
            Assert.False(doc.Dirty);
            Assert.Equal(255, doc.Active.Bmp.GetPixel(60, 60).A);
            doc.Active.Settings = doc.Active.Settings with { AlphaLock = true };
            ClickCanvas(window, view, 60, 60);
            Assert.Equal(255, doc.Active.Bmp.GetPixel(60, 60).A);
            doc.Undo();
        }
        finally { window.Close(); }
    }

    private static void Activate(MainWindow window, string name)
    {
        var tools = window.FindControl<ListBox>("ToolBox")!;
        var item = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == name);
        Assert.NotNull(Assert.IsType<Image>(item.Content).Source);
        tools.SelectedItem = item;
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
    }

    private static void ClickCanvas(Window window, DocumentView view, int x, int y)
    {
        var point = view.TranslatePoint(new Point(view.PanX + (x + .5) * view.Zoom,
            view.PanY + (y + .5) * view.Zoom), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
