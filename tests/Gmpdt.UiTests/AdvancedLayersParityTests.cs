// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AdvancedLayersParityTests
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
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            // Commands under test intentionally leave the document dirty; skip the save prompt.
            Document.MarkSaved();
            Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    // ---------------------------------------------------------------- metadata and flags

    [AvaloniaFact]
    public void ColorSlot_Parameters_Use_The_Live_Palette_Defaults()
    {
        using var session = new Session();
        var window = session.Window;

        var primarySlot = new Param { Name = "Ink", Color = true, ColorSlot = 1, Def = 0 };
        var secondarySlot = new Param { Name = "Ink", Color = true, ColorSlot = 2, Def = 0 };
        var literal = new Param { Name = "Ink", Color = true, ColorSlot = 0, Def = unchecked((int)0xFF112233) };

        Assert.Equal((double)SD.Color.Black.ToArgb(), window.EffectParameter(primarySlot).Def);
        Assert.Equal((double)SD.Color.White.ToArgb(), window.EffectParameter(secondarySlot).Def);
        Assert.Same(literal, window.EffectParameter(literal));
    }

    [AvaloniaFact]
    public void Adjustment_Choices_Are_Live_Sorted_And_Contain_The_Defaults()
    {
        var options = MainWindow.AdjustmentChoices();

        Assert.NotEmpty(options);
        Assert.All(options, effect => Assert.NotNull(effect.Run));
        Assert.All(options, effect => Assert.True(effect.SupportsLiveLayers));
        Assert.Equal(options.Select(effect => effect.Name).OrderBy(name => name),
            options.Select(effect => effect.Name));
        Assert.Contains(options, effect => effect.Name == "Color Balance");
        Assert.Contains(options, effect => effect.Name == "Outer Glow");
    }

    [AvaloniaFact]
    public void ToggleClipping_Clips_Above_Base_And_Ignores_The_Base_Layer()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        document.AddLayer(false);
        document.Commit("Fixture");
        document.MarkSaved();
        Dispatcher.UIThread.RunJobs();
        int history = document.HI;

        window.ToggleClipping();
        Assert.True(document.Active.Settings.Clipped);
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Layer Clipping", document.Hist[document.HI].Name);

        document.Undo();
        Assert.False(document.Active.Settings.Clipped);

        document.Cur = 0;
        history = document.HI;
        window.ToggleClipping();
        Assert.False(document.Active.Settings.Clipped);
        Assert.Equal(history, document.HI);
    }

    [AvaloniaFact]
    public void ToggleAlphaLock_Toggles_Raster_But_Ignores_Adjustment_Layers()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        document.AddLayer(false);
        document.Commit("Fixture");
        document.MarkSaved();
        Dispatcher.UIThread.RunJobs();
        int history = document.HI;

        window.ToggleAlphaLock();
        Assert.True(document.Active.Settings.AlphaLock);
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Alpha Lock", document.Hist[document.HI].Name);

        document.Undo();
        Assert.False(document.Active.Settings.AlphaLock);

        document.Active.Settings = document.Active.Settings with
        {
            Adjustment = new LiveAdjustment("Color Balance", new double[] { 0, 0, 0 }),
        };
        history = document.HI;
        window.ToggleAlphaLock();
        Assert.False(document.Active.Settings.AlphaLock);
        Assert.Equal(history, document.HI);
    }

    // ---------------------------------------------------------------- adjustments

    [AvaloniaFact]
    public void AddAdjustmentLayer_Defaults_To_ColorBalance_Changes_Output_And_Is_One_Undo()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareGrayBackground(document);
        var baseline = Px.Get(document.Composite());
        int history = document.HI;

        var task = window.EditAdjustment(true);
        var chooser = WaitForWindow(window, "Add adjustment layer");
        var selector = chooser.GetVisualDescendants().OfType<ComboBox>().Single();
        Assert.Equal("Color Balance", selector.SelectedItem as string);
        Click(chooser, "OK");

        var parameters = WaitForWindow(window, "Color Balance");
        var redGreen = parameters.GetVisualDescendants().OfType<Slider>().ToArray();
        Assert.Equal(3, redGreen.Length);
        redGreen[0].Value = 60;
        Dispatcher.UIThread.RunJobs();
        Click(parameters, "OK");

        Complete(task);

        var adjustment = document.Active.Settings.Adjustment;
        Assert.NotNull(adjustment);
        Assert.Equal("Color Balance", adjustment!.Effect);
        Assert.Equal(60d, adjustment.Values[0]);
        Assert.Equal("Color Balance", document.Active.Name);
        Assert.False(document.Active.Settings.AlphaLock);
        Assert.Null(document.Active.Settings.Text);
        Assert.Null(document.Active.Settings.Shape);
        Assert.Equal(2, document.Layers.Count);
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Add Adjustment Layer", document.Hist[document.HI].Name);
        Assert.False(baseline.SequenceEqual(Px.Get(document.Composite())),
            "the adjustment layer should alter the composited output");

        document.Undo();
        Assert.Equal(history, document.HI);
        Assert.Equal(1, document.Layers.Count);
        Assert.True(baseline.SequenceEqual(Px.Get(document.Composite())));
    }

    [AvaloniaFact]
    public void EditAdjustmentLayer_Loads_Current_Values_And_Commits_Once()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareGrayBackground(document);
        AddColorBalance(window, 60);
        int history = document.HI;

        var task = window.EditAdjustment(false);
        var chooser = WaitForWindow(window, "Edit adjustment layer");
        Assert.Equal("Color Balance", chooser.GetVisualDescendants().OfType<ComboBox>().Single().SelectedItem as string);
        Click(chooser, "OK");

        var parameters = WaitForWindow(window, "Color Balance");
        var sliders = parameters.GetVisualDescendants().OfType<Slider>().ToArray();
        Assert.True(Math.Abs(sliders[0].Value - 60) < 0.001, "edit should load the current parameter value");
        sliders[0].Value = -20;
        Dispatcher.UIThread.RunJobs();
        Click(parameters, "OK");
        Complete(task);

        Assert.Equal(-20d, document.Active.Settings.Adjustment!.Values[0]);
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Edit Adjustment Layer", document.Hist[document.HI].Name);

        document.Undo();
        Assert.Equal(60d, document.Active.Settings.Adjustment!.Values[0]);
    }

    [AvaloniaFact]
    public void Cancel_On_Adjustment_Parameters_Leaves_The_Layer_And_History_Untouched()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareGrayBackground(document);
        AddColorBalance(window, 60);
        document.MarkSaved();
        var composite = Px.Get(document.Composite());
        int history = document.HI;

        var task = window.EditAdjustment(false);
        Click(WaitForWindow(window, "Edit adjustment layer"), "OK");
        var parameters = WaitForWindow(window, "Color Balance");
        parameters.GetVisualDescendants().OfType<Slider>().First().Value = 90;
        Dispatcher.UIThread.RunJobs();
        Click(parameters, "Cancel");
        Complete(task);

        Assert.Equal(60d, document.Active.Settings.Adjustment!.Values[0]);
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
        Assert.True(composite.SequenceEqual(Px.Get(document.Composite())));
    }

    // ---------------------------------------------------------------- editable effects

    [AvaloniaFact]
    public void Editable_Layer_Effect_Defaults_To_OuterGlow_And_Removal_Is_Undoable()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        PrepareGrayBackground(document);
        string name = document.Active.Name;
        int history = document.HI;

        var task = window.EditLayerEffect();
        var chooser = WaitForWindow(window, "Editable effect on layer");
        Assert.Equal("Outer Glow", chooser.GetVisualDescendants().OfType<ComboBox>().Single().SelectedItem as string);
        Click(chooser, "OK");
        Click(WaitForWindow(window, "Outer Glow"), "OK");
        Complete(task);

        var effect = document.Active.Settings.LayerEffect;
        Assert.NotNull(effect);
        Assert.Equal("Outer Glow", effect!.Effect);
        Assert.Equal(name, document.Active.Name);
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Set Editable Layer Effect", document.Hist[document.HI].Name);

        window.RemoveLayerEffect();
        Assert.Null(document.Active.Settings.LayerEffect);
        Assert.Equal(history + 2, document.HI);
        Assert.Equal("Remove Editable Layer Effect", document.Hist[document.HI].Name);

        document.Undo();
        Assert.Equal("Outer Glow", document.Active.Settings.LayerEffect!.Effect);
    }

    // ---------------------------------------------------------------- rasterize

    [AvaloniaFact]
    public void Rasterize_Removes_Text_But_Keeps_The_Raster()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        document.Commit("Fixture");
        document.MarkSaved();
        var bitmap = document.Active.Bmp;
        document.Active.Settings = document.Active.Settings with
        {
            Text = new TextLayerData("X", 0, 0, "Arial", 12, 0, 0, unchecked((int)0xFF000000), true, 0, 0, 0, 0, false),
        };
        int history = document.HI;

        Complete(window.RasterizeSpecialLayer());

        Assert.Null(document.Active.Settings.Text);
        Assert.Null(document.Active.Settings.Shape);
        Assert.Same(bitmap, document.Active.Bmp);
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Rasterize Layer", document.Hist[document.HI].Name);
    }

    [AvaloniaFact]
    public void Rasterize_On_Adjustment_Advises_Merge_Down_Without_History()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        document.AddLayer(false);
        document.Active.Settings = document.Active.Settings with
        {
            Adjustment = new LiveAdjustment("Color Balance", new double[] { 0, 0, 0 }),
        };
        document.Commit("Fixture");
        document.MarkSaved();
        Dispatcher.UIThread.RunJobs();
        int history = document.HI;

        var task = window.RasterizeSpecialLayer();
        var info = WaitForWindow(window, "Adjustment layer");
        Assert.Equal(history, document.HI);
        Assert.NotNull(document.Active.Settings.Adjustment);
        Click(info, "OK");
        Complete(task);

        Assert.Equal(history, document.HI);
        Assert.NotNull(document.Active.Settings.Adjustment);
    }

    // ---------------------------------------------------------------- helpers

    private static void PrepareGrayBackground(Document document)
    {
        var gray = new int[document.W * document.H];
        Array.Fill(gray, unchecked((int)0xFF808080));
        Px.Set(document.Layers[0].Bmp, gray);
        document.Touch();
        document.Commit("Fixture", preserveLayerAlpha: false);
        document.MarkSaved();
        Dispatcher.UIThread.RunJobs();
    }

    private static void AddColorBalance(MainWindow window, double firstValue)
    {
        var task = window.EditAdjustment(true);
        Click(WaitForWindow(window, "Add adjustment layer"), "OK");
        var parameters = WaitForWindow(window, "Color Balance");
        parameters.GetVisualDescendants().OfType<Slider>().First().Value = firstValue;
        Dispatcher.UIThread.RunJobs();
        Click(parameters, "OK");
        Complete(task);
    }

    private static Window WaitForWindow(MainWindow window, string title)
    {
        PumpUntil(window, () => window.OwnedWindows.Any(owned => owned.Title == title));
        var dialog = window.OwnedWindows.Single(owned => owned.Title == title);
        dialog.CaptureRenderedFrame().Dispose();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static void Click(Window dialog, string content) =>
        dialog.GetVisualDescendants().OfType<Button>()
            .First(button => Equals(button.Content, content))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Complete(Task task)
    {
        var watch = Stopwatch.StartNew();
        while (!task.IsCompleted && watch.ElapsedMilliseconds < 8000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(task.IsCompleted, "Timed out waiting for the advanced layer command.");
        task.GetAwaiter().GetResult();
    }

    private static void PumpUntil(Window window, Func<bool> condition, int timeoutMilliseconds = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Timed out waiting for the advanced layer dialog.");
    }
}
