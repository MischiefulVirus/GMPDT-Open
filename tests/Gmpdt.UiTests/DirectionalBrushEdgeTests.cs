// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class DirectionalBrushEdgeTests
{
    private const int W = 160, H = 240;
    private static BrushPreset Sprite => AnimeBrushPresets.All.Single(p => p.Name == "Sprite Silhouette Ink");

    // This runs the same raster used by the canvas. Step one image pixel vertically
    // and 0.2 horizontally. Integer x simulates ordinary mouse sampling on a shallow
    // staircase. Only x quantization differs between the two test inputs.
    [Theory]
    [InlineData(14)]
    [InlineData(48)]
    public void Quantized_near_vertical_ink_stays_within_a_pixel_of_the_smooth_path(int diameter)
    {
        var ideal = Render(Sprite, diameter, MousePath(false));
        var mouse = Render(Sprite, diameter, MousePath(true));
        AssertEdges(ideal, W, mouse, W);
        Assert.Contains(mouse, c => (c >>> 24) is > 0 and < 255);
    }

    [AvaloniaFact]
    public void Real_brush_row_and_mouse_routing_commit_the_stable_edge()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            var pane = window.FindControl<DockPanel>("BrushPane")!;
            pane.Children.OfType<ComboBox>().Single().SelectedItem =
                AnimeBrushPresets.Collections.Single(c => c.Entries.Any(e => e.Preset == Sprite));
            var list = window.FindControl<ListBox>("BrushPaneList")!;
            list.SelectedItem = list.Items.OfType<ListBoxItem>().Single(r => r.Tag == Sprite);
            window.FindControl<NumericUpDown>("BrushSize")!.Value = 48;
            window.FindControl<ToggleButton>("BrushSmoothing")!.IsChecked = true;
            window.FindControl<ToggleButton>("BrushAntialias")!.IsChecked = true;
            Assert.Same(Sprite, window.CurrentBrush);
            using (var graphics = SD.Graphics.FromImage(doc.Active.Bmp)) graphics.Clear(SD.Color.Transparent);
            doc.Commit("Transparent test fixture");
            int before = doc.HI;
            Dispatcher.UIThread.RunJobs();
            // Keep this fixture in the viewport independent of the test host display size.
            var center = new Point(view.Bounds.Width / 2, view.Bounds.Height / 2);
            view.SetActualSize(center);
            view.PanX = center.X - 70;
            view.PanY = center.Y - 115;
            Point Screen(SD.PointF p) =>
                view.TranslatePoint(new Point(view.PanX + p.X, view.PanY + p.Y), window)!.Value;
            var points = MousePath(true, filtered: false);
            window.MouseDown(Screen(points[0]), MouseButton.Left);
            foreach (var p in points[1..^1]) window.MouseMove(Screen(p), RawInputModifiers.LeftMouseButton);
            window.MouseUp(Screen(points[^1]), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before + 1, doc.HI);
            AssertEdges(Render(Sprite, 48, MousePath(false)), W, Px.Get(doc.Active.Bmp), doc.W);
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [Fact]
    public void Deliberate_corner_changes_direction_without_rounding_the_centerline_and_packets_do_not_change_the_result()
    {
        var p = new BrushPreset("Flat geometry fixture", FollowStroke: true, DefaultSpacing: 10)
            .WithTip(BrushTipLibrary.Shape.Flat, .26f, .08f);
        var a = new SD.PointF(25, 45);
        var b = new SD.PointF(85, 45);
        var c = new SD.PointF(85, 125);
        var split = new List<SD.PointF> { a };
        for (int x = 27; x <= b.X; x += 2) split.Add(new SD.PointF(x, a.Y));
        for (int y = 47; y <= c.Y; y += 2) split.Add(new SD.PointF(b.X, y));
        var threePackets = Render(p, 20, [a, b, c]);
        var manyPackets = Render(p, 20, split);
        Assert.All(threePackets.Zip(manyPackets), pair =>
            Assert.InRange(Math.Abs((pair.First >>> 24) - (pair.Second >>> 24)), 0, 1));
        int A(int x, int y) => threePackets[y * W + x] >>> 24;
        Assert.Equal(255, A(85, 45)); // the actual corner isn't cut off
        Assert.Equal(255, A(85, 64)); // center after turning
        Assert.Equal(0, A(94, 64));   // flat tip has now turned vertical, not still broad horizontally
        Assert.Equal(0, A(61, 52));   // flat tip was narrow across the first (horizontal) leg
        Assert.Equal(Render(p with { FollowStroke = false }, 20, [a]), Render(p, 20, [a]));
    }

    private static SD.PointF[] MousePath(bool quantized, bool filtered = true)
    {
        var p = Sprite;
        var points = new SD.PointF[181];
        for (int step = 0; step < points.Length; step++)
        {
            float x = (float)(50d + .2d * step);
            var raw = new SD.PointF(quantized ? MathF.Round(x) : x, 25 + step);
            points[step] = filtered && step is > 0 and < 180
                ? MainWindow.BrushFilterPoint(points[step - 1], raw, p, true) : raw;
        }
        return points;
    }

    private static int[] Render(BrushPreset p, int diameter, IEnumerable<SD.PointF> points)
    {
        using var b = Px.Make(W, H);
        var r = new BrushPresetRaster(b, W, H, p, SD.Color.Black, SD.Color.Gray,
            diameter, p.DefaultHardness < 0 ? 100 : p.DefaultHardness, 1, antialias: true);
        foreach (var at in points) r.Add(at);
        r.Finish();
        return Px.Get(b);
    }

    private static void AssertEdges(int[] ideal, int idealWidth, int[] mouse, int mouseWidth)
    {
        for (int y = 72; y < 154; y++)
        {
            (int left, int right) Edges(int[] pixels, int stride)
            {
                int l = -1, r = -1;
                for (int x = 0; x < W; x++) if ((pixels[y * stride + x] >>> 24) >= 128)
                {
                    if (l < 0) l = x;
                    r = x;
                }
                Assert.True(l >= 0, $"No ink at y={y}.");
                return (l, r);
            }
            var reference = Edges(ideal, idealWidth);
            var actual = Edges(mouse, mouseWidth);
            Assert.True(Math.Abs(actual.left - reference.left) <= 1 && Math.Abs(actual.right - reference.right) <= 1,
                $"At y={y} the stroke spans {actual} rather than {reference} (allowance: 1 px per edge).");
        }
    }
}
