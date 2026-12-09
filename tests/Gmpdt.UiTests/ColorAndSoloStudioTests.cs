// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class ColorAndSoloStudioTests
{
    [Fact]
    public void TriangleHasHueBlackWhiteAndCorrectInteriorColors()
    {
        Assert.True(HsvTriangle.TryColor(.5, 0, 120, out int green));
        Assert.Equal(SD.Color.Lime.ToArgb(), green);
        Assert.True(HsvTriangle.TryColor(1, 1, 191, out int black));
        Assert.Equal(SD.Color.Black.ToArgb(), black);
        Assert.True(HsvTriangle.TryColor(0, 1, 120, out int white));
        Assert.Equal(SD.Color.White.ToArgb(), white);
        Assert.True(HsvTriangle.TryColor(.5, .5, 0, out int pink));
        Assert.Equal(SD.Color.FromArgb(191, 64, 64).ToArgb(), pink);
        Assert.False(HsvTriangle.TryColor(1, 0, 0, out _));
    }

    [Fact]
    public void OnionOpacityModeKeepsWhiteWhilePaperRemovalKeepsOnlyInk()
    {
        const int tint = 0x22aacc;
        Assert.Equal(tint, MainWindow.OnionPixel(SD.Color.White.ToArgb(), tint, 96, true));
        Assert.Equal(0x6022aacc, MainWindow.OnionPixel(SD.Color.White.ToArgb(), tint, 96, false));
        Assert.Equal(0x6022aacc, MainWindow.OnionPixel(SD.Color.Black.ToArgb(), tint, 96, true));
        Assert.Equal(0x3022aacc, MainWindow.OnionPixel(SD.Color.FromArgb(128, 0, 0, 0).ToArgb(), tint, 96, true));
        Assert.Equal(tint, MainWindow.OnionPixel(SD.Color.Black.ToArgb(), tint, 0, false));
    }

    [AvaloniaFact]
    public void ColorStudioShowsDeduplicatedRecentColorsAndDoesNotDirtyTheDocument()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            var doc = window.FindControl<DocumentView>("View")!.Document;
            var before = doc.HI;
            window.ClearRecentStudioColors();
            window.SetStudioColor(SD.Color.Red.ToArgb());
            window.SetStudioColor(SD.Color.Blue.ToArgb());
            window.SetStudioColor(SD.Color.Red.ToArgb());
            var item = window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(i => AutomationProperties.GetName(i) == "Color Studio");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("Color Studio", dialog.Title);
            Assert.Equal(new[] { SD.Color.Red.ToArgb(), SD.Color.Blue.ToArgb() }, window.RecentStudioColors);
            var blue = dialog.GetLogicalDescendants().OfType<Button>()
                .Single(i => AutomationProperties.GetName(i) == "#0000FF");
            blue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(SD.Color.Blue.ToArgb(), window.RecentStudioColors[0]);
            for (int i = 0; i < 30; i++)
                window.SetStudioColor(SD.Color.FromArgb(255, i, 77, 66).ToArgb());
            Assert.Equal(24, window.RecentStudioColors.Count);
            Assert.True(window.RemoveRecentStudioColor(SD.Color.FromArgb(255, 29, 77, 66).ToArgb()));
            Assert.Equal(23, window.RecentStudioColors.Count);
            Assert.Equal(before, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SoloUsesOnlySelectedLayerAndNeverChangesDocumentOrHistory()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            var view = window.FindControl<DocumentView>("View")!;
            var doc = view.Document;
            doc.Active.Bmp.SetPixel(2, 2, SD.Color.Red);
            doc.Touch();
            doc.Commit("Background");
            doc.AddLayer();
            doc.Active.Bmp.SetPixel(1, 1, SD.Color.Blue);
            doc.Active.Visible = false;
            doc.Touch();
            doc.Commit("Ink");
            doc.MarkSaved();
            var before = doc.HI;
            var item = window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(i => AutomationProperties.GetName(i) == "Solo Active Layer");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.True(window.IsSoloLayerViewEnabled(doc));
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            using var solo = DocumentView.CreateSoloLayerPreview(doc);
            Assert.Equal(SD.Color.Blue.ToArgb(), solo.GetPixel(1, 1).ToArgb());
            Assert.Equal(0, solo.GetPixel(2, 2).A);
            Assert.Equal(SD.Color.Red.ToArgb(), doc.Composite().GetPixel(2, 2).ToArgb());
            Assert.False(doc.Active.Visible);
            Assert.Equal(before, doc.HI);
            Assert.False(doc.Dirty);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.False(window.IsSoloLayerViewEnabled(doc));
        }
        finally { window.Close(); }
    }
}
