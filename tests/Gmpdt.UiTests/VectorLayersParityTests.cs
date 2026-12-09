// SPDX-License-Identifier: GPL-3.0-or-later
using System;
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

public sealed class VectorLayersParityTests
{
    [AvaloniaFact]
    public void VectorLineUsesDedicatedLayerReopensAndCancelKeepsMetadata()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp))
                graphics.Clear(SD.Color.Transparent);
            document.Active.Settings = document.Active.Settings with
            {
                FolderId = "folder-1",
                FolderName = "Sketch",
            };
            document.Commit("Fixture");
            document.MarkSaved();

            Render(window);
            window.FindControl<ToggleButton>("VectorLayerToggle")!.IsChecked = true;
            SelectShape(window, 0);
            Assert.Equal("Line", window.FindControl<TextBlock>("CurrentTool")!.Text);
            int history = document.HI;

            // The preview must render without touching the document.
            var start = ImagePoint(window, view, 40, 40);
            var end = ImagePoint(window, view, 160, 110);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history, document.HI);
            Assert.Single(document.Layers);
            Assert.All(Px.Get(document.Active.Bmp), argb => Assert.Equal(0, argb >>> 24));
            Assert.True(window.FindControl<Button>("FinishEditAction")!.IsEnabled);

            window.MouseUp(end, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, document.Layers.Count);
            Assert.Equal(history + 1, document.HI);
            Assert.Equal("Line", document.Active.Name);
            Assert.Equal("Sketch", document.Active.Settings.FolderName);
            Assert.Equal("folder-1", document.Active.Settings.FolderId);
            var model = Assert.IsType<ShapeLayerData>(document.Active.Settings.Shape);
            Assert.Equal(0, model.Kind);
            Assert.Equal(PaintClone.OriginalShapeGeometry.Names[0], document.Active.Name);
            Assert.Contains(Px.Get(document.Active.Bmp), argb => (argb >>> 24) != 0);

            document.MarkSaved();
            Assert.True(window.OpenVectorLayer());
            Assert.True(window.HasVectorDraft);
            Assert.Equal("Line", window.FindControl<TextBlock>("CurrentTool")!.Text);
            Assert.Same(model, document.Active.Settings.Shape);

            // Escape cancels the reopened draft without mutating history, layers or metadata.
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.HasVectorDraft);
            Assert.Equal(history + 1, document.HI);
            Assert.Equal(2, document.Layers.Count);
            Assert.False(document.Dirty);
            Assert.Same(model, document.Active.Settings.Shape);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void VectorFreeformReopensAndRecommitPreservesMetadataInOneUndo()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp))
                graphics.Clear(SD.Color.Transparent);
            document.Commit("Fixture");
            document.MarkSaved();

            Render(window);
            window.FindControl<ToggleButton>("VectorLayerToggle")!.IsChecked = true;
            SelectShape(window, 4);
            Assert.Equal("Freeform Shape", window.FindControl<TextBlock>("CurrentTool")!.Text);
            int history = document.HI;

            var points = new[]
            {
                ImagePoint(window, view, 60, 60), ImagePoint(window, view, 120, 70),
                ImagePoint(window, view, 155, 130), ImagePoint(window, view, 70, 155),
            };
            window.MouseDown(points[0], MouseButton.Left);
            for (int index = 1; index < points.Length; index++)
                window.MouseMove(points[index], RawInputModifiers.LeftMouseButton);
            window.MouseUp(points[^1], MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, document.Layers.Count);
            Assert.Equal(history + 1, document.HI);
            Assert.Equal("Freeform Shape", document.Active.Name);
            var model = Assert.IsType<ShapeLayerData>(document.Active.Settings.Shape);
            Assert.Equal(4, model.Kind);
            Assert.True(model.Geometry.Length > 14);
            Assert.Contains(Px.Get(document.Active.Bmp), argb => (argb >>> 24) != 0);

            // Reopening and immediately committing must preserve the exact stored metadata and
            // add exactly one history entry.
            Assert.True(window.OpenVectorLayer());
            Assert.True(window.HasVectorDraft);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, document.Layers.Count);
            Assert.Equal(history + 2, document.HI);
            var committed = Assert.IsType<ShapeLayerData>(document.Active.Settings.Shape);
            Assert.Equal(model.Kind, committed.Kind);
            Assert.Equal(model.First, committed.First);
            Assert.Equal(model.Second, committed.Second);
            Assert.Equal(model.Fill, committed.Fill);
            Assert.Equal(model.Dash, committed.Dash);
            Assert.Equal(model.Antialias, committed.Antialias);
            Assert.Equal(model.Curve, committed.Curve);
            Assert.Equal(model.Width, committed.Width, 3);
            Assert.Equal(model.X, committed.X, 3);
            Assert.Equal(model.Y, committed.Y, 3);
            Assert.Equal(model.W, committed.W, 3);
            Assert.Equal(model.H, committed.H, 3);
            Assert.Equal(model.Geometry.Length, committed.Geometry.Length);
            for (int index = 0; index < model.Geometry.Length; index++)
                Assert.Equal(model.Geometry[index], committed.Geometry[index], 3);

            document.Undo();
            Assert.Equal(history + 1, document.HI);
            Assert.Equal(model, document.Active.Settings.Shape);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void WithoutEditableToggleShapesStayRasterizedOnTheActiveLayer()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp))
                graphics.Clear(SD.Color.Transparent);
            document.Commit("Fixture");
            document.MarkSaved();

            Render(window);
            window.FindControl<ToggleButton>("VectorLayerToggle")!.IsChecked = false;
            SelectShape(window, 1);
            Assert.Equal("Rectangle", window.FindControl<TextBlock>("CurrentTool")!.Text);
            int history = document.HI;

            var start = ImagePoint(window, view, 40, 40);
            var end = ImagePoint(window, view, 150, 120);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Single(document.Layers);
            Assert.Equal(history + 1, document.HI);
            Assert.Null(document.Active.Settings.Shape);
            Assert.Equal("Background", document.Active.Name);
            Assert.Contains(Px.Get(document.Active.Bmp), argb => (argb >>> 24) != 0);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    private static void SelectShape(MainWindow window, int index)
    {
        // O selects the first shape (Line) from the brush tool; the preset then picks the kind.
        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        window.FindControl<ComboBox>("ShapePreset")!.SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var _ = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static Point ImagePoint(Window window, DocumentView view, int x, int y) =>
        view.TranslatePoint(new Point(view.PanX + x * view.Zoom, view.PanY + y * view.Zoom), window)!.Value;
}
