// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly Pen[] PerspectiveBoxPens =
    [
        new(new SolidColorBrush(Color.FromRgb(244, 113, 135)), 1.5),
        new(new SolidColorBrush(Color.FromRgb(105, 218, 164)), 1.5),
        new(new SolidColorBrush(Color.FromRgb(120, 169, 250)), 1.5),
    ];
    private static readonly Pen[] PerspectiveAxisPens =
    [
        new(new SolidColorBrush(Color.FromArgb(115, 244, 113, 135)), 1, DashStyle.Dash),
        new(new SolidColorBrush(Color.FromArgb(115, 105, 218, 164)), 1, DashStyle.Dash),
        new(new SolidColorBrush(Color.FromArgb(115, 120, 169, 250)), 1, DashStyle.Dash),
    ];
    private (Document Document, PerspectiveBoxGuide Box)? perspectiveBoxPreview;
    private Document? perspectiveBoxMoveDocument;
    private bool perspectiveBoxDialogOpen;

    private void InitializePerspectiveBoxGuides(MenuItem drawingGuidesMenu)
    {
        var submenu = new MenuItem { Header = "3D Perspective _Box" };
        AutomationProperties.SetName(submenu, "3D Perspective Box");
        var configure = AddCommand("Configure Perspective Box…");
        configure.Click += async (_, _) => await ConfigurePerspectiveBoxGuide();
        var move = AddCommand("Move Perspective Box Center");
        move.Click += (_, _) => ArmPerspectiveBoxMove();
        var remove = AddCommand("Remove Perspective Box");
        remove.Click += (_, _) =>
        {
            CancelDrawingGuidePlacement();
            if (ActiveDrawingGuides is { } guides) guides.Box = null;
            view.InvalidateVisual();
        };
        submenu.Items.Add(new Separator());
        submenu.Items.Add(new MenuItem { Header = "Session only · not saved in guide presets", IsEnabled = false });
        drawingGuidesMenu.Items.Add(submenu);

        submenu.SubmenuOpened += (_, _) =>
        {
            configure.IsEnabled = doc != null && !HasCanvasDraft;
            move.IsEnabled = configure.IsEnabled && ActiveDrawingGuides?.Box != null;
            remove.IsEnabled = ActiveDrawingGuides?.Box != null;
        };

        MenuItem AddCommand(string title)
        {
            var item = new MenuItem { Header = title };
            AutomationProperties.SetName(item, title);
            submenu.Items.Add(item);
            return item;
        }
    }

    internal async Task ConfigurePerspectiveBoxGuide()
    {
        if (perspectiveBoxDialogOpen || windowClosed || HasCanvasDraft || doc is not { } document ||
            ActiveDrawingGuides is not { } guides) return;
        CancelDrawingGuidePlacement();
        EndInteractions();
        var original = guides.Box ?? PerspectiveBoxGuide.Default(new SD.PointF(document.W / 2f, document.H / 2f), document.W, document.H);
        var yaw = RulerNumber((decimal)original.Yaw, -180, 180, "0.#");
        var pitch = RulerNumber((decimal)original.Pitch, -180, 180, "0.#");
        var roll = RulerNumber((decimal)original.Roll, -180, 180, "0.#");
        var depth = RulerNumber((decimal)original.Depth, 10, 200, "0.#");
        var distance = RulerNumber((decimal)original.Distance, 2.5m, 12, "0.##");
        var scale = RulerNumber((decimal)Math.Clamp(original.Scale, 1, 16384), 1, 16384, "0.#");
        var fov = RulerNumber((decimal)original.FieldOfView, 20, 100, "0.#");
        var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 7 };
        panel.Children.Add(new TextBlock
        {
            Text = "Rotate the wireframe and adjust its camera. Start a brush or eraser stroke within 8 screen pixels of the box or its center to follow a projected axis.",
            TextWrapping = TextWrapping.Wrap
        });
        AddField("Box yaw (degrees)", yaw);
        AddField("Box pitch (degrees)", pitch);
        AddField("Box roll (degrees)", roll);
        AddField("Box depth (%)", depth);
        AddField("Box camera distance", distance);
        AddField("Box scale (canvas pixels)", scale);
        AddField("Box field of view (degrees)", fov);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { apply, cancel }
        });
        var dialog = new Window
        {
            Title = "3D Perspective Box", Width = 400, Height = 462,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = panel }
        };
        apply.Click += (_, _) => dialog.Close(ReadBox());
        cancel.Click += (_, _) => dialog.Close();
        perspectiveBoxDialogOpen = true;
        try
        {
            RefreshPreview();
            var result = await dialog.ShowDialog<PerspectiveBoxGuide?>(this);
            if (!windowClosed && doc == document && result is { } value)
            {
                guides.Box = value;
                guides.Visible = true;
            }
        }
        finally
        {
            perspectiveBoxPreview = null;
            perspectiveBoxDialogOpen = false;
            if (!windowClosed) view.InvalidateVisual();
        }

        void AddField(string label, NumericUpDown field)
        {
            AutomationProperties.SetName(field, label);
            field.ValueChanged += (_, _) => RefreshPreview();
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,150"), Margin = new Thickness(0, 1) };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(field, 1);
            row.Children.Add(field);
            panel.Children.Add(row);
        }

        PerspectiveBoxGuide ReadBox() => original with
        {
            Yaw = (float)(yaw.Value ?? (decimal)original.Yaw), Pitch = (float)(pitch.Value ?? (decimal)original.Pitch),
            Roll = (float)(roll.Value ?? (decimal)original.Roll), Depth = (float)(depth.Value ?? (decimal)original.Depth),
            Distance = (float)(distance.Value ?? (decimal)original.Distance), Scale = (float)(scale.Value ?? (decimal)original.Scale),
            FieldOfView = (float)(fov.Value ?? (decimal)original.FieldOfView),
        };
        void RefreshPreview()
        {
            perspectiveBoxPreview = (document, ReadBox());
            view.InvalidateVisual();
        }
    }

    private void ArmPerspectiveBoxMove()
    {
        if (doc == null || HasCanvasDraft || ActiveDrawingGuides is not { Box: { } box } guides) return;
        CancelDrawingGuidePlacement();
        EndInteractions();
        perspectiveBoxMoveDocument = doc;
        perspectiveBoxPreview = (doc, box);
        guides.Visible = true;
        view.Focus();
        this.FindControl<TextBlock>("StatusLeft")!.Text = "Click to move the perspective box center (Esc cancels)";
        view.InvalidateVisual();
    }

    private bool CancelPerspectiveBoxMove()
    {
        if (perspectiveBoxMoveDocument == null) return false;
        perspectiveBoxMoveDocument = null;
        perspectiveBoxPreview = null;
        return true;
    }

    private bool HandlePerspectiveBoxMove(PointerEventArgs e)
    {
        if (perspectiveBoxMoveDocument == null || perspectiveBoxMoveDocument != doc ||
            ActiveDrawingGuides?.Box is not { } box) return false;
        if (view.ToImage(e.GetPosition(view)) is { } point)
        {
            perspectiveBoxPreview = (perspectiveBoxMoveDocument, box with { Center = point });
            view.InvalidateVisual();
        }
        return true;
    }

    private bool HandlePerspectiveBoxPress(PointerPressedEventArgs e)
    {
        if (perspectiveBoxMoveDocument == null || perspectiveBoxMoveDocument != doc ||
            ActiveDrawingGuides is not { Box: { } box } guides) return false;
        var update = e.GetCurrentPoint(view).Properties.PointerUpdateKind;
        if (update == PointerUpdateKind.RightButtonPressed) CancelDrawingGuidePlacement();
        else if (update == PointerUpdateKind.LeftButtonPressed && view.ToImage(e.GetPosition(view)) is { } point)
        {
            guides.Box = box with { Center = point };
            CancelDrawingGuidePlacement();
        }
        return update is PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.RightButtonPressed;
    }

    private void RenderPerspectiveBoxGuide(DrawingContext context, Document document, CanvasDrawingGuides guides)
    {
        var box = perspectiveBoxPreview is { } preview && preview.Document == document
            ? preview.Box : guides.Visible ? guides.Box : null;
        if (!box.HasValue) return;
        var projection = box.Value.Project();
        using (context.PushClip(view.ImageRect))
        {
            var from = RulerToView(projection.Center.X, projection.Center.Y);
            float rayLength = Math.Max(document.W, document.H) * 2f;
            for (int i = 0; i < projection.Axes.Length; i++)
            {
                var direction = projection.Axes[i].DirectionAt(projection.Center);
                if (direction == System.Numerics.Vector2.Zero) continue;
                var a = RulerToView(projection.Center.X - direction.X * rayLength, projection.Center.Y - direction.Y * rayLength);
                var b = RulerToView(projection.Center.X + direction.X * rayLength, projection.Center.Y + direction.Y * rayLength);
                context.DrawLine(PerspectiveAxisPens[i], a, b);
            }
            var transformed = new Point[projection.Vertices.Length];
            for (int i = 0; i < transformed.Length; i++)
                transformed[i] = RulerToView(projection.Vertices[i].X, projection.Vertices[i].Y);
            foreach (var edge in PerspectiveBoxProjection.Edges)
                context.DrawLine(PerspectiveBoxPens[edge.Axis], transformed[edge.A], transformed[edge.B]);
            context.DrawEllipse(null, GuidePreviewPen, from, 4, 4);
        }

        // Mark finite vanishing points only when they fit in the viewport, not the image.
        var viewport = new Rect(view.Bounds.Size);
        using (context.PushClip(viewport))
            for (int i = 0; i < projection.Axes.Length; i++)
                if (projection.Axes[i].VanishingPoint is { } vp)
                {
                    var point = RulerToView(vp.X, vp.Y);
                    if (viewport.Contains(point))
                        context.DrawEllipse(null, PerspectiveBoxPens[i], point, 4, 4);
                }
    }
}
