// SPDX-License-Identifier: GPL-3.0-or-later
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
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class RepeatPatternTests
{
    [Fact]
    public void TileGridFitsAndHalfDropCoversTheEntireCropExactlyOnce()
    {
        var fit = PatternPreviewLayout.Fit(new Size(211, 171), 60, 80, 3, true, 1.25);
        var tiles = fit.Tiles().ToArray();
        Assert.Equal(10, tiles.Length);
        Assert.Equal(fit.TileHeight / 2, fit.Area.Top - tiles[3].Top, 8);
        Assert.True(fit.Area.Width <= 211 && fit.Area.Height <= 171);
        for (int column = 0; column < 3; column++)
        for (int row = 0; row < 24; row++)
        {
            var sample = new Point(fit.Area.Left + (column + .5) * fit.TileWidth,
                fit.Area.Top + (row + .5) * fit.Area.Height / 24);
            Assert.Single(tiles.Where(tile => tile.Contains(sample)));
        }

        var grid = fit with { HalfDrop = false };
        Assert.Equal(9, grid.Tiles().Count());
        Assert.Equal(grid.Area.Top, grid.Tiles().ElementAt(3).Top);
    }

    [Fact]
    public void AStrokeInAnOddColumnUsesTheInverseOffsetAndNeverJumpsWhenCrossingAGuide()
    {
        const int width = 100, height = 80;
        var start = new SD.PointF(70, 11);
        var mode = DrawingRulerSettings.Default with { Kind = RulerKind.HalfDrop, TileCount = 2 };
        var stroke = new DrawingRulerStroke(mode, width, height, start);
        Assert.Equal(4, stroke.Passes);
        Assert.Equal(start, stroke.Point(start, 0));
        var points = Enumerable.Range(0, stroke.Passes).Select(i => stroke.Point(start, i)).ToArray();
        Assert.Contains(new SD.PointF(20, 71), points);
        Assert.Contains(new SD.PointF(20, 31), points);
        Assert.Contains(new SD.PointF(70, 51), points);

        SD.PointF before = new(51, 39), after = new(49, 41);
        for (int index = 0; index < stroke.Passes; index++)
        {
            var p = stroke.Point(before, index);
            var q = stroke.Point(after, index);
            Assert.Equal(-2, q.X - p.X);
            Assert.Equal(2, q.Y - p.Y);
        }
        Assert.Equal(16, new DrawingRulerStroke(mode with { TileCount = 4 }, width, height, start).Passes);
        Assert.Equal(9, new DrawingRulerStroke(mode with { Kind = RulerKind.Tile, TileCount = 3 }, width, height, start).Passes);
    }

    [AvaloniaFact]
    public void PreviewRendererRepeatsRightUpToTheSeamsAndOffsetsAlternateColumns()
    {
        using var source = Px.Make(4, 4);
        for (int x = 0; x < 4; x++)
        for (int y = 0; y < 4; y++)
            source.SetPixel(x, y, y < 2 ? SD.Color.Red : SD.Color.Blue);
        using var preview = StudioImageViewport.MakePreview(source, 4);
        var viewport = new PatternPreviewViewport();
        viewport.SetImage(preview, 4, 4);
        viewport.SetPattern(2, false, false);
        var window = new Window { Content = viewport, Width = 152, Height = 144 };
        try
        {
            window.Show();
            AssertSamplePair(false);
            viewport.SetPattern(2, true, false);
            AssertSamplePair(true);
        }
        finally { window.Close(); }

        void AssertSamplePair(bool halfDrop)
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            using var png = new MemoryStream();
            frame.Save(png);
            png.Position = 0;
            using var decoded = SKBitmap.Decode(png);
            var layout = viewport.Layout();
            var seamTop = viewport.TranslatePoint(new Point(layout.Area.X + layout.TileWidth,
                layout.Area.Y + layout.TileHeight / 4), window)!.Value;
            var seamBottom = viewport.TranslatePoint(new Point(layout.Area.X + layout.TileWidth,
                layout.Area.Y + layout.TileHeight * .75), window)!.Value;
            Assert.Equal(SKColors.Red, decoded.GetPixel((int)seamTop.X - 1, (int)seamTop.Y));
            Assert.Equal(halfDrop ? SKColors.Blue : SKColors.Red,
                decoded.GetPixel((int)seamTop.X, (int)seamTop.Y));
            Assert.Equal(SKColors.Blue, decoded.GetPixel((int)seamBottom.X - 1, (int)seamBottom.Y));
            Assert.Equal(halfDrop ? SKColors.Red : SKColors.Blue,
                decoded.GetPixel((int)seamBottom.X, (int)seamBottom.Y));
        }
    }

    [AvaloniaFact]
    public void PreviewMenuDoesNotChangeSavedStateOrHistoryAndFollowsEdits()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            var document = window.FindControl<DocumentView>("View")!.Document;
            var history = document.HI;
            var item = window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(i => AutomationProperties.GetName(i) == "Repeat Pattern Preview");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var panel = Assert.Single(window.OwnedWindows);
            var viewport = panel.GetLogicalDescendants().OfType<PatternPreviewViewport>().Single();
            var firstFrame = viewport.Preview;
            Assert.NotNull(firstFrame);
            window.SyncRepeatPatternPreview();
            Assert.Same(firstFrame, viewport.Preview);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);

            document.Active.Bmp.SetPixel(1, 1, SD.Color.Blue);
            document.Touch();
            document.Commit("Paint mark");
            window.SyncRepeatPatternPreview();
            Assert.NotSame(firstFrame, viewport.Preview);
            Assert.Equal(history + 1, document.HI);
            panel.Close();
            Assert.Null(viewport.Preview);
            window.SyncRepeatPatternPreview();
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task HalfDropRulerPaintsTheFourExpectedCopiesInOneUndo()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            var canvas = window.FindControl<DocumentView>("View")!;
            var document = canvas.Document;
            var history = document.HI;
            var configure = window.ConfigureDrawingRuler();
            var dialog = Assert.Single(window.OwnedWindows);
            var controls = dialog.GetVisualDescendants().OfType<ComboBox>().ToArray();
            controls.Single(i => AutomationProperties.GetName(i) == "Mode").SelectedIndex = (int)RulerKind.HalfDrop;
            var grid = controls.Single(i => AutomationProperties.GetName(i) == "Pattern grid");
            Assert.Equal(new[] { "2 × 2", "4 × 4" }, grid.Items.Cast<string>());
            dialog.GetVisualDescendants().OfType<Button>().Single(i => Equals(i.Content, "OK"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await configure;
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }

            const int x = 145, y = 130;
            Assert.True(x < document.W / 2 && y + 3 * document.H / 4 < document.H);
            var onScreen = canvas.TranslatePoint(new Point(canvas.PanX + (x + .5) * canvas.Zoom,
                canvas.PanY + (y + .5) * canvas.Zoom), window)!.Value;
            window.MouseDown(onScreen, MouseButton.Left);
            window.MouseUp(onScreen, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history + 1, document.HI);
            var positions = new[]
            {
                (x, y), (x, y + document.H / 2), (x + document.W / 2, y + document.H / 4),
                (x + document.W / 2, y + 3 * document.H / 4),
            };
            foreach (var (px, py) in positions)
                Assert.InRange(document.Active.Bmp.GetPixel(px, py).R, 0, 32);
            Assert.Equal(255, document.Active.Bmp.GetPixel(x + document.W / 2, y).R);
            document.Undo();
            Assert.Equal(history, document.HI);
            foreach (var (px, py) in positions)
                Assert.Equal(255, document.Active.Bmp.GetPixel(px, py).R);
            Assert.False(document.Dirty);
        }
        finally { window.Close(); }
    }
}
