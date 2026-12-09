// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Pointer = Avalonia.Input.Pointer;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using SD = System.Drawing;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PenPressureTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int White = unchecked((int)0xffffffff);

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; } = new();
        public DocumentView View { get; }
        public Document Document { get; }

        public Session(PenPressureSettings settings)
        {
            Window.Show();
            View = Window.FindControl<DocumentView>("View");
            View.Fit();
            Window.FindControl<NumericUpDown>("BrushSize").Value = 24;
            Window.FindControl<ToggleButton>("BrushSmoothing").IsChecked = false;
            typeof(MainWindow).GetField("penPressureSettings", Private).SetValue(Window, settings);
            Document = (Document)typeof(MainWindow).GetField("doc", Private).GetValue(Window);
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public Point Locate(int x, int y) => View.TranslatePoint(
            new Point(View.ImageRect.X + (x + .5) * View.Zoom, View.ImageRect.Y + (y + .5) * View.Zoom), Window)!.Value;

        public int Sample(int x, int y) => Px.Get(Document.Active.Bmp)[y * Document.W + x];

        public void Press(Pointer pen, int x, int y, float pressure) => View.RaiseEvent(
            new PointerPressedEventArgs(View, pen, Window, Locate(x, y), 10,
                SampleProperties(PointerUpdateKind.LeftButtonPressed, pressure, true), KeyModifiers.None));

        public void Move(Pointer pen, int x, int y, float pressure) => View.RaiseEvent(
            new PointerEventArgs(InputElement.PointerMovedEvent, View, pen, Window, Locate(x, y), 20,
                SampleProperties(PointerUpdateKind.Other, pressure, true), KeyModifiers.None));

        public void Release(Pointer pen, int x, int y, float pressure) => View.RaiseEvent(
            new PointerReleasedEventArgs(View, pen, Window, Locate(x, y), 30,
                SampleProperties(PointerUpdateKind.LeftButtonReleased, pressure, false), KeyModifiers.None, MouseButton.Left));

        private static PointerPointProperties SampleProperties(PointerUpdateKind kind, float pressure, bool down) =>
            new(down ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None, kind, 0, pressure, 0, 0);

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
        }
    }

    [AvaloniaFact]
    public void Paintbrush_Varies_Size_And_Opacity_Through_A_Real_Routed_Pen_Stroke()
    {
        using var s = new Session(new(true, true, 1));
        using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, isPrimary: true);
        int oldCount = s.Document.Hist.Count;
        s.Press(pen, 300, 300, .25f);
        Assert.Same(s.View, pen.Captured);
        s.Move(pen, 350, 300, .25f);
        s.Move(pen, 450, 300, 1f);
        s.Move(pen, 500, 300, 1f);
        s.Release(pen, 500, 300, 0);
        Assert.Null(pen.Captured);
        Assert.Equal(oldCount + 1, s.Document.Hist.Count);
        Assert.Equal("Brush", s.Document.Hist[s.Document.HI].Name);
        int light = s.Sample(325, 300) & 255;
        int ramp = s.Sample(400, 300) & 255;
        int heavy = s.Sample(475, 300) & 255;
        Assert.InRange(light, 170, 210);
        Assert.InRange(ramp, 65, 135);
        Assert.InRange(heavy, 0, 5);
        Assert.Equal(White, s.Sample(325, 307));
        Assert.NotEqual(White, s.Sample(475, 307));
    }

    [AvaloniaFact]
    public void Mouse_Remains_Full_Size_And_Opacity_When_Pressure_Is_Enabled()
    {
        using var s = new Session(new(true, true, 3));
        var point = s.Locate(400, 300);
        s.Window.MouseDown(point, MouseButton.Left);
        s.Window.MouseUp(point, MouseButton.Left);
        Assert.InRange(s.Sample(400, 300) & 255, 0, 5);
        Assert.NotEqual(White, s.Sample(400, 308));
    }

    [AvaloniaFact]
    public void Pen_Pressure_Menu_Opens_Accessible_Settings_And_Cancel_Does_Not_Save()
    {
        using var s = new Session(new(false, true, .5));
        var item = s.Window.GetLogicalDescendants().OfType<MenuItem>()
            .Single(x => AutomationProperties.GetName(x) == "Pen Pressure");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(s.Window.OwnedWindows);
        Assert.Equal("Pen Pressure", dialog.Title);
        var controls = dialog.GetLogicalDescendants().ToArray();
        Assert.False(controls.OfType<CheckBox>().Single(x => Equals(x.Content, "Pressure changes brush size")).IsChecked);
        Assert.True(controls.OfType<CheckBox>().Single(x => Equals(x.Content, "Pressure changes brush opacity")).IsChecked);
        Assert.Equal(.5m, controls.OfType<NumericUpDown>().Single().Value);
        controls.OfType<Button>().Single(x => Equals(x.Content, "Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(s.Window.OwnedWindows);
    }

    [Fact]
    public void Pressure_Curve_Maps_Finite_Endpoints_And_Sensitivity()
    {
        Assert.Equal(0f, PenPressureSettings.Default.Map(-1));
        Assert.Equal(1f, PenPressureSettings.Default.Map(float.NaN));
        Assert.Equal(1f, PenPressureSettings.Default.Map(2));
        Assert.Equal(.25f, new PenPressureSettings(true, true, 2).Map(.5f), 4);
        Assert.Equal(.5f, new PenPressureSettings(true, true, .5).Map(.25f), 4);
    }

    [Fact]
    public void Pen_Settings_Roundtrip_And_Ignore_Invalid_Files()
    {
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-pen-pressure-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "pressure.json");
        Assert.Equal(PenPressureSettings.Default, PenPressureSettings.Load(path));
        try
        {
            var options = new PenPressureSettings(false, true, 2);
            options.Save(path);
            Assert.Equal(options, PenPressureSettings.Load(path));
            File.WriteAllText(path, """{"Version":1,"Size":true,"Opacity":true,"Curve":99}""");
            Assert.Equal(PenPressureSettings.Default, PenPressureSettings.Load(path));
            File.WriteAllText(path, new string(' ', 1025));
            Assert.Equal(PenPressureSettings.Default, PenPressureSettings.Load(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
