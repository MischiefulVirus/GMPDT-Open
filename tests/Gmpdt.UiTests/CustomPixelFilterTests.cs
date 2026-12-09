// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class CustomPixelFilterTests
{
    [Fact]
    public void FormulasUseFrozenPixelsAndClampNeighborCoordinatesAndDisplacement()
    {
        int[] source = { unchecked((int)0x80642009), unchecked((int)0xFF1E483D) };
        var program = CustomPixelFilter.Parse("""
            # Read neighbors and original channels, never the output under construction.
            r = sampleR(-100,0)
            g = r
            b = x
            a = mix(a,1,p)
            """);
        Assert.Equal(new[] { unchecked((int)0xC0646400), unchecked((int)0xFF641EFF) },
            program.Render(source, 2, 1, new[] { .5, .5, .5 }));
        Assert.Equal(new[] { unchecked((int)0x80642009), unchecked((int)0xFF1E483D) }, source);

        var row = Enumerable.Range(0, 40).Select(red => unchecked((int)(0xFF000000u | ((uint)red << 16)))).ToArray();
        var bounded = CustomPixelFilter.Parse("r = sampleR(9000,0)").Render(row, 40, 1, new[] { 0d, 0, 0 });
        Assert.Equal(16, (bounded[0] >> 16) & 255);
        Assert.Equal(39, (bounded[^1] >> 16) & 255);
    }

    [Theory]
    [InlineData("")]
    [InlineData("r = 1\nr = 2")]
    [InlineData("r = exec(1)")]
    [InlineData("r = System.IO.File.ReadAllText('/tmp/name')")]
    [InlineData("r = sampleR(1)")]
    [InlineData("a = 1e99")]
    public void InvalidOrOutOfScopeProgramsAreRejected(string source) =>
        Assert.Throws<FormatException>(() => CustomPixelFilter.Parse(source));

    [Fact]
    public void BudgetsAndCancellationAreEnforcedAndNumericFaultsHaveDefinedOutputs()
    {
        Assert.Throws<FormatException>(() => CustomPixelFilter.Parse("r = " + new string('(', 18) + "0" + new string(')', 18)));
        Assert.Throws<FormatException>(() => CustomPixelFilter.Parse("r = " + string.Join(" + ", Enumerable.Repeat("0", 70))));
        Assert.Throws<FormatException>(() => CustomPixelFilter.Parse(new string('x', CustomPixelFilter.MaxCharacters + 1)));
        var program = CustomPixelFilter.Parse("r = pow(-1,0.5) + 5/0\ng = 1 + 5%0\nb = 10000");
        Assert.Equal(unchecked((int)0xAA00FFFF), Assert.Single(program.Render(
            new[] { unchecked((int)0xAA112233) }, 1, 1, new[] { 0d, 0, 0 })));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => program.Render(new int[1], 1, 1, new[] { 0d, 0, 0 }, cancellation.Token));
        int[] large = new int[1500 * 1500];
        var expensive = CustomPixelFilter.Parse("r = " + string.Join(" + ", Enumerable.Repeat("pow(r,2)", 15)));
        Assert.Throws<InvalidOperationException>(() => expensive.Render(large, 1500, 1500, new[] { 0d, 0, 0 }));
    }

    [Fact]
    public void LocalPresetRoundTripsFormulaAndSlidersAndCapsInputFileSize()
    {
        var preset = CustomPixelFilterPreset.Example with { P = .12, Q = .82, T = .07 };
        using var stream = new MemoryStream();
        preset.Save(stream);
        stream.Position = 0;
        var loaded = CustomPixelFilterPreset.Load(stream);
        Assert.Equal(preset, loaded);
        int[] source = { unchecked((int)0xFF976C54) };
        var values = new[] { loaded.P, loaded.Q, loaded.T };
        Assert.Equal(preset.Compile().Render(source, 1, 1, values), loaded.Compile().Render(source, 1, 1, values));
        Assert.Throws<InvalidDataException>(() => CustomPixelFilterPreset.Load(new MemoryStream(new byte[CustomPixelFilterPreset.MaxFileBytes + 1])));
        Assert.Throws<InvalidDataException>(() => (preset with { Version = 2 }).Save(Stream.Null));
        Assert.Throws<InvalidDataException>(() => (preset with { P = double.NaN }).Save(Stream.Null));
    }

    [AvaloniaFact]
    public void EditorCancelsWithoutEditsAndAppliesLatestReadyFilterWithSelectionAlphaLockAndUndo()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            Realize(window);
            view.Fit();
            const int baselinePixel = unchecked((int)0x80994455);
            int[] baseline = Enumerable.Repeat(baselinePixel, document.W * document.H).ToArray();
            Px.Set(document.Active.Bmp, baseline);
            document.Touch();
            document.Active.Settings = document.Active.Settings with { AlphaLock = true };
            document.Commit("Source", preserveLayerAlpha: false);
            byte[] mask = new byte[baseline.Length];
            // Select the left half of every row so only it gets red and alpha relief.
            for (int y = 0; y < document.H; y++) Array.Fill(mask, (byte)255, y * document.W, document.W / 2);
            document.SetSelection(mask, SelMode.Replace);
            document.MarkSaved();
            int history = document.HI;

            var first = Open();
            var apply = Button(first, "Apply");
            var status = Find<TextBlock>(first, "Pixel filter preview status");
            PumpUntil(() => apply.IsEnabled && status.Text == "Preview ready");
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.Equal(baseline, Px.Get(document.Active.Bmp));
            Click(Button(first, "Cancel"));
            PumpUntil(() => !window.OwnedWindows.Contains(first));
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.Equal(baseline, Px.Get(document.Active.Bmp));

            var second = Open();
            var editor = Find<TextBox>(second, "Pixel filter formulas");
            status = Find<TextBlock>(second, "Pixel filter preview status");
            apply = Button(second, "Apply");
            editor.Text = "r = notAllowed(0)";
            PumpUntil(() => status.Text.StartsWith("Preview failed:"));
            Assert.False(apply.IsEnabled);
            Assert.Equal(history, document.HI);
            editor.Text = "r = p\na = 1";
            Find<Slider>(second, "Pixel filter p").Value = .2;
            Assert.False(apply.IsEnabled);
            PumpUntil(() => apply.IsEnabled && status.Text == "Preview ready");
            Assert.Equal(baseline, Px.Get(document.Active.Bmp));
            Click(apply);
            PumpUntil(() => !window.OwnedWindows.Contains(second) && document.HI == history + 1);
            Assert.Equal("Custom Pixel Filter", document.Hist[document.HI].Name);
            var result = Px.Get(document.Active.Bmp);
            Assert.Equal(unchecked((int)0x80334455), result[0]);
            Assert.Equal(baselinePixel, result[document.W - 1]);
            Assert.Equal(.2, window.RepeatableEffectValues[0], 6);
            document.Undo();
            Assert.Equal(history, document.HI);
            Assert.Equal(baseline, Px.Get(document.Active.Bmp));

            var third = Open();
            Assert.Equal("r = p\na = 1", Find<TextBox>(third, "Pixel filter formulas").Text);
            Click(Button(third, "Cancel"));
            PumpUntil(() => !window.OwnedWindows.Contains(third));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            document.MarkSaved();
            window.Close();
        }

        Window Open()
        {
            var item = window.FindControl<MenuItem>("EffectsMenu")!.Items
                .OfType<MenuItem>().Single(entry => AutomationProperties.GetName(entry) == "Custom Pixel Filter");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            PumpUntil(() => window.OwnedWindows.Any(child => child.Title == "Custom Pixel Filter"));
            var dialog = window.OwnedWindows.Single(child => child.Title == "Custom Pixel Filter");
            Realize(dialog);
            return dialog;
        }
    }

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Window window, string label) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == label);

    private static Button Button(Window window, string content) =>
        window.GetVisualDescendants().OfType<Button>().Single(control => Equals(control.Content, content));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    private static void PumpUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < 8000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Timed out waiting for the custom filter.");
    }
}
