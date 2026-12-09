// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerVisibilityEyeTests
{
    [AvaloniaFact]
    public void ClickEyeTogglesOnlyThatRowWithoutChangingMultiselectionAndIsUndoable()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.Active.Name = "Base";
            doc.AddLayer();
            var ink = doc.Active;
            ink.Name = "Ink";
            ink.Bmp.SetPixel(8, 8, SD.Color.Magenta);
            doc.Touch();
            doc.AddLayer();
            var glow = doc.Active;
            glow.Name = "Glow";
            doc.Commit("Layers fixture", pixels: false);
            doc.MarkSaved();

            var list = window.FindControl<ListBox>("LayerList")!;
            var controlsCheck = window.FindControl<CheckBox>("LayerVisible")!;
            Click(window, Thumbnail(Row(window, list, 2)));
            Click(window, Thumbnail(Row(window, list, 0)), RawInputModifiers.Control);
            Assert.Same(glow, doc.Active);
            long[] selection = window.SelectedLayers.Select(layer => layer.EditIdentity).ToArray();
            Assert.Equal(2, selection.Length);
            Assert.DoesNotContain(ink.EditIdentity, selection);

            int history = doc.HI;
            var eye = Eye(Row(window, list, 1));
            Assert.Equal("Visibility of Ink", AutomationProperties.GetName(eye));
            Assert.True(eye.IsChecked);
            Assert.Equal(SD.Color.Magenta.ToArgb(), doc.Composite().GetPixel(8, 8).ToArgb());

            Click(window, eye, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.Same(glow, doc.Active);
            Assert.Equal(selection, window.SelectedLayers.Select(layer => layer.EditIdentity));
            Assert.Equal(new[] { true, false, true }, doc.Layers.Select(layer => layer.Visible));
            Assert.NotEqual(SD.Color.Magenta.ToArgb(), doc.Composite().GetPixel(8, 8).ToArgb());
            Assert.Equal(history + 1, doc.HI);
            Assert.Equal("Layer Visibility", doc.Hist[doc.HI].Name);
            Assert.True(controlsCheck.IsChecked);
            eye = Eye(Row(window, list, 1));
            Assert.False(eye.IsChecked);
            Assert.Equal(0.35, Assert.IsType<Image>(eye.Content).Opacity);

            doc.Undo();
            Assert.Equal(history, doc.HI);
            Assert.All(doc.Layers, layer => Assert.True(layer.Visible));
            Assert.True(Eye(Row(window, list, 1)).IsChecked);
            Click(window, Eye(Row(window, list, 0)));
            Assert.False(doc.Active.Visible);
            Assert.False(controlsCheck.IsChecked);
            Assert.False(Eye(Row(window, list, 0)).IsChecked);
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public void FocusedEyeCanBeToggledByKeyboardWithoutSelectingItsRow()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.AddLayer();
            int active = doc.Cur;
            int history = doc.HI;
            var list = window.FindControl<ListBox>("LayerList")!;
            var eye = Eye(Row(window, list, 1));
            Assert.True(eye.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(active, doc.Cur);
            Assert.Equal(history + 1, doc.HI);
            Assert.False(doc.Layers[0].Visible);
            Assert.True(doc.Layers[1].Visible);
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    private static ToggleButton Eye(Control row) => Assert.Single(row.GetVisualDescendants().OfType<ToggleButton>(),
        button => button.Classes.Contains("layerVisibility"));

    private static Image Thumbnail(Control row) => row.GetVisualDescendants().OfType<Image>().Last();

    private static Control Row(MainWindow window, ListBox list, int index)
    {
        list.ScrollIntoView(index);
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
        return Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(index));
    }

    private static void Click(MainWindow window, Control control, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(point);
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point.Value));
        Assert.Contains(control, hit.GetSelfAndVisualAncestors());
        window.MouseDown(point.Value, MouseButton.Left, modifiers);
        window.MouseUp(point.Value, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
