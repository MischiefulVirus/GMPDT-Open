// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Headless parity coverage for the illustration-selection commands ported from
/// MainForm.IllustrationSelection / PaintingTools.cs:268-363. These drive the real
/// Avalonia dialogs and document state; no interactive desktop is involved.
/// </summary>
public class IllustrationSelectionParityTests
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
            Assert.NotNull(View);
            View.Fit();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            var state = JsonSerializer.SerializeToElement(
                Window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })));
            int count = state.GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Window.ExecuteAutomation("close_tab",
                    JsonSerializer.SerializeToElement(new { index, discard = true }));
            Window.Close();
        }
    }

    // ------------------------------------------------------------ 1. defaults / cancel

    [AvaloniaFact]
    public void Color_Range_Dialog_Defaults_And_Cancel_Is_A_No_Op()
    {
        using var s = new Session();
        var document = s.Document;
        int history = document.HI;
        var maskBefore = document.Mask;

        s.Window.OnSelectColorRange(null, new RoutedEventArgs());
        var dialog = OpenDialog(s.Window, "Select range around primary color");

        var tolerance = dialog.GetVisualDescendants().OfType<NumericUpDown>().Single();
        var compare = dialog.GetVisualDescendants().OfType<CheckBox>().Single();
        Assert.Equal(32m, tolerance.Value);
        Assert.Equal(0m, tolerance.Minimum);
        Assert.Equal(255m, tolerance.Maximum);
        Assert.False(compare.IsChecked ?? true);

        Click(dialog, "Cancel");
        PumpUntil(s.Window, () => !s.Window.OwnedWindows.Contains(dialog));

        Assert.Equal(history, document.HI);
        Assert.Same(maskBefore, document.Mask);
    }

    [AvaloniaFact]
    public void Expand_And_Contract_Dialogs_Default_To_5_And_Cancel_Leaves_The_Mask_Alone()
    {
        using var s = new Session();
        var document = s.Document;
        SeedMask(document, 100, 100, 160, 160);
        var mask = document.Mask;
        int history = document.HI;

        s.Window.OnExpandSelection(null, new RoutedEventArgs());
        var expand = OpenDialog(s.Window, "Expand Selection");
        var pixels = expand.GetVisualDescendants().OfType<NumericUpDown>().Single();
        Assert.Equal(5m, pixels.Value);
        Assert.Equal(1m, pixels.Minimum);
        Assert.Equal(400m, pixels.Maximum);
        Click(expand, "Cancel");
        PumpUntil(s.Window, () => !s.Window.OwnedWindows.Contains(expand));

        Assert.Same(mask, document.Mask);
        Assert.Equal(history, document.HI);

        s.Window.OnContractSelection(null, new RoutedEventArgs());
        var contract = OpenDialog(s.Window, "Contract Selection");
        var contractPixels = contract.GetVisualDescendants().OfType<NumericUpDown>().Single();
        Assert.Equal(5m, contractPixels.Value);
        Assert.Equal(1m, contractPixels.Minimum);
        Assert.Equal(400m, contractPixels.Maximum);
        Click(contract, "Cancel");
        PumpUntil(s.Window, () => !s.Window.OwnedWindows.Contains(contract));

        Assert.Same(mask, document.Mask);
        Assert.Equal(history, document.HI);
    }

    // ------------------------------------------------------------ 2. alpha threshold

    [AvaloniaFact]
    public void Color_Range_Compares_Each_Rgb_Channel_Not_Euclidean_Distance()
    {
        using var s = new Session();
        var document = s.Document;
        var pixels = new int[document.W * document.H];
        Array.Fill(pixels, unchecked((int)0xFFFFFFFF));
        // Per channel 100 away from black: inside a tolerance of 100 even though the
        // Euclidean distance (about 173) is well past it.
        pixels[10 * document.W + 10] = unchecked((int)0xFF646464);
        // Red is 101 away: outside the tolerance even though the Euclidean distance is small.
        pixels[20 * document.W + 20] = unchecked((int)0xFF650000);
        Px.Set(document.Active.Bmp, pixels);
        document.Commit("Setup", preserveLayerAlpha: false);
        document.MarkSaved();

        int history = document.HI;
        s.Window.OnSelectColorRange(null, new RoutedEventArgs());
        var dialog = OpenDialog(s.Window, "Select range around primary color");
        dialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 100;
        Click(dialog, "OK");
        PumpUntil(s.Window, () => document.HI == history + 1 && !s.Window.OwnedWindows.Contains(dialog));

        Assert.NotNull(document.Mask);
        Assert.Equal(255, (int)document.Mask![10 * document.W + 10]);
        Assert.Equal(0, (int)document.Mask![20 * document.W + 20]);
    }

    [AvaloniaFact]
    public void Color_Range_Compare_Alpha_Includes_The_Alpha_Channel()
    {
        using var withoutAlpha = new Session();
        var first = withoutAlpha.Document;
        SeedTwoAlphaLevels(first);

        int history = first.HI;
        withoutAlpha.Window.OnSelectColorRange(null, new RoutedEventArgs());
        var dialog = OpenDialog(withoutAlpha.Window, "Select range around primary color");
        dialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 0;
        // Compare alpha stays unchecked.
        Click(dialog, "OK");
        PumpUntil(withoutAlpha.Window, () => first.HI == history + 1 && !withoutAlpha.Window.OwnedWindows.Contains(dialog));

        Assert.NotNull(first.Mask);
        Assert.Equal(255, (int)first.Mask![10 * first.W + 10]);
        Assert.Equal(255, (int)first.Mask![20 * first.W + 20]);

        using var withAlpha = new Session();
        var second = withAlpha.Document;
        SeedTwoAlphaLevels(second);

        history = second.HI;
        withAlpha.Window.OnSelectColorRange(null, new RoutedEventArgs());
        var checkedDialog = OpenDialog(withAlpha.Window, "Select range around primary color");
        checkedDialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 0;
        checkedDialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
        Click(checkedDialog, "OK");
        PumpUntil(withAlpha.Window, () => second.HI == history + 1 && !withAlpha.Window.OwnedWindows.Contains(checkedDialog));

        Assert.NotNull(second.Mask);
        Assert.Equal(255, (int)second.Mask![10 * second.W + 10]);
        Assert.Equal(0, (int)second.Mask![20 * second.W + 20]);
    }

    // ------------------------------------------------------------ 3. selection undo

    [AvaloniaFact]
    public void Expand_Selection_Is_A_Selection_Only_Edit_That_Undo_Restores()
    {
        using var s = new Session();
        var document = s.Document;
        SeedMask(document, 100, 100, 160, 160);
        var originalMask = document.Mask;
        var pixels = Px.Get(document.Active.Bmp);
        int history = document.HI;
        Assert.False(document.Dirty);

        s.Window.OnExpandSelection(null, new RoutedEventArgs());
        var dialog = OpenDialog(s.Window, "Expand Selection");
        Click(dialog, "OK");
        PumpUntil(s.Window, () => document.HI == history + 1 && !s.Window.OwnedWindows.Contains(dialog));

        Assert.Equal("Expand Selection", document.Hist[document.HI].Name);
        // The mask changed, but the document is not dirty and pixels are untouched.
        Assert.False(document.Dirty);
        Assert.True(pixels.SequenceEqual(Px.Get(document.Active.Bmp)));
        Assert.Equal(255, (int)document.Mask![130 * document.W + 95]);
        Assert.Equal(0, (int)document.Mask![130 * document.W + 94]);
        Assert.Equal(255, (int)document.Mask![130 * document.W + 164]);
        Assert.Equal(0, (int)document.Mask![130 * document.W + 165]);

        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(history, document.HI);
        Assert.Same(originalMask, document.Mask);
        Assert.Equal(0, (int)document.Mask![130 * document.W + 95]);
        Assert.False(document.Dirty);
    }

    // ------------------------------------------------------------ 4. enclosed vs exterior

    [AvaloniaFact]
    public void Fill_Enclosed_Areas_Fills_The_Interior_But_Not_The_Exterior()
    {
        using var s = new Session();
        var document = s.Document;
        PrepareTransparentRing(document, ringAlpha: 255);
        int history = document.HI;

        s.Window.OnFillEnclosedAreas(null, new RoutedEventArgs());

        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Fill Enclosed Areas", document.Hist[document.HI].Name);
        Assert.Equal(255, document.Active.Bmp.GetPixel(150, 150).A); // enclosed interior
        Assert.Equal(0, document.Active.Bmp.GetPixel(50, 50).A);     // exterior stays clear
    }

    [AvaloniaFact]
    public void Fill_Enclosed_Areas_Uses_The_128_Alpha_Threshold()
    {
        // Alpha 128 on the ring is opaque enough to enclose; the centre is filled.
        using var blocked = new Session();
        var blockedDoc = blocked.Document;
        PrepareTransparentRing(blockedDoc, ringAlpha: 128);
        blocked.Window.OnFillEnclosedAreas(null, new RoutedEventArgs());
        Assert.Equal(255, blockedDoc.Active.Bmp.GetPixel(150, 150).A);

        // Alpha 127 is below the threshold, so the ring leaks and nothing is enclosed.
        using var leaking = new Session();
        var leakingDoc = leaking.Document;
        PrepareTransparentRing(leakingDoc, ringAlpha: 127);
        int history = leakingDoc.HI;
        leaking.Window.OnFillEnclosedAreas(null, new RoutedEventArgs());
        // The command still records one edit (matching ApplyArea), but no pixel is enclosed.
        Assert.Equal(history + 1, leakingDoc.HI);
        Assert.Equal(0, leakingDoc.Active.Bmp.GetPixel(150, 150).A);
    }

    [AvaloniaFact]
    public void Fill_Enclosed_Areas_Respects_Selection_Coverage_And_Alpha_Lock()
    {
        using var s = new Session();
        var document = s.Document;
        PrepareTransparentRing(document, ringAlpha: 255);

        // Give part of the interior a semi-transparent fill and alpha-lock the layer.
        var pixels = Px.Get(document.Active.Bmp);
        for (int y = 120; y < 180; y++)
            for (int x = 120; x < 180; x++)
                pixels[y * document.W + x] = unchecked((int)0x64FFFFFF);
        // Split the ring with an opaque wall. The selection must include that wall
        // and the outer border: a selection edge through the cavity opens it in WinForms.
        for (int y = 100; y <= 200; y++)
            pixels[y * document.W + 149] = unchecked((int)0xFF000000);
        Px.Set(document.Active.Bmp, pixels);
        document.Active.Settings = document.Active.Settings with { AlphaLock = true };
        document.Commit("Setup", preserveLayerAlpha: false);
        document.MarkSaved();

        var mask = new byte[document.W * document.H];
        for (int y = 100; y <= 200; y++)
            for (int x = 149; x <= 200; x++)
                mask[y * document.W + x] = 255;
        document.SetSelection(mask, SelMode.Replace);
        document.Commit("Select", pixels: false, selectionOnly: true);
        document.MarkSaved();

        s.Window.OnFillEnclosedAreas(null, new RoutedEventArgs());

        // Selected semi-transparent pixel keeps its alpha (alpha lock) but takes the ink.
        var locked = document.Active.Bmp.GetPixel(160, 150);
        Assert.Equal(100, locked.A);
        Assert.Equal(0, (int)((locked.ToArgb() >> 16) & 255));
        // Unselected semi-transparent pixel is untouched.
        Assert.Equal(unchecked((int)0x64FFFFFF), document.Active.Bmp.GetPixel(130, 150).ToArgb());
    }

    // ------------------------------------------------------------ 5. combine + sampler

    [AvaloniaFact]
    public void Color_Range_Respects_The_Selection_Combine_Mode()
    {
        using var s = new Session();
        var document = s.Document;
        var black = new int[document.W * document.H];
        Array.Fill(black, unchecked((int)0xFF000000));
        Px.Set(document.Active.Bmp, black);
        document.Commit("Setup", preserveLayerAlpha: false);
        document.MarkSaved();
        SeedMask(document, 10, 10, 20, 20);

        s.Window.FindControl<ComboBox>("SelectionMode")!.SelectedIndex = (int)SelMode.Intersect;
        Dispatcher.UIThread.RunJobs();

        int history = document.HI;
        s.Window.OnSelectColorRange(null, new RoutedEventArgs());
        var dialog = OpenDialog(s.Window, "Select range around primary color");
        dialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 0;
        Click(dialog, "OK");
        PumpUntil(s.Window, () => document.HI == history + 1 && !s.Window.OwnedWindows.Contains(dialog));

        Assert.NotNull(document.Mask);
        Assert.Equal(255, (int)document.Mask![15 * document.W + 15]); // kept overlap
        Assert.Equal(0, (int)document.Mask![400 * document.W + 400]); // outside the old selection
    }

    [AvaloniaFact]
    public void Color_Range_Samples_The_Active_Layer_Or_The_Composite()
    {
        using var s = new Session();
        var window = s.Window;
        var document = s.Document;

        var black = new int[document.W * document.H];
        Array.Fill(black, unchecked((int)0xFF000000));
        Px.Set(document.Layers[0].Bmp, black);
        document.Cur = 0;
        document.Touch();

        document.AddLayer(commit: false);
        var top = new int[document.W * document.H];
        // Transparent pixels hide a red RGB so the active-layer sampler cannot match black.
        Array.Fill(top, unchecked((int)0x00FF0000));
        for (int y = 300; y < 400; y++)
            for (int x = 300; x < 400; x++)
                top[y * document.W + x] = unchecked((int)0xFFFFFFFF);
        Px.Set(document.Active.Bmp, top);
        document.Touch();
        document.Commit("Setup", preserveLayerAlpha: false);
        document.MarkSaved();

        // Active-layer sampler: nothing on the top layer matches the black primary.
        window.FindControl<ComboBox>("SamplingMode")!.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        int history = document.HI;
        window.OnSelectColorRange(null, new RoutedEventArgs());
        var activeDialog = OpenDialog(window, "Select range around primary color");
        activeDialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 0;
        Click(activeDialog, "OK");
        PumpUntil(window, () => document.HI == history + 1 && !window.OwnedWindows.Contains(activeDialog));
        Assert.Null(document.Mask);

        // Composite sampler: the black background layer shows through the transparent top.
        window.FindControl<ComboBox>("SamplingMode")!.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        history = document.HI;
        window.OnSelectColorRange(null, new RoutedEventArgs());
        var compositeDialog = OpenDialog(window, "Select range around primary color");
        compositeDialog.GetVisualDescendants().OfType<NumericUpDown>().Single().Value = 0;
        Click(compositeDialog, "OK");
        PumpUntil(window, () => document.HI == history + 1 && !window.OwnedWindows.Contains(compositeDialog));

        Assert.NotNull(document.Mask);
        Assert.Equal(255, (int)document.Mask![50 * document.W + 50]);   // black background
        Assert.Equal(0, (int)document.Mask![350 * document.W + 350]);   // opaque white block
    }

    // ------------------------------------------------------------ helpers

    private static Window OpenDialog(MainWindow owner, string title)
    {
        PumpUntil(owner, () => owner.OwnedWindows.Any(window => window.Title == title));
        var dialog = owner.OwnedWindows.Single(window => window.Title == title);
        dialog.CaptureRenderedFrame().Dispose();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static void Click(Window dialog, string content) =>
        dialog.GetVisualDescendants().OfType<Button>()
            .First(button => Equals(button.Content, content))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void SeedMask(Document document, int x0, int y0, int x1, int y1)
    {
        var mask = new byte[document.W * document.H];
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                mask[y * document.W + x] = 255;
        document.SetSelection(mask, SelMode.Replace);
        document.Commit("Rectangle Select", pixels: false, selectionOnly: true);
        document.MarkSaved();
    }

    private static void SeedTwoAlphaLevels(Document document)
    {
        var pixels = new int[document.W * document.H];
        Array.Fill(pixels, unchecked((int)0xFFFFFFFF));
        pixels[10 * document.W + 10] = unchecked((int)0xFF000000); // opaque black
        pixels[20 * document.W + 20] = unchecked((int)0x14000000); // alpha 20, black RGB
        Px.Set(document.Active.Bmp, pixels);
        document.Commit("Setup", preserveLayerAlpha: false);
        document.MarkSaved();
    }

    private static void PrepareTransparentRing(Document document, int ringAlpha)
    {
        var pixels = new int[document.W * document.H];
        int ring = ringAlpha << 24; // opaque-enough black ring, transparent everywhere else
        for (int x = 100; x <= 200; x++)
        {
            pixels[100 * document.W + x] = ring;
            pixels[200 * document.W + x] = ring;
        }
        for (int y = 100; y <= 200; y++)
        {
            pixels[y * document.W + 100] = ring;
            pixels[y * document.W + 200] = ring;
        }
        Px.Set(document.Active.Bmp, pixels);
        document.Commit("Setup", preserveLayerAlpha: false);
        document.MarkSaved();
    }

    private static void PumpUntil(Window owner, Func<bool> condition, int timeoutMilliseconds = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Timed out waiting for the illustration-selection state.");
    }
}
