// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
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

namespace Gmpdt.UiTests;

public sealed class BrushLabTests
{
    [AvaloniaFact]
    public void EditorPreviewUpdatesAndPadPaintsWithoutTouchingTheDocument()
    {
        var window = OpenEditor();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            var originalPreset = window.CurrentBrush;
            int[] before = Px.Get(document.Active.Bmp);
            int history = document.HI;

            var work = window.EditBrushDynamicsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            var preview = Find<BrushLabSurface>(dialog, "Live brush sample");
            var pad = Find<BrushLabSurface>(dialog, "Brush stroke test pad");
            Assert.NotEmpty(preview.ReadPixels().Where(p => (p >>> 24) != 0));
            int[] renderedBefore = preview.ReadPixels();

            var width = Find<NumericUpDown>(dialog, "Default size (0 keeps current)");
            width.Value = 32;
            Realize(dialog);
            Assert.False(renderedBefore.SequenceEqual(preview.ReadPixels()));
            Point from = pad.TranslatePoint(new Point(32, 40), dialog)!.Value;
            Point to = pad.TranslatePoint(new Point(180, 77), dialog)!.Value;
            dialog.MouseDown(from, MouseButton.Left);
            dialog.MouseMove(to, RawInputModifiers.LeftMouseButton);
            dialog.MouseUp(to, MouseButton.Left);
            Assert.True(pad.ReadPixels().Any(p => (p >>> 24) != 0));
            Click(dialog, "Clear test pad");
            Assert.All(pad.ReadPixels(), pixel => Assert.Equal(0, pixel >>> 24));
            Click(dialog, "Cancel");
            Dispatcher.UIThread.RunJobs();
            Assert.True(work.IsCompletedSuccessfully);
            Assert.Null(work.Result);
            Assert.Same(originalPreset, window.CurrentBrush);
            Assert.Equal(history, document.HI);
            Assert.Equal(before, Px.Get(document.Active.Bmp));
        }
        finally { CloseEditor(window); }
    }

    [AvaloniaFact]
    public void SavingLabAppliesPerPresetPenAndFlowAndPersistsThem()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-lab-" + Guid.NewGuid().ToString("N"));
        var window = OpenEditor();
        try
        {
            window.CustomBrushStore = new CustomBrushLibrary(folder);
            var work = window.EditBrushDynamicsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            var tabs = dialog.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 1;
            Realize(dialog);
            Find<CheckBox>(dialog, "Enable advanced dynamics for this preset").IsChecked = true;
            Realize(dialog);
            Find<ComboBox>(dialog, "Size by pressure").SelectedIndex = 2;
            Find<ComboBox>(dialog, "Opacity by pressure").SelectedIndex = 1;
            Find<NumericUpDown>(dialog, "Minimum opacity %").Value = 24;
            Find<NumericUpDown>(dialog, "Flow per dab %").Value = 37;
            Find<NumericUpDown>(dialog, "End taper %").Value = 52;
            Find<CheckBox>(dialog, "Non-overlapping stipple").IsChecked = true;
            Find<NumericUpDown>(dialog, "Hue variation ±°").Value = 25;
            tabs.SelectedIndex = 3;
            Realize(dialog);
            dialog.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals("Overlay 1", box.Content)).IsChecked = true;
            Find<ComboBox>(dialog, "Overlay 1 blend mode").SelectedIndex = (int)BrushPassBlend.Screen;
            tabs.SelectedIndex = 4;
            Realize(dialog);
            Click(dialog, "Use Subtle Paper");
            Find<ComboBox>(dialog, "Paper texture blend").SelectedIndex = (int)BrushTextureBlend.Overlay;
            Find<NumericUpDown>(dialog, "Paper texture strength %").Value = 43;
            Click(dialog, "OK");
            Dispatcher.UIThread.RunJobs();
            Assert.True(work.IsCompletedSuccessfully);
            var applied = Assert.IsType<BrushPreset>(work.Result);
            var options = Assert.IsType<BrushAdvancedSettings>(applied.Advanced);
            Assert.Equal(false, options.PressureSize);
            Assert.Equal(true, options.PressureOpacity);
            Assert.Equal(.24f, options.MinimumOpacity, 3);
            Assert.Equal(.37f, options.Flow, 3);
            Assert.Equal(.52f, options.EndTaper, 3);
            Assert.Equal(BrushPassBlend.Screen, Assert.Single(options.Passes).Blend);
            Assert.True(options.NonOverlappingStipple);
            Assert.Equal(25, options.HueJitter);
            var paper = Assert.IsType<BrushPaperTexture>(options.PaperTexture);
            Assert.Equal(BrushTextureBlend.Overlay, paper.Blend);
            Assert.Equal(.43f, paper.Strength, 3);
            Assert.Equal(32, paper.Tile.Width);
            Assert.Same(applied, window.CurrentBrush);
            var saved = Assert.Single(new CustomBrushLibrary(folder).Load());
            Assert.True(BrushAdvancedSettings.Equivalent(options, saved.Advanced));
        }
        finally
        {
            CloseEditor(window);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void MaterialEditorReordersAndTintsWithoutMutatingTheOriginalPreset()
    {
        var a = new BrushMaterial(1, 1, new byte[] { 255, 10, 20, 255 });
        var b = new BrushMaterial(1, 1, new byte[] { 0, 220, 40, 150 });
        var source = new[] { a, b };
        var window = new Window();
        var editor = new BrushLabMaterialEditor(window, source, BrushMaterialOrder.Sequential);
        window.Content = editor.Content;
        window.Show();
        try
        {
            Realize(window);
            Click(window, "Later");
            Find<CheckBox>(window, "Tint selected tip with brush color").IsChecked = true;
            Find<ComboBox>(window, "Material order").SelectedIndex = 1;
            var edited = editor.Read();
            Assert.Equal(b, edited[0]);
            Assert.Equal(a.Rgba, edited[1].Rgba);
            Assert.True(edited[1].Tint);
            Assert.False(source[0].Tint);
            Assert.Equal(BrushMaterialOrder.SeededRandom, editor.Order);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void CaptureFromCanvasUsesSelectionAndLeavesEditablePixelsUntouched()
    {
        using var doc = new Document(7, 5, false);
        var green = System.Drawing.Color.FromArgb(19, 181, 73);
        doc.Active.Bmp.SetPixel(3, 2, green);
        doc.AddLayer();
        var red = System.Drawing.Color.FromArgb(177, 30, 65);
        doc.Active.Bmp.SetPixel(4, 2, red);
        doc.Commit("Fixture");

        var selection = new byte[doc.W * doc.H];
        selection[2 * doc.W + 3] = 255;
        selection[2 * doc.W + 4] = 128;
        doc.SetSelection(selection, SelMode.Replace);
        int history = doc.HI;
        int[] source = Px.Get(doc.Active.Bmp);

        var active = BrushLabMaterialEditor.Capture(doc, merged: false);
        var merged = BrushLabMaterialEditor.Capture(doc, merged: true);
        Assert.Equal(2, active.Width);
        Assert.Equal(1, active.Height);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 177, 30, 65, 128 }, active.Rgba);
        Assert.Equal(new byte[] { 19, 181, 73, 255, 177, 30, 65, 128 }, merged.Rgba);
        Assert.Equal(history, doc.HI);
        Assert.Equal(source, Px.Get(doc.Active.Bmp));
    }

    private static MainWindow OpenEditor()
    {
        var editor = new MainWindow();
        editor.Show();
        Realize(editor);
        return editor;
    }

    private static void CloseEditor(MainWindow editor)
    {
        foreach (var dialog in editor.OwnedWindows.ToArray()) dialog.Close();
        editor.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Window window, string label) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == label);

    private static void Click(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
