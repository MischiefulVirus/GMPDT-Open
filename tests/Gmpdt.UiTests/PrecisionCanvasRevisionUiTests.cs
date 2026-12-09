// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionCanvasRevisionUiTests
{
    private static readonly (ushort R, ushort G, ushort B, ushort A) Clear = (0, 0, 0, 0);
    private static readonly (ushort R, ushort G, ushort B, ushort A) First = (0x1234, 0xABCD, 0x6789, 65535);
    private static readonly (ushort R, ushort G, ushort B, ushort A) Second = (0x1235, 0xABCD, 0x6789, 65535);
    private static readonly (ushort R, ushort G, ushort B, ushort A) Third = (0x1236, 0xABCD, 0x6789, 65535);

    [AvaloniaFact]
    public void SeveralRealStrokesKeepExactLowBytesThroughUndoRedoAndBranching()
    {
        using var ui = new PrecisionUi(new HighDepthProject(HighDepthPng.Blank(128, 128), "Base"));
        var untouched = ui.Current;
        Assert.False(ui.Dirty);
        Assert.False(ui.Button("Undo").IsEnabled);
        Assert.False(ui.Button("Redo").IsEnabled);

        ui.Paint(12, 13, "1234ABCD6789");
        var first = ui.Current;
        ui.Paint(90, 92, "1235ABCD6789");
        var second = ui.Current;
        ui.Paint(12, 13, "1236ABCD6789");
        var third = ui.Current;
        Assert.Equal(1, first[0].Image.SharedTileCount(second[0].Image));
        Assert.Equal(1, second[0].Image.SharedTileCount(third[0].Image));
        var seen = new System.Collections.Generic.HashSet<object>(ReferenceEqualityComparer.Instance);
        Assert.Equal(64 * 64 * 4 * sizeof(ushort) * 2, second.CountNewTileBytes(seen));
        Assert.Equal(64 * 64 * 4 * sizeof(ushort), third.CountNewTileBytes(seen));
        Assert.True(ui.Dirty);
        ui.Inspect(12, 13, Third);
        ui.Inspect(90, 92, Second);

        // The first and third colors collapse to the same 8-bit display bytes.
        // Exercise layout/preview and the actual project encoder, not a screen readback.
        ui.Render();
        var reopened = RoundTrip(third);
        Assert.Equal(Third, reopened[0].Image.Pixel(12, 13));
        Assert.Equal(Second, reopened[0].Image.Pixel(90, 92));
        Assert.Equal(Clear, untouched[0].Image.Pixel(12, 13));
        Assert.Equal(First, first[0].Image.Pixel(12, 13));
        Assert.Equal(Clear, first[0].Image.Pixel(90, 92));
        Assert.Equal(First, second[0].Image.Pixel(12, 13));

        ui.Click("Undo");
        Assert.Same(second, ui.Current);
        ui.Inspect(12, 13, First);
        ui.Inspect(90, 92, Second);
        ui.Click("Undo");
        Assert.Same(first, ui.Current);
        ui.Inspect(90, 92, Clear);
        ui.Click("Undo");
        Assert.Same(untouched, ui.Current);
        Assert.False(ui.Dirty);
        Assert.False(ui.Button("Undo").IsEnabled);
        Assert.True(ui.Button("Redo").IsEnabled);

        ui.Click("Redo");
        ui.Click("Redo");
        ui.Click("Redo");
        Assert.Same(third, ui.Current);
        ui.Inspect(12, 13, Third);
        ui.Inspect(90, 92, Second);
        Assert.True(ui.Dirty);

        ui.Click("Undo");
        Assert.Same(second, ui.Current);
        ui.Paint(90, 92, "1235ABCD6789"); // Exactly the same opaque 16-bit sample.
        Assert.Same(second, ui.Current);
        Assert.True(ui.Button("Redo").IsEnabled);
        ui.Paint(75, 24, "1236ABCD6789");
        Assert.False(ui.Button("Redo").IsEnabled);
        ui.Inspect(12, 13, First);
        ui.Inspect(90, 92, Second);
        ui.Inspect(75, 24, Third);
        Assert.Equal(Clear, third[0].Image.Pixel(75, 24));
        Assert.Equal(Third, third[0].Image.Pixel(12, 13));
    }

    [AvaloniaFact]
    public void SwitchingLayersKeepsHistoryAndAnEmptyEraserGestureDoesNotDirtySavedProject()
    {
        var baseImage = HighDepthPng.Blank(96, 96);
        var source = new HighDepthProject(baseImage, "Base").Add(baseImage.BlankLayer(), "Overlay");
        using var ui = new PrecisionUi(source);
        var layers = ui.Named<ComboBox>("Precision layer");
        Assert.Equal(1, layers.SelectedIndex);

        ui.Named<ComboBox>("16-bit PNG mode").SelectedItem = "Erase";
        ui.Dab(25, 26);
        Assert.Same(source, ui.Current);
        Assert.False(ui.Dirty);
        Assert.False(ui.Button("Undo").IsEnabled);

        ui.Paint(25, 26, "1234ABCD6789");
        var overlayRevision = ui.Current;
        Assert.Same(baseImage, overlayRevision[0].Image);
        Assert.Equal(First, overlayRevision[1].Image.Pixel(25, 26));

        layers.SelectedIndex = 0;
        Assert.Same(overlayRevision, ui.Current);
        ui.Paint(25, 26, "1235ABCD6789");
        ui.Paint(72, 73, "1236ABCD6789");
        var lastRevision = ui.Current;
        var decoded = RoundTrip(lastRevision);
        Assert.Equal(Second, decoded[0].Image.Pixel(25, 26));
        Assert.Equal(Third, decoded[0].Image.Pixel(72, 73));
        Assert.Equal(First, decoded[1].Image.Pixel(25, 26));
        Assert.Equal(Clear, decoded[1].Image.Pixel(72, 73));

        ui.Click("Undo");
        ui.Click("Undo");
        Assert.Same(overlayRevision, ui.Current);
        Assert.Equal(Clear, ui.Current[0].Image.Pixel(25, 26));
        Assert.Equal(First, ui.Current[1].Image.Pixel(25, 26));
        ui.Click("Undo");
        Assert.Same(source, ui.Current);
        Assert.False(ui.Dirty);

        ui.Click("Redo");
        ui.Click("Redo");
        ui.Click("Redo");
        Assert.Same(lastRevision, ui.Current);
        Assert.Equal(Third, ui.Current[0].Image.Pixel(72, 73));
        Assert.Equal(First, ui.Current[1].Image.Pixel(25, 26));
    }

    private static HighDepthProject RoundTrip(HighDepthProject project)
    {
        using var archive = new MemoryStream();
        project.Write(archive);
        archive.Position = 0;
        return HighDepthProject.Read(archive);
    }

    private sealed class PrecisionUi : IDisposable
    {
        private static readonly FieldInfo ProjectField =
            typeof(HighDepthPngWindow).GetField("project", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The precision window no longer exposes its current project field.");

        private static readonly PropertyInfo DirtyProperty =
            typeof(HighDepthPngWindow).GetProperty("HasUnsavedChanges", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The precision window no longer exposes its dirty-state property.");

        private readonly HighDepthPngWindow window = new();

        internal PrecisionUi(HighDepthProject project)
        {
            window.Show();
            window.SetProject(project, "Precision test.gmp16");
            Named<NumericUpDown>("Paint diameter").Value = 1;
            Render();
        }

        internal HighDepthProject Current => Assert.IsType<HighDepthProject>(ProjectField.GetValue(window));
        internal bool Dirty => Assert.IsType<bool>(DirtyProperty.GetValue(window));

        internal T Named<T>(string name) where T : Control =>
            Assert.Single(window.GetLogicalDescendants().OfType<T>(), item => AutomationProperties.GetName(item) == name);

        internal Button Button(string name) =>
            Assert.Single(window.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, name));

        internal void Paint(int x, int y, string hex)
        {
            Named<ComboBox>("16-bit PNG mode").SelectedItem = "Paint";
            Named<TextBox>("16-bit RGB hex color").Text = hex;
            Dab(x, y);
        }

        internal void Dab(int x, int y)
        {
            Render();
            var pixels = Current;
            var preview = Named<Image>("PNG inspection preview");
            var position = new Point((x + .5) * preview.Bounds.Width / pixels.Width,
                (y + .5) * preview.Bounds.Height / pixels.Height);
            Press(preview, position);
        }

        internal void Click(string name)
        {
            Render();
            var button = Button(name);
            Assert.True(button.IsEnabled, $"{name} must be reachable in the precision history.");
            Press(button, new Point(button.Bounds.Width / 2, button.Bounds.Height / 2));
        }

        internal void Inspect(int x, int y, (ushort R, ushort G, ushort B, ushort A) expected)
        {
            window.InspectPixel(x, y);
            Assert.Equal($"({x}, {y})    R {expected.R}    G {expected.G}    B {expected.B}    A {expected.A}", window.InspectedValues);
        }

        private void Press(Control control, Point local)
        {
            var point = control.TranslatePoint(local, window);
            Assert.NotNull(point);
            var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point.Value));
            Assert.Contains(control, hit.GetSelfAndVisualAncestors());
            window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Render()
        {
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose() => window.Close();
    }
}
