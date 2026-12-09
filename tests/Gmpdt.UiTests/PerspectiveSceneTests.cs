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
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class PerspectiveSceneTests
{
    [Fact]
    public void BoxesShareVanishingAxesWhilePlanesHaveTwoLocalAxes()
    {
        var scene = new PerspectiveScene(new PerspectiveSceneCamera(), new[]
        {
            new PerspectiveSceneObject(PerspectiveScenePrimitive.Box, X: -1.2f),
            new PerspectiveSceneObject(PerspectiveScenePrimitive.Box, X: 1.7f, Z: 2.5f, Width: 2),
            new PerspectiveSceneObject(PerspectiveScenePrimitive.Plane, Y: -.6f, Width: 4, Height: 3, Pitch: 90),
        });
        var projected = scene.Project(800, 600);
        Assert.Equal(3, projected.Length);
        Assert.Equal(12, projected[0].Edges.Length);
        Assert.Equal(12, projected[1].Edges.Length);
        Assert.Equal(4, projected[2].Edges.Length);
        Assert.Equal(2, projected[2].Axes.Length);
        Assert.NotEqual(projected[0].Center, projected[1].Center);
        Assert.NotNull(projected[0].Axes[0].VanishingPoint);
        Assert.Equal(projected[0].Axes, projected[1].Axes);
        foreach (var obj in projected)
            foreach (var edge in obj.Edges)
            {
                var axis = obj.Axes[edge.Axis].DirectionAt(edge.A);
                var dir = edge.B - new SD.SizeF(edge.A.X, edge.A.Y);
                float length = MathF.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
                Assert.InRange(MathF.Abs(axis.X * dir.Y - axis.Y * dir.X) / length, 0, .0001f);
            }
        var modified = (scene with { Objects = new[] { scene.Objects[0], scene.Objects[1] with { X = 2f }, scene.Objects[2] } }).Project(800, 600);
        Assert.Equal(projected[0].Edges, modified[0].Edges);
        Assert.NotEqual(projected[1].Center, modified[1].Center);
    }

    [Fact]
    public void NearPlaneIsClippedAndClosestObjectSuppliesFixedSnap()
    {
        var scene = new PerspectiveScene(new PerspectiveSceneCamera(Yaw: 0, Pitch: 0, Distance: 4, FieldOfView: 60), new[]
        {
            new PerspectiveSceneObject(PerspectiveScenePrimitive.Box, X: -2, Z: 0),
            new PerspectiveSceneObject(PerspectiveScenePrimitive.Plane, X: 2, Z: 0, Roll: 45),
            new PerspectiveSceneObject(PerspectiveScenePrimitive.Box, Z: -3.8f),
            new PerspectiveSceneObject(PerspectiveScenePrimitive.Box, Z: -8),
        });
        var projections = scene.Project(800, 600);
        Assert.InRange(projections[2].Edges.Length, 1, 11);
        foreach (var edge in projections[2].Edges)
        {
            Assert.True(float.IsFinite(edge.A.X) && float.IsFinite(edge.A.Y));
            Assert.True(float.IsFinite(edge.B.X) && float.IsFinite(edge.B.Y));
        }
        Assert.Empty(projections[3].Edges);
        Assert.Null(projections[3].Center);

        var guides = new CanvasDrawingGuides { Scene = scene with { Objects = scene.Objects.Take(2).ToArray() } };
        var box = Assert.IsType<SD.PointF>(projections[0].Center);
        var boxStroke = Assert.IsType<CanvasGuideProjection>(guides.Begin(box, 1, 800, 600));
        Assert.Equal(new SD.PointF(box.X + 25, box.Y), boxStroke.Map(new SD.PointF(box.X + 25, box.Y + 3)));
        var plane = Assert.IsType<SD.PointF>(projections[1].Center);
        var stroke = Assert.IsType<CanvasGuideProjection>(guides.Begin(plane, 1, 800, 600));
        var first = stroke.Map(new SD.PointF(plane.X + 25, plane.Y - 2));
        Assert.InRange(MathF.Abs(MathF.Abs(first.X - plane.X) - MathF.Abs(first.Y - plane.Y)), 0, .001f);
        var second = stroke.Map(new SD.PointF(plane.X + 3, plane.Y + 100));
        Assert.InRange(MathF.Abs((first.X - plane.X) * (second.Y - plane.Y) -
            (first.Y - plane.Y) * (second.X - plane.X)), 0, .004f);
        Assert.Null(guides.Begin(new SD.PointF(20, 35), 2, 800, 600));
    }

    [Fact]
    public void GuidePresetSerializationRetainsSceneAndValidatesBounds()
    {
        var storage = Directory.CreateTempSubdirectory("gmpdt-3dscene-");
        try
        {
            var path = Path.Combine(storage.FullName, "guides.json");
            var store = new DrawingGuideProfileStore(path);
            var guides = new CanvasDrawingGuides();
            store.Add(DrawingGuideProfile.Capture("Legacy without scene", guides, 800, 600));
            Assert.DoesNotContain("\"Scene\"", File.ReadAllText(path));
            guides.Scene = PerspectiveScene.Default();
            store.Add(DrawingGuideProfile.Capture("Camera and box", guides, 800, 600));
            var records = new DrawingGuideProfileStore(path).List();
            Assert.Null(records[0].Scene);
            Assert.Equal(guides.Scene.Camera, records[1].Scene!.Camera);
            Assert.Equal(guides.Scene.Objects, records[1].Scene!.Objects);
            var other = new CanvasDrawingGuides();
            records[1].ApplyTo(other, 1000, 850);
            Assert.Equal(records[1].Scene!.Camera, other.Scene!.Camera);
            var invalid = records[1] with
            {
                Name = "Invalid depth", Scene = new PerspectiveScene(new(),
                    new[] { new PerspectiveSceneObject(PerspectiveScenePrimitive.Box, Depth: 100) }),
            };
            Assert.False(invalid.IsValid());
            Assert.Throws<InvalidDataException>(() => store.Add(invalid));
            Assert.Equal(2, store.List().Count);
        }
        finally { storage.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task DialogCanBuildEditAndRecallCameraWithoutTouchingDocument()
    {
        var storage = Directory.CreateTempSubdirectory("gmpdt-3dscene-ui-");
        var window = new MainWindow { GuideProfileStore = new DrawingGuideProfileStore(Path.Combine(storage.FullName, "guides.json")) };
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            int history = document.HI;
            var pixels = Px.Get(document.Composite());
            var guides = window.ActiveDrawingGuides!;
            var work = window.EditPerspectiveScene();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            Click(dialog, "Add box");
            Click(dialog, "Cancel");
            await work;
            Assert.Null(guides.Scene);

            work = window.EditPerspectiveScene();
            dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            Click(dialog, "Add box");
            Click(dialog, "Add box");
            Click(dialog, "Remove selected");
            Click(dialog, "Add plane");
            Field<NumericUpDown>(dialog, "Object width").Value = 4.25m;
            Assert.False(Field<NumericUpDown>(dialog, "Object depth").IsEnabled);
            dialog.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
            Realize(dialog);
            Field<NumericUpDown>(dialog, "Camera field of view").Value = 65;
            Click(dialog, "Apply");
            await work;
            var scene = Assert.IsType<PerspectiveScene>(guides.Scene);
            Assert.Equal(new[] { PerspectiveScenePrimitive.Box, PerspectiveScenePrimitive.Box, PerspectiveScenePrimitive.Plane },
                scene.Objects.Select(obj => obj.Kind));
            Assert.Equal(4.25f, scene.Objects[2].Width);
            Assert.Equal(65, scene.Camera.FieldOfView);
            window.GuideProfileStore!.Add(DrawingGuideProfile.Capture("Recalled view", guides, document.W, document.H));

            var changedObjects = scene.Objects.Take(2).ToArray();
            guides.Scene = scene with { Camera = scene.Camera with { FieldOfView = 40 }, Objects = changedObjects };
            var profileWork = window.ShowDrawingGuideProfiles();
            dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            Field<ListBox>(dialog, "Saved guide presets").SelectedIndex = 0;
            Click(dialog, "Apply Camera Only");
            await profileWork;
            Assert.Equal(65, guides.Scene!.Camera.FieldOfView);
            Assert.Same(changedObjects, guides.Scene.Objects);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.Equal(pixels, Px.Get(document.Composite()));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            storage.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void CanvasBrushStartsOnSceneWireframeAndKeepsItsAxisUntilRelease()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var document = view.Document;
            Realize(window);
            var camera = new PerspectiveSceneCamera(Yaw: 0, Pitch: 0,
                FrameX: 150.5f / document.W, FrameY: 160.5f / document.H);
            window.ActiveDrawingGuides!.Scene = new PerspectiveScene(camera,
                new[] { new PerspectiveSceneObject(PerspectiveScenePrimitive.Plane) });
            int history = document.HI;
            var from = At(150.5, 160.5);
            var to = At(220.5, 185.5);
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

            Point At(double x, double y) =>
                view.TranslatePoint(new Point(view.PanX + x * view.Zoom, view.PanY + y * view.Zoom), window)!.Value;
        }
        finally { window.Close(); }
    }

    private static T Field<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(x => AutomationProperties.GetName(x) == name);

    private static void Click(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(x => Equals(x.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }
}
