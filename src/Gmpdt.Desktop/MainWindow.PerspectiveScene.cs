// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool perspectiveSceneDialogOpen;
    private (Document Document, PerspectiveScene Scene, int Selected)? scenePreview;

    private void InitializePerspectiveScenes(MenuItem menu)
    {
        var edit = new MenuItem { Header = "3D Perspective _Scene…" };
        AutomationProperties.SetName(edit, "3D Perspective Scene");
        edit.Click += async (_, _) => await EditPerspectiveScene();
        var remove = new MenuItem { Header = "Remove 3D Perspective Scene" };
        remove.Click += (_, _) =>
        {
            if (ActiveDrawingGuides is { } guides) guides.Scene = null;
            view.InvalidateVisual();
        };
        menu.Items.Add(edit);
        menu.Items.Add(remove);
        menu.SubmenuOpened += (_, _) =>
        {
            edit.IsEnabled = ActiveDrawingGuides != null && !HasCanvasDraft;
            remove.IsEnabled = ActiveDrawingGuides?.Scene != null;
        };
    }

    internal async Task EditPerspectiveScene()
    {
        if (perspectiveSceneDialogOpen || windowClosed || HasCanvasDraft || doc is not { } document ||
            ActiveDrawingGuides is not { } guides) return;
        var tab = activeTab;
        CancelDrawingGuidePlacement();
        EndInteractions();
        if (!StillOnDocument(tab, document)) return;
        var scene = guides.Scene ?? PerspectiveScene.Default();
        var objects = new List<PerspectiveSceneObject>(scene.Objects);
        var objectList = new ComboBox { MinWidth = 170 };
        AutomationProperties.SetName(objectList, "Scene objects");
        var objectFields = new StackPanel { Spacing = 5 };
        var cameraFields = new StackPanel { Spacing = 5 };
        var preview = new PerspectiveSceneDiagram(document.W, document.H) { MinWidth = 230, MinHeight = 265 };
        AutomationProperties.SetName(preview, "Perspective scene preview");
        var addBox = new Button { Content = "Add box" };
        var addPlane = new Button { Content = "Add plane" };
        var remove = new Button { Content = "Remove selected" };
        var objectButtons = new WrapPanel { ItemSpacing = 5, LineSpacing = 5, Children = { addBox, addPlane, remove } };
        objectFields.Children.Add(objectList);
        objectFields.Children.Add(objectButtons);

        var x = Field(objectFields, "Object X", 0, -12, 12);
        var y = Field(objectFields, "Object Y", 0, -12, 12);
        var z = Field(objectFields, "Object Z", 0, -12, 12);
        var width = Field(objectFields, "Object width", 1, .1m, 8);
        var height = Field(objectFields, "Object height", 1, .1m, 8);
        var depth = Field(objectFields, "Object depth", 1, .1m, 8);
        var yaw = Field(objectFields, "Object yaw", 0, -180, 180);
        var pitch = Field(objectFields, "Object pitch", 0, -180, 180);
        var roll = Field(objectFields, "Object roll", 0, -180, 180);

        var cameraYaw = Field(cameraFields, "Camera yaw", scene.Camera.Yaw, -180, 180);
        var cameraPitch = Field(cameraFields, "Camera pitch", scene.Camera.Pitch, -180, 180);
        var cameraRoll = Field(cameraFields, "Camera roll", scene.Camera.Roll, -180, 180);
        var cameraDistance = Field(cameraFields, "Camera distance", scene.Camera.Distance, 1, 28);
        var cameraFov = Field(cameraFields, "Camera field of view", scene.Camera.FieldOfView, 20, 100);
        var frameX = Field(cameraFields, "Frame center X (%)", scene.Camera.FrameX * 100, -200, 300);
        var frameY = Field(cameraFields, "Frame center Y (%)", scene.Camera.FrameY * 100, -200, 300);

        var tabs = new TabControl
        {
            Items =
            {
                new TabItem { Header = "Objects", Content = new ScrollViewer { Content = objectFields } },
                new TabItem { Header = "Camera", Content = new ScrollViewer { Content = cameraFields } },
            },
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("285,*"), ColumnSpacing = 12, Children = { tabs, preview },
        };
        Grid.SetColumn(preview, 1);
        var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var hint = new TextBlock
        {
            Text = "All objects use the same camera. Start a brush or eraser stroke within 8 screen pixels of a wireframe or its center to snap to that object's axes. Save the scene or recall only its camera in Guide Presets.",
            TextWrapping = TextWrapping.Wrap,
        };
        var dialog = new Window
        {
            Title = "3D Perspective Scene", Width = 702, Height = 590, MinWidth = 580, MinHeight = 435,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Content = new DockPanel { Margin = new Thickness(16), LastChildFill = true },
        };
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0), Spacing = 8, Children = { cancel, apply },
        };
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        var dock = (DockPanel)dialog.Content;
        dock.Children.Add(hint); dock.Children.Add(footer); dock.Children.Add(grid);

        bool loading = false;
        PerspectiveScene Current() => new(new PerspectiveSceneCamera(
            Read(cameraYaw, scene.Camera.Yaw), Read(cameraPitch, scene.Camera.Pitch), Read(cameraRoll, scene.Camera.Roll),
            Read(cameraDistance, scene.Camera.Distance), Read(cameraFov, scene.Camera.FieldOfView),
            Read(frameX, scene.Camera.FrameX * 100) / 100, Read(frameY, scene.Camera.FrameY * 100) / 100), objects.ToArray());

        void Refresh()
        {
            var value = Current();
            apply.IsEnabled = value.IsValid();
            addBox.IsEnabled = addPlane.IsEnabled = objects.Count < PerspectiveScene.MaximumObjects;
            remove.IsEnabled = objects.Count > 1;
            if (!apply.IsEnabled) return;
            scenePreview = (document, value, objectList.SelectedIndex);
            preview.SetProjection(value.Project(document.W, document.H), objectList.SelectedIndex);
            view.InvalidateVisual();
        }

        void Choose(int index, bool replaceTerms)
        {
            index = Math.Clamp(index, 0, objects.Count - 1);
            var item = objects[index];
            loading = true;
            try
            {
                if (replaceTerms)
                {
                    objectList.ItemsSource = objects.Select((p, i) => $"{i + 1}. {p.Kind}").ToArray();
                    objectList.SelectedIndex = index;
                }
                x.Value = (decimal)item.X; y.Value = (decimal)item.Y; z.Value = (decimal)item.Z;
                width.Value = (decimal)item.Width; height.Value = (decimal)item.Height; depth.Value = (decimal)item.Depth;
                depth.IsEnabled = item.Kind == PerspectiveScenePrimitive.Box;
                yaw.Value = (decimal)item.Yaw; pitch.Value = (decimal)item.Pitch; roll.Value = (decimal)item.Roll;
            }
            finally { loading = false; }
            Refresh();
        }

        objectList.SelectionChanged += (_, _) =>
        {
            if (!loading && objectList.SelectedIndex >= 0) Choose(objectList.SelectedIndex, false);
        };
        foreach (var field in new[] { x, y, z, width, height, depth, yaw, pitch, roll })
            field.ValueChanged += (_, _) =>
            {
                int i = objectList.SelectedIndex;
                if (loading || i < 0) return;
                var item = objects[i];
                objects[i] = item with
                {
                    X = Read(x, item.X), Y = Read(y, item.Y), Z = Read(z, item.Z),
                    Width = Read(width, item.Width), Height = Read(height, item.Height), Depth = Read(depth, item.Depth),
                    Yaw = Read(yaw, item.Yaw), Pitch = Read(pitch, item.Pitch), Roll = Read(roll, item.Roll),
                };
                Refresh();
            };
        foreach (var field in new[] { cameraYaw, cameraPitch, cameraRoll, cameraDistance, cameraFov, frameX, frameY })
            field.ValueChanged += (_, _) => Refresh();

        addBox.Click += (_, _) => Add(PerspectiveScenePrimitive.Box);
        addPlane.Click += (_, _) => Add(PerspectiveScenePrimitive.Plane);
        remove.Click += (_, _) =>
        {
            if (!remove.IsEnabled || objectList.SelectedIndex < 0) return;
            int i = objectList.SelectedIndex;
            objects.RemoveAt(i);
            Choose(Math.Min(i, objects.Count - 1), true);
        };
        apply.Click += (_, _) => { var choice = Current(); if (choice.IsValid()) dialog.Close(choice); };
        cancel.Click += (_, _) => dialog.Close();

        perspectiveSceneDialogOpen = true;
        try
        {
            Choose(0, true);
            var chosen = await dialog.ShowDialog<PerspectiveScene?>(this);
            if (chosen != null && StillOnDocument(tab, document))
            {
                guides.Scene = chosen;
                guides.Visible = true;
            }
        }
        finally
        {
            perspectiveSceneDialogOpen = false;
            scenePreview = null;
            if (!windowClosed) view.InvalidateVisual();
        }

        void Add(PerspectiveScenePrimitive kind)
        {
            if (objects.Count >= PerspectiveScene.MaximumObjects) return;
            int i = objects.Count;
            var item = kind == PerspectiveScenePrimitive.Box
                ? new PerspectiveSceneObject(kind, X: (i % 2 == 1 ? 1 : -1) * ((i + 1) / 2) * 1.25f)
                : new PerspectiveSceneObject(kind, Y: -.65f, Width: 3.5f, Height: 3.5f, Pitch: 90);
            objects.Add(item);
            Choose(i, true);
        }

        static float Read(NumericUpDown field, float fallback) => field.Value is decimal value ? (float)value : fallback;

        static NumericUpDown Field(Panel panel, string label, float initial, decimal min, decimal max)
        {
            var field = RulerNumber((decimal)initial, min, max, "0.##");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,112"), ColumnSpacing = 8 };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(field, 1);
            row.Children.Add(field);
            panel.Children.Add(row);
            AutomationProperties.SetName(field, label);
            return field;
        }
    }

    private void RenderPerspectiveScene(DrawingContext context, Document document, CanvasDrawingGuides guides)
    {
        var transient = scenePreview is { } active && ReferenceEquals(active.Document, document) ? scenePreview : null;
        var scene = transient?.Scene ?? (guides.Visible ? guides.Scene : null);
        if (scene == null) return;
        using (context.PushClip(view.ImageRect))
            PerspectiveSceneDiagram.Draw(context, scene.Project(document.W, document.H), transient?.Selected ?? -1,
                point => RulerToView(point.X, point.Y));
    }
}

