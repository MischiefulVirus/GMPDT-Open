// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class MorphologicalAntialiasTests
{
    private const string Name = "Morphological Anti-alias";
    private const int ClearGreen = 0x0000FF00;
    private const int Red = unchecked((int)0xFFFF0000);
    private const int Side = 31;

    [Fact]
    public void StaircaseGetsFractionalAlphaWithoutHiddenRgbFringe()
    {
        var source = Staircase(Side, Side, ClearGreen, Red);
        var strong = MorphologicalAntialias.Render(source, Side, Side, 48, 100, 12, default);
        var gentle = MorphologicalAntialias.Render(source, Side, Side, 48, 25, 12, default);
        int changes = 0;
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] == strong[i]) continue;
            changes++;
            Assert.InRange(strong[i] >>> 24, 1, 254);
            Assert.Equal(Red & 0xFFFFFF, strong[i] & 0xFFFFFF);
            Assert.InRange(Math.Abs((gentle[i] >>> 24) - (source[i] >>> 24)), 0,
                Math.Abs((strong[i] >>> 24) - (source[i] >>> 24)));
            Assert.InRange(Math.Abs(i / Side - (i % Side / 2 + 5)), 0, 1);
        }
        Assert.True(changes > 10);
        Assert.NotEqual(strong, gentle);
        Assert.Equal(source, MorphologicalAntialias.Render(source, Side, Side, 48, 0, 12, default));
    }

    [Fact]
    public void KeepsSquareCornersAndLowContrastStepsSharp()
    {
        var rectangle = Enumerable.Range(0, Side * Side).Select(i =>
            i % Side is >= 9 and < 20 && i / Side is >= 5 and < 20 ? Red : ClearGreen).ToArray();
        Assert.Equal(rectangle, MorphologicalAntialias.Render(rectangle, Side, Side, 48, 100, 12, default));
        var lowContrast = Staircase(Side, Side, unchecked((int)0xFF434343), unchecked((int)0xFF505050));
        Assert.Equal(lowContrast, MorphologicalAntialias.Render(lowContrast, Side, Side, 48, 100, 12, default));
        Assert.NotEqual(lowContrast, MorphologicalAntialias.Render(lowContrast, Side, Side, 5, 100, 12, default));
    }

    [Fact]
    public void HonorsEffectSelectionAndRenderCancellation()
    {
        var source = Staircase(Side, Side, ClearGreen, Red);
        var effect = Assert.Single(Fx.Effects, item => item.Name == Name);
        double[] values = [48, 100, 12];
        var expected = effect.Run(source, Side, Side, values);
        int at = Enumerable.Range(0, source.Length).First(i => expected[i] != source[i]);
        var selected = new byte[source.Length];
        selected[at] = 255;
        var result = Fx.RenderEffect(effect, source, Side, Side, values, selected, TestContext.Current.CancellationToken);
        var selectedOnly = (int[])source.Clone();
        selectedOnly[at] = expected[at];
        Assert.Equal(selectedOnly, result);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => MorphologicalAntialias.Render(source, Side, Side, 48, 100, 12, canceled.Token));
    }

    [AvaloniaFact]
    public void MenuPreviewsAndAppliesWithoutMutatingBeforeConfirmationAndUndoRestoresOriginal()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            int[] source = Staircase(document.W, document.H, ClearGreen, Red);
            Px.Set(document.Active.Bmp, source);
            document.Touch();
            document.Commit("Staircase fixture");
            document.MarkSaved();
            int revision = document.HI;
            var menu = window.FindControl<MenuItem>("EffectsMenu")!;
            var item = Leaves(menu).Single(sub => Equals(sub.Header, Name));
            Assert.NotNull(item.Icon);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Wait(() => window.OwnedWindows.Any(dialog => dialog.Title == Name));
            var dialog = window.OwnedWindows.Single(owned => owned.Title == Name);
            using (dialog.CaptureRenderedFrame()) { }
            var apply = dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Apply"));
            Wait(() => apply.IsEnabled && dialog.GetVisualDescendants().OfType<TextBlock>()
                .Any(label => label.Text == "Preview ready"));
            Assert.Equal(revision, document.HI);
            Assert.Equal(source, Px.Get(document.Active.Bmp));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => document.HI == revision + 1 && !window.OwnedWindows.Contains(dialog));
            Assert.Equal(Name, document.Hist[document.HI].Name);
            Assert.NotEqual(source, Px.Get(document.Active.Bmp));
            document.Undo();
            Assert.Equal(source, Px.Get(document.Active.Bmp));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            document.MarkSaved();
            window.Close();
        }
    }

    private static int[] Staircase(int width, int height, int light, int dark) =>
        Enumerable.Range(0, width * height).Select(i => i / width >= i % width / 2 + 5 ? dark : light).ToArray();

    private static System.Collections.Generic.IEnumerable<MenuItem> Leaves(MenuItem menu) =>
        menu.Items.OfType<MenuItem>().SelectMany(item => item.Items.Count == 0 ? new[] { item } : Leaves(item));

    private static void Wait(Func<bool> predicate)
    {
        var clock = Stopwatch.StartNew();
        while (!predicate() && clock.ElapsedMilliseconds < 8000)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(predicate(), "Timed out waiting for the filter preview.");
    }
}
