// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public class LayerPropertiesTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }
        public DocumentView View { get; }
        public Document Document => View.Document;

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            var state = State(Window);
            int count = state.GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    [AvaloniaFact]
    public void Blend_Preview_Updates_Canvas_And_Layer_Row_Without_History_Then_Ok_Commits_Previewed_Raster()
    {
        using var session = new Session();
        var window = session.Window;
        var view = session.View;
        var document = session.Document;
        PrepareDocument(document);
        Dispatcher.UIThread.RunJobs();

        var layer = document.Active;
        var baseline = Px.Get(document.Composite());
        int baselineHistory = document.HI;
        using var baselineFrame = Capture(window);
        int baselinePixel = FramePixel(baselineFrame, view, window, 400, 300);

        var dialog = OpenLayerProperties(session);
        var blend = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        var sample = Assert.IsType<Grid>(blend.ItemTemplate.Build("Multiply"));
        Assert.Equal(3, Assert.Single(sample.Children.OfType<OptionPreview>()).Colors.Count);
        blend.SelectedIndex = (int)BlendMode.Multiply;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(BlendMode.Multiply, layer.Blend);
        Assert.Equal(baselineHistory, document.HI);
        Assert.False(document.Dirty);

        var preview = Px.Get(document.Composite());
        Assert.False(baseline.SequenceEqual(preview), "the composited canvas should preview the blend mode");
        Assert.Contains("Multiply", LayerRowProperties(window)[0]);

        using (var previewFrame = Capture(window))
            Assert.NotEqual(baselinePixel, FramePixel(previewFrame, view, window, 400, 300));

        DialogButton(dialog, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => document.HI == baselineHistory + 1 && !window.OwnedWindows.Contains(dialog));

        Assert.Equal("Layer Properties", document.Hist[document.HI].Name);
        Assert.Equal(BlendMode.Multiply, layer.Blend);
        Assert.True(preview.SequenceEqual(Px.Get(document.Composite())),
            "the committed raster should be the previewed raster");

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(baselineHistory, document.HI);
        Assert.Equal(BlendMode.Normal, document.Active.Blend);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Composite())));
    }

    [AvaloniaFact]
    public void Cancel_Restores_Previewed_Blend_And_Opacity_And_Visibility_And_Drops_Pending_Name()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareDocument(document);
        Dispatcher.UIThread.RunJobs();

        var layer = document.Active;
        var baseline = Px.Get(document.Composite());
        int baselineHistory = document.HI;

        var dialog = OpenLayerProperties(session);
        var blend = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        var name = dialog.GetVisualDescendants().OfType<TextBox>()
            .First(text => AutomationProperties.GetName(text) == "Layer name");
        var opacity = dialog.GetVisualDescendants().OfType<NumericUpDown>().Single();
        var visible = dialog.GetVisualDescendants().OfType<CheckBox>().Single();

        blend.SelectedIndex = (int)BlendMode.Multiply;
        name.Text = "Cancelled name";
        opacity.Value = 30;
        visible.IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(baseline.SequenceEqual(Px.Get(document.Composite())));
        Assert.Equal("Paint", layer.Name);
        Assert.Equal(0.3f, layer.Opacity);
        Assert.False(layer.Visible);
        Assert.Equal(30d, dialog.GetVisualDescendants().OfType<Slider>().Single().Value);
        Assert.Equal(baselineHistory, document.HI);
        Assert.False(document.Dirty);

        DialogButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog));
        PumpUntil(window, () => baseline.SequenceEqual(Px.Get(document.Composite())));

        Assert.Equal(baselineHistory, document.HI);
        Assert.False(document.Dirty);
        Assert.Equal("Paint", document.Active.Name);
        Assert.Equal(1f, document.Active.Opacity);
        Assert.True(document.Active.Visible);
        Assert.Equal(BlendMode.Normal, document.Active.Blend);
        Assert.Contains("Normal", LayerRowProperties(window)[0]);
    }

    [AvaloniaFact]
    public void Opacity_Slider_Live_Previews_The_Canvas_And_Ok_Adds_One_Undo()
    {
        using var session = new Session();
        var window = session.Window;
        var view = session.View;
        var document = session.Document;
        PrepareDocument(document);
        using var baseline = Capture(window);
        int baselinePixel = FramePixel(baseline, view, window, 400, 300);
        int before = document.HI;

        var dialog = OpenLayerProperties(session);
        var slider = dialog.GetVisualDescendants().OfType<Slider>().Single();
        var number = dialog.GetVisualDescendants().OfType<NumericUpDown>().Single();
        slider.Value = 75;
        using (var preview = Capture(window))
            Assert.NotEqual(baselinePixel, FramePixel(preview, view, window, 400, 300));
        Assert.Equal(0.75f, document.Active.Opacity);
        Assert.Contains(0.75f.ToString("P0"), LayerRowProperties(window)[0]);
        slider.Value = 25.5;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(25.5m, number.Value);
        Assert.Equal(0.255f, document.Active.Opacity);
        Assert.Equal(before, document.HI);
        Assert.False(document.Dirty);

        DialogButton(dialog, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => document.HI == before + 1 && !window.OwnedWindows.Contains(dialog));
        Assert.Equal(0.255f, document.Active.Opacity);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, document.HI);
        Assert.Equal(1f, document.Active.Opacity);
    }

    [AvaloniaFact]
    public void Ok_Applies_All_Properties_In_One_History_Entry_And_Undo_Restores_Them()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareDocument(document);
        Dispatcher.UIThread.RunJobs();

        var baseline = Px.Get(document.Composite());
        int baselineHistory = document.HI;

        var dialog = OpenLayerProperties(session);
        var blend = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        var name = dialog.GetVisualDescendants().OfType<TextBox>()
            .First(text => AutomationProperties.GetName(text) == "Layer name");
        var opacity = dialog.GetVisualDescendants().OfType<NumericUpDown>().Single();
        var visible = dialog.GetVisualDescendants().OfType<CheckBox>().Single();

        name.Text = "Renamed";
        opacity.Value = 25;
        visible.IsChecked = false;
        blend.SelectedIndex = (int)BlendMode.Multiply;
        Dispatcher.UIThread.RunJobs();

        DialogButton(dialog, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => document.HI == baselineHistory + 1 && !window.OwnedWindows.Contains(dialog));

        var active = document.Active;
        Assert.Equal("Renamed", active.Name);
        Assert.False(active.Visible);
        Assert.Equal(0.25f, active.Opacity);
        Assert.Equal(BlendMode.Multiply, active.Blend);
        Assert.Equal("Layer Properties", document.Hist[document.HI].Name);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(baselineHistory, document.HI);
        var restored = document.Active;
        Assert.Equal("Paint", restored.Name);
        Assert.True(restored.Visible);
        Assert.Equal(1f, restored.Opacity);
        Assert.Equal(BlendMode.Normal, restored.Blend);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Composite())));
    }

    [AvaloniaFact]
    public void F4_Opens_The_Dialog_And_Escape_And_Close_Restore_The_Blend()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareDocument(document);
        Dispatcher.UIThread.RunJobs();

        var baseline = Px.Get(document.Composite());
        int baselineHistory = document.HI;
        session.View.Focus();
        Dispatcher.UIThread.RunJobs();

        window.KeyPressQwerty(PhysicalKey.F4, RawInputModifiers.None);
        PumpUntil(window, () => window.OwnedWindows.Any(owned => owned.Title == "Layer Properties"));
        var dialog = window.OwnedWindows.Single(owned => owned.Title == "Layer Properties");
        dialog.CaptureRenderedFrame().Dispose();
        Dispatcher.UIThread.RunJobs();

        var blend = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        blend.SelectedIndex = (int)BlendMode.Multiply;
        Dispatcher.UIThread.RunJobs();
        Assert.False(baseline.SequenceEqual(Px.Get(document.Composite())));

        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog));
        PumpUntil(window, () => baseline.SequenceEqual(Px.Get(document.Composite())));
        Assert.Equal(baselineHistory, document.HI);
        Assert.Equal(BlendMode.Normal, document.Active.Blend);

        // Closing with the window X (Close) is another cancel path.
        var reopened = OpenLayerProperties(session);
        var reopenedBlend = reopened.GetVisualDescendants().OfType<ComboBox>().Single();
        reopenedBlend.SelectedIndex = (int)BlendMode.Multiply;
        Dispatcher.UIThread.RunJobs();
        Assert.False(baseline.SequenceEqual(Px.Get(document.Composite())));

        reopened.Close();
        PumpUntil(window, () => !window.OwnedWindows.Contains(reopened));
        PumpUntil(window, () => baseline.SequenceEqual(Px.Get(document.Composite())));
        Assert.Equal(baselineHistory, document.HI);
        Assert.Equal(BlendMode.Normal, document.Active.Blend);
    }

    [AvaloniaFact]
    public void A_Document_Change_While_Open_Makes_Preview_And_Ok_Stale()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareDocument(document);
        Dispatcher.UIThread.RunJobs();

        var dialog = OpenLayerProperties(session);
        document.Commit("External Edit", pixels: false);
        Dispatcher.UIThread.RunJobs();
        int externalHistory = document.HI;

        var blend = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
        blend.SelectedIndex = (int)BlendMode.Multiply;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(BlendMode.Normal, document.Active.Blend);

        DialogButton(dialog, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => !window.OwnedWindows.Contains(dialog));

        Assert.Equal(externalHistory, document.HI);
        Assert.Equal(BlendMode.Normal, document.Active.Blend);
        Assert.Equal("Paint", document.Active.Name);
    }

    [AvaloniaFact]
    public void DoubleClickingUnselectedRowEditsThatLayerInOneUndoStep()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareDocument(document);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame().Dispose();
        Assert.Equal("Paint", document.Active.Name);
        int before = document.HI;

        var rows = window.FindControl<ListBox>("LayerList")!;
        var bottomName = rows.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Background");
        var rowPoint = ControlCenter(window, bottomName);
        ClickAt(window, rowPoint);
        Assert.Empty(window.OwnedWindows);
        ClickAt(window, rowPoint);
        PumpUntil(window, () => window.OwnedWindows.Any(owned => owned.Title == "Layer Properties"));
        var dialog = window.OwnedWindows.Single(owned => owned.Title == "Layer Properties");
        dialog.CaptureRenderedFrame().Dispose();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Background", document.Active.Name);
        Assert.Equal(before, document.HI);
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
            item => item.Text == "Layer opacity (%)" && item.IsEffectivelyVisible);
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
            item => item.Text == "Blend mode" && item.IsEffectivelyVisible);
        dialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 35;
        dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = (int)BlendMode.Multiply;
        DialogButton(dialog, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(window, () => document.HI == before + 1 && !window.OwnedWindows.Contains(dialog));
        Assert.Equal(0.35f, document.Active.Opacity);
        Assert.Equal(BlendMode.Multiply, document.Active.Blend);
        Assert.Equal(1, document.Layers[1].Opacity);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, document.HI);
        Assert.Equal(1, document.Layers[0].Opacity);
        Assert.Equal(BlendMode.Normal, document.Layers[0].Blend);
    }

    [AvaloniaFact]
    public void DoubleClickEyeDoesNotOpenPropertiesAndPanelButtonDoes()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareDocument(document);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame().Dispose();

        var eye = window.FindControl<ListBox>("LayerList")!.GetVisualDescendants()
            .OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(button => AutomationProperties.GetName(button) == "Visibility of Paint");
        var eyePoint = ControlCenter(window, eye);
        ClickAt(window, eyePoint);
        Dispatcher.UIThread.RunJobs();
        Assert.False(document.Active.Visible);
        ClickAt(window, eyePoint);
        Dispatcher.UIThread.RunJobs();
        Assert.True(document.Active.Visible);
        Assert.Empty(window.OwnedWindows);

        var action = window.FindControl<Button>("LayerPropertiesAction")!;
        Assert.Contains(window.FindControl<StackPanel>("LayerControls")!, action.GetVisualAncestors());
        Assert.Contains("workspaceAction", action.Classes);
        Assert.IsType<Canvas>(action.Content);
        Assert.Equal("Open layer properties", AutomationProperties.GetName(action));
        Assert.Equal("Layer Properties (F4): opacity and blend mode", ToolTip.GetTip(action));
        ClickAt(window, ControlCenter(window, action));
        PumpUntil(window, () => window.OwnedWindows.Any(owned => owned.Title == "Layer Properties"));
    }

    private static Point ControlCenter(Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static void ClickAt(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void UntouchedOkPreservesFractionalOpacityAndDoesNotAddHistory()
    {
        using var session = new Session();
        var document = session.Document;
        PrepareDocument(document);
        const float opacity = 0.33333334f;
        document.Active.Opacity = opacity;
        document.Commit("Imported layer opacity", pixels: false);
        document.MarkSaved();
        int before = document.HI;
        int historyCount = document.Hist.Count;

        var dialog = OpenLayerProperties(session);
        Assert.Equal(33.33m, dialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value);
        var ok = DialogButton(dialog, "OK");
        ClickAt(dialog, ControlCenter(dialog, ok));
        PumpUntil(session.Window, () => !session.Window.OwnedWindows.Contains(dialog));

        Assert.Equal(opacity, document.Active.Opacity);
        Assert.Equal(before, document.HI);
        Assert.Equal(historyCount, document.Hist.Count);
        Assert.False(document.Dirty);
    }

    [AvaloniaFact]
    public void PanelOpacityDragSharesLayerPixelsAndCreatesOneUndoStep()
    {
        using var session = new Session();
        var window = session.Window;
        var doc = session.Document;
        PrepareDocument(doc);
        var slider = window.FindControl<Slider>("LayerOpacity")!;
        var thumb = slider.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>().Single();
        var origin = ControlCenter(window, thumb);
        var middle = slider.TranslatePoint(new Point(slider.Bounds.Width * 0.60, slider.Bounds.Height / 2), window)!.Value;
        var end = slider.TranslatePoint(new Point(slider.Bounds.Width * 0.30, slider.Bounds.Height / 2), window)!.Value;
        int before = doc.HI;
        var frozen = doc.Hist[before].Ls[doc.Cur].Img;
        Assert.NotNull(frozen);
        var originalPixel = doc.Composite().GetPixel(4, 4).ToArgb();

        window.MouseDown(origin, MouseButton.Left);
        window.MouseMove(middle, RawInputModifiers.LeftMouseButton);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        Assert.InRange(doc.Active.Opacity, 0.01f, 0.99f);
        Assert.NotEqual(originalPixel, doc.Composite().GetPixel(4, 4).ToArgb());
        Assert.False(doc.Active.Dirty);
        Assert.Equal(before, doc.HI);
        var preview = doc.Active.Opacity;
        window.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before + 1, doc.HI);
        Assert.Equal("Layer Opacity", doc.Hist[doc.HI].Name);
        Assert.Same(frozen, doc.Hist[doc.HI].Ls[doc.Cur].Img);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(before, doc.HI);
        Assert.Equal(1f, doc.Active.Opacity);
        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(preview, doc.Active.Opacity);
    }

    [AvaloniaFact]
    public void PanelOpacityKeyboardAndBlendCreateSeparateMetadataOnlyUndoSteps()
    {
        using var session = new Session();
        var window = session.Window;
        var doc = session.Document;
        PrepareDocument(doc);
        int before = doc.HI;
        var frozen = doc.Hist[before].Ls[doc.Cur].Img;
        var slider = window.FindControl<Slider>("LayerOpacity")!;
        Assert.True(slider.Focus(NavigationMethod.Tab));
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Assert.InRange(doc.Active.Opacity, 0f, 0.99999f);
        Assert.Equal(before + 1, doc.HI);
        Assert.True(doc.Dirty);
        float afterArrow = doc.Active.Opacity;
        Assert.Same(frozen, doc.Hist[doc.HI].Ls[doc.Cur].Img);

        // A new edit hasn't been released yet when the other panel control is invoked.
        slider.Value = 42;
        window.FindControl<ComboBox>("BlendBox")!.SelectedIndex = (int)BlendMode.Multiply;
        Assert.Equal(before + 3, doc.HI);
        Assert.Equal("Layer Opacity", doc.Hist[doc.HI - 1].Name);
        Assert.Equal("Blend Mode", doc.Hist[doc.HI].Name);
        Assert.Same(frozen, doc.Hist[doc.HI - 1].Ls[doc.Cur].Img);
        Assert.Same(frozen, doc.Hist[doc.HI].Ls[doc.Cur].Img);
        doc.Undo();
        Assert.Equal(0.42f, doc.Active.Opacity);
        Assert.Equal(BlendMode.Normal, doc.Active.Blend);
        doc.Undo();
        Assert.Equal(afterArrow, doc.Active.Opacity);
        doc.Undo();
        Assert.Equal(1f, doc.Active.Opacity);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void PanelOpacitySaveWhileEditingMarksTheSavedRevisionAndUndoReturnsToPreviousOpacity()
    {
        using var session = new Session();
        var window = session.Window;
        var doc = session.Document;
        PrepareDocument(doc);
        var slider = window.FindControl<Slider>("LayerOpacity")!;
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-opacity-{Guid.NewGuid():N}.ora");
        try
        {
            doc.FilePath = path;
            int before = doc.HI;
            slider.Value = 35;
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            Assert.True(File.Exists(path));
            Assert.Equal(before + 1, doc.HI);
            Assert.False(doc.Dirty);
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(0.35f, reopened.Layers[^1].Opacity, precision: 3);

            slider.Value = 15;
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Equal(before + 1, doc.HI);
            Assert.Equal(0.35f, doc.Active.Opacity);
            Assert.False(doc.Dirty);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Equal(before, doc.HI);
            Assert.Equal(1f, doc.Active.Opacity);
            Assert.True(doc.Dirty);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void PanelOpacityReturningToTheInitialValueMakesNoHistoryEntryOnBlur()
    {
        using var session = new Session();
        var window = session.Window;
        var doc = session.Document;
        PrepareDocument(doc);
        int before = doc.HI;
        var slider = window.FindControl<Slider>("LayerOpacity")!;
        Assert.True(slider.Focus(NavigationMethod.Tab));
        slider.Value = 30;
        slider.Value = 100;
        Assert.True(window.FindControl<ComboBox>("BlendBox")!.Focus(NavigationMethod.Tab));
        Assert.Equal(before, doc.HI);
        Assert.False(doc.Dirty);

        Assert.True(slider.Focus(NavigationMethod.Tab));
        slider.Value = 70;
        Assert.True(window.FindControl<ComboBox>("BlendBox")!.Focus(NavigationMethod.Tab));
        Assert.Equal(before + 1, doc.HI);
        Assert.Equal("Layer Opacity", doc.Hist[doc.HI].Name);
    }

    [AvaloniaFact]
    public void SwitchingOrdinaryTabsCommitsOpacityOnItsOriginalLayerOnly()
    {
        using var session = new Session();
        var window = session.Window;
        var first = session.Document;
        int before = first.HI;
        Execute(window, "new_image", new { width = 12, height = 12 });
        var second = session.Document;
        int secondBefore = second.HI;
        Execute(window, "select_tab", new { index = 0 });
        var slider = window.FindControl<Slider>("LayerOpacity")!;
        Assert.True(slider.Focus(NavigationMethod.Tab));
        slider.Value = 55;
        Assert.Equal(before, first.HI);

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(second, session.Document);
        Assert.Equal(before + 1, first.HI);
        Assert.Equal("Layer Opacity", first.Hist[first.HI].Name);
        Assert.Equal(0.55f, first.Active.Opacity);
        Assert.Equal(secondBefore, second.HI);
        Assert.Equal(1f, second.Active.Opacity);
        Assert.Equal(100, slider.Value);
    }

    private static void PrepareDocument(Document document)
    {
        var background = new int[document.W * document.H];
        Array.Fill(background, unchecked((int)0xFF808080));
        Px.Set(document.Layers[0].Bmp, background);

        document.AddLayer();
        var top = document.Active;
        top.Name = "Paint";
        var paint = new int[document.W * document.H];
        Array.Fill(paint, unchecked((int)0xFFFF4040));
        Px.Set(top.Bmp, paint);
        top.Visible = true;
        top.Opacity = 1f;
        top.Blend = BlendMode.Normal;

        document.Touch();
        document.Commit("Test Layers", preserveLayerAlpha: false);
        document.MarkSaved();
    }

    private static Window OpenLayerProperties(Session session)
    {
        var item = session.Window.FindControl<MenuItem>("LayerPropertiesMenu");
        Assert.NotNull(item);
        item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        PumpUntil(session.Window, () => session.Window.OwnedWindows.Any(owned => owned.Title == "Layer Properties"));
        var dialog = session.Window.OwnedWindows.Single(owned => owned.Title == "Layer Properties");
        dialog.CaptureRenderedFrame().Dispose();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static string[] LayerRowProperties(MainWindow window)
    {
        var list = window.FindControl<ListBox>("LayerList")!;
        var items = ((IEnumerable)list.ItemsSource!).Cast<object>().ToArray();
        var property = items[0].GetType().GetProperty("Properties");
        Assert.NotNull(property);
        return items.Select(item => (string)property!.GetValue(item)!).ToArray();
    }

    private static Button DialogButton(Window dialog, string content) =>
        dialog.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Content, content));

    private static void PumpUntil(Window window, Func<bool> condition, int timeoutMilliseconds = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Timed out waiting for the layer properties state.");
    }

    private static SKBitmap Capture(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        using var png = new MemoryStream();
        frame.Save(png);
        png.Position = 0;
        return SKBitmap.Decode(png);
    }

    private static int FramePixel(SKBitmap frame, DocumentView view, Window window, float imageX, float imageY)
    {
        var rect = view.ImageRect;
        var local = new Point(rect.X + imageX * view.Zoom, rect.Y + imageY * view.Zoom);
        var point = view.TranslatePoint(local, window);
        Assert.NotNull(point);
        var color = frame.GetPixel((int)Math.Round(point.Value.X), (int)Math.Round(point.Value.Y));
        return (color.Alpha << 24) | (color.Red << 16) | (color.Green << 8) | color.Blue;
    }

    private static JsonElement State(MainWindow window) => Execute(window, "get_state");

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));
}