internal sealed class PerspectiveSceneDiagram(int width, int height) : Control
{
    private static readonly IBrush Paper = new SolidColorBrush(Color.FromRgb(27, 30, 35));
    private static readonly Pen[] Ordinary = Pens(1.2, 185);
    private static readonly Pen[] Selected = Pens(2, 255);
    private ProjectedSceneObject[] projection = Array.Empty<ProjectedSceneObject>();
    private int selected;

    internal void SetProjection(ProjectedSceneObject[] objects, int index)
    {
        projection = objects;
        selected = index;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double scale = Math.Min((Bounds.Width - 10) / width, (Bounds.Height - 10) / height);
        if (scale <= 0) return;
        var page = new Rect((Bounds.Width - width * scale) * .5, (Bounds.Height - height * scale) * .5, width * scale, height * scale);
        context.FillRectangle(Paper, page);
        using (context.PushClip(page))
            Draw(context, projection, selected, point => new Point(page.X + point.X * scale, page.Y + point.Y * scale));
    }

    internal static void Draw(DrawingContext context, ProjectedSceneObject[] objects, int selected, Func<SD.PointF, Point> map)
    {
        for (int i = 0; i < objects.Length; i++)
            if (i != selected) DrawObject(objects[i], Ordinary);
        if (selected >= 0 && selected < objects.Length) DrawObject(objects[selected], Selected);

        void DrawObject(ProjectedSceneObject value, Pen[] palette)
        {
            foreach (var edge in value.Edges) context.DrawLine(palette[edge.Axis], map(edge.A), map(edge.B));
            if (value.Center is { } center) context.DrawEllipse(null, palette[0], map(center), 3, 3);
        }
    }

    private static Pen[] Pens(double width, byte alpha) =>
    [
        new(new SolidColorBrush(Color.FromArgb(alpha, 244, 113, 135)), width),
        new(new SolidColorBrush(Color.FromArgb(alpha, 105, 218, 164)), width),
        new(new SolidColorBrush(Color.FromArgb(alpha, 120, 169, 250)), width),
    ];
}
