// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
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
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class PerspectiveBoxGuideTests
{
    [Fact]
    public void ProjectedEdgesConvergeAndParallelAxesDoNotNeedAFiniteVanishingPoint()
    {
        var box = PerspectiveBoxGuide.Default(new SD.PointF(360, 260), 720, 520);
        var projection = (box with { Roll = 20, Depth = 160 }).Project();
        Assert.Equal(8, projection.Vertices.Length);
        Assert.Equal(12, PerspectiveBoxProjection.Edges.Length);
        Assert.All(PerspectiveBoxProjection.Edges, edge =>
        {
            var a = projection.Vertices[edge.A];
            var b = projection.Vertices[edge.B];
            Assert.True(float.IsFinite(a.X) && float.IsFinite(a.Y));
            var direction = projection.Axes[edge.Axis].DirectionAt(a);
            var length = MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            Assert.True(length > 0);
            Assert.InRange(MathF.Abs((b.X - a.X) * direction.Y - (b.Y - a.Y) * direction.X) / length, 0, .001f);
        });
        var parallel = (box with { Yaw = 0, Pitch = 0, Roll = 0 }).Project();
        Assert.Null(parallel.Axes[0].VanishingPoint);
        Assert.Null(parallel.Axes[1].VanishingPoint);
        Assert.Equal(box.Center, parallel.Axes[2].VanishingPoint);
        Assert.Equal(1, parallel.Axes[0].DirectionAt(box.Center).X);
        Assert.Equal(-1, parallel.Axes[1].DirectionAt(box.Center).Y);
        Assert.NotEqual(box.Project().Vertices[0], (box with { Distance = 8 }).Project().Vertices[0]);
    }

    [Fact]
    public void SnapIsLocalToTheBoxWithAStableAxisForThatStroke()
    {
        var p = new SD.PointF(200, 150);
        var guides = new CanvasDrawingGuides { Box = new(p, 0, 0, 0, 100, 4, 180, 45) };
        Assert.Null(guides.Begin(new SD.PointF(500, 500), 1));
        Assert.Null(guides.Begin(new SD.PointF(200, 156), 2));
        var stroke = Assert.IsType<CanvasGuideProjection>(guides.Begin(p, 1));
        Assert.Equal(p, stroke.Map(new SD.PointF(201, 151)));
        Assert.Equal(new SD.PointF(230, 150), stroke.Map(new SD.PointF(230, 155)));
        Assert.Equal(new SD.PointF(215, 150), stroke.Map(new SD.PointF(215, 230)));
        guides.Visible = false;
        Assert.Null(guides.Begin(p, 1));
    }

    [AvaloniaFact]
    public async Task ConfigureCancelMoveAndRemoveBoxNeverChangePixelsOrDocumentHistory()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var document = view.Document;
            using (window.CaptureRenderedFrame()) { }
            int history = document.HI;
            var original = Px.Get(document.Composite());
            var configure = window.ConfigurePerspectiveBoxGuide();
            var dialog = Assert.Single(window.OwnedWindows);
            Field(dialog, "Box yaw (degrees)").Value = 65;
            Assert.Null(window.ActiveDrawingGuides!.Box);
            ClickDialog(dialog, "Cancel");
            await configure;
            Assert.Null(window.ActiveDrawingGuides!.Box);

            configure = window.ConfigurePerspectiveBoxGuide();
            dialog = Assert.Single(window.OwnedWindows);
            Field(dialog, "Box yaw (degrees)").Value = 45;
            Field(dialog, "Box depth (%)").Value = 155;
            ClickDialog(dialog, "Apply");
            await configure;
            var box = Assert.IsType<PerspectiveBoxGuide>(window.ActiveDrawingGuides!.Box);
            Assert.Equal(45, box.Yaw);
            Assert.Equal(155, box.Depth);
            using (window.CaptureRenderedFrame()) { }

            ClickMenu(window, "Move Perspective Box Center");
            var target = At(window, view, 150.5f, 200.5f);
            window.MouseMove(target, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(box, window.ActiveDrawingGuides.Box);

            ClickMenu(window, "Move Perspective Box Center");
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(150.5f, window.ActiveDrawingGuides.Box!.Value.Center.X, 1);
            Assert.Equal(200.5f, window.ActiveDrawingGuides.Box!.Value.Center.Y, 1);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.Equal(original, Px.Get(document.Composite()));

            ClickMenu(window, "Remove Perspective Box");
            Assert.Null(window.ActiveDrawingGuides.Box);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void BrushGestureFollowsBoxAxisAndUndoesNormally()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var document = view.Document;
            using (window.CaptureRenderedFrame()) { }
            var center = new SD.PointF(150.5f, 160.5f);
            window.ActiveDrawingGuides!.Box = new(center, 0, 0, 0, 100, 4, 160, 45);
            int history = document.HI;
            var from = At(window, view, center.X, center.Y);
            var to = At(window, view, center.X + 70, center.Y + 25);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history + 1, document.HI);
            Assert.InRange(document.Active.Bmp.GetPixel(200, 160).R, 0, 32);
            Assert.Equal(255, document.Active.Bmp.GetPixel(200, 178).R);
            document.Undo();
            Assert.False(document.Dirty);
            Assert.Equal(255, document.Active.Bmp.GetPixel(200, 160).R);
        }
        finally { window.Close(); }
    }

    private static NumericUpDown Field(Window dialog, string name) => dialog.GetVisualDescendants().OfType<NumericUpDown>()
        .Single(control => AutomationProperties.GetName(control) == name);

    private static void ClickDialog(Window dialog, string name) => dialog.GetVisualDescendants().OfType<Button>()
        .Single(control => control.Content as string == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void ClickMenu(Window window, string name)
    {
        var guideMenu = window.FindControl<MenuItem>("DrawingGuidesMenu")!;
        var boxMenu = guideMenu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "3D Perspective Box");
        boxMenu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == name)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static Point At(Window window, DocumentView view, float x, float y) =>
        view.TranslatePoint(new Point(view.PanX + x * view.Zoom, view.PanY + y * view.Zoom), window)!.Value;
}
