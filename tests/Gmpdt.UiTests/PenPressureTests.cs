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
    public void Deselect_During_Pen_Stroke_Clips_Using_The_Starting_Selection()
    {
        using var s = new Session(new(true, true, 1));
        using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, isPrimary: true);
        var selection = new byte[s.Document.W * s.Document.H];
        for (int y = 0; y < s.Document.H; y++)
            Array.Fill(selection, (byte)255, y * s.Document.W, 400);
        s.Document.SetSelection(selection, SelMode.Replace);
        s.Document.Commit("Select", pixels: false, selectionOnly: true);

        s.Press(pen, 325, 300, 1);
        s.Move(pen, 475, 300, 1);
        s.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        s.Release(pen, 475, 300, 0);

        Assert.False(s.Document.HasSel);
        Assert.Equal(White, s.Sample(450, 300));
        Assert.NotEqual(White, s.Sample(350, 300));
        Assert.Equal("Deselect All", s.Document.Hist[s.Document.HI].Name);
        s.Document.Undo();
        Assert.True(s.Document.HasSel);
        Assert.NotEqual(White, s.Sample(350, 300));
        s.Document.Undo();
        Assert.Equal(White, s.Sample(350, 300));
    }

    [AvaloniaFact]
    public void White_Brush_On_White_Background_Does_Not_Discard_Redo()
    {
        using var s = new Session(new(true, true, 1));
        using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, isPrimary: true);
        typeof(MainWindow).GetField("primary", Private)!.SetValue(s.Window, SD.Color.White);
        s.Document.Commit("Redo target", pixels: false);
        s.Document.Undo();
        int historyPosition = s.Document.HI;

        s.Press(pen, 325, 300, 1);
        s.Release(pen, 325, 300, 0);

        Assert.Equal(White, s.Sample(325, 300));
        Assert.Equal(historyPosition, s.Document.HI);
        Assert.Equal("Redo target", s.Document.Hist[historyPosition + 1].Name);
    }

    [AvaloniaFact]
    public void Brush_Outside_Selection_Does_Not_Discard_Redo()
    {
        using var s = new Session(new(true, true, 1));
        using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, isPrimary: true);
        var selection = new byte[s.Document.W * s.Document.H];
        selection[0] = 255;
        s.Document.SetSelection(selection, SelMode.Replace);
        s.Document.Commit("Select", pixels: false, selectionOnly: true);
        s.Document.Commit("Redo target", pixels: false);
        s.Document.Undo();
        int historyPosition = s.Document.HI;

        s.Press(pen, 325, 300, 1);
        s.Release(pen, 325, 300, 0);

        Assert.Equal(White, s.Sample(325, 300));
        Assert.Equal(historyPosition, s.Document.HI);
        Assert.Equal("Redo target", s.Document.Hist[historyPosition + 1].Name);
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
    public void Pen_Settings_Move_From_Edit_To_Settings_And_Save_Only_On_Apply()
    {
        using var s = new Session(new(false, true, .5));
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-pen-ui-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "pen-pressure.json");
        typeof(MainWindow).GetField("penPressurePath", Private)!.SetValue(s.Window, path);
        try
        {
            Assert.DoesNotContain(s.Window.GetLogicalDescendants().OfType<MenuItem>(),
                item => AutomationProperties.GetName(item) == "Pen Pressure");

            var (first, firstSize, firstOpacity, firstCurve) = OpenPenPage();
            Assert.False(firstSize.IsChecked);
            Assert.True(firstOpacity.IsChecked);
            Assert.Equal(.5m, firstCurve.Value);
            firstSize.IsChecked = true;
            firstCurve.Value = 2m;
            first.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(new PenPressureSettings(false, true, .5), s.Window.CurrentPenPressureSettings);
            Assert.False(File.Exists(path));

            var (dialog, size, opacity, curve) = OpenPenPage();
            Assert.False(size.IsChecked);
            size.IsChecked = true;
            opacity.IsChecked = false;
            curve.Value = 2m;
            dialog.GetLogicalDescendants().OfType<Button>()
                .Single(x => Equals(x.Content, "Apply pen settings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(new PenPressureSettings(true, false, 2), s.Window.CurrentPenPressureSettings);
            Assert.Equal(s.Window.CurrentPenPressureSettings, PenPressureSettings.Load(path));
            Assert.True(dialog.IsVisible);
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }

        (Window Dialog, CheckBox Size, CheckBox Opacity, NumericUpDown Curve) OpenPenPage()
        {
            s.Window.FindControl<MenuItem>("OpenSettingsMenu")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(s.Window.OwnedWindows);
            Assert.Equal("Settings", dialog.Title);
            var categories = dialog.GetLogicalDescendants().OfType<ListBox>()
                .Single(item => item.Name == "SettingsCategories");
            categories.SelectedItem = categories.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, "pen"));
            Dispatcher.UIThread.RunJobs();
            var controls = dialog.GetLogicalDescendants().ToArray();
            return (dialog,
                controls.OfType<CheckBox>().Single(x => Equals(x.Content, "Pressure changes brush size")),
                controls.OfType<CheckBox>().Single(x => Equals(x.Content, "Pressure changes brush opacity")),
                controls.OfType<NumericUpDown>().Single(x => AutomationProperties.GetName(x) == "Pressure curve"));
        }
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
