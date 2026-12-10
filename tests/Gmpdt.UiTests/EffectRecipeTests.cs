// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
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

public sealed class EffectRecipeTests
{
    [Fact]
    public void VhsUsesActualEffectsDeterministicallyAndRecipeRoundTrips()
    {
        const int width = 48, height = 32;
        var original = Pixels(width, height);
        var input = original.ToArray();
        var vhs = EffectRecipe.VhsCover;
        Assert.True(vhs.IsValid());
        Assert.Equal(new[] { "CRT Signal Damage", "Chromatic Aberration", "Film Grain" },
            vhs.Steps.Select(step => step.Effect));

        using var bytes = new MemoryStream();
        vhs.Write(bytes);
        bytes.Position = 0;
        var reloaded = EffectRecipe.Read(bytes);
        Assert.Equal("VHS Cover", reloaded.Name);
        var output = vhs.Render(input, width, height);
        Assert.False(original.SequenceEqual(output));
        Assert.Equal(original, input);
        Assert.Equal(output, reloaded.Render(input, width, height));
        var remixed = vhs with { Steps = vhs.Steps.Reverse().ToImmutableArray() };
        Assert.False(output.SequenceEqual(remixed.Render(input, width, height)));
        var bypass = vhs with { Steps = vhs.Steps.Select(step => step with { Enabled = false }).ToImmutableArray() };
        Assert.Equal(input, bypass.Render(input, width, height));
    }

    [Fact]
    public async Task BackgroundRecipesMatchCpuAndHonorCancellation()
    {
        const int side = 256;
        var input = Pixels(side, side);
        var original = (int[])input.Clone();
        var recipe = new EffectRecipe(EffectRecipe.CurrentVersion, "Surface recipe",
            [new("Surface Blur", [7, 20], true, 0)]);
        var expected = recipe.Render(input, side, side);
        var actual = await Task.Run(() =>
        {
            var result = recipe.RenderBackground(input, side, side, TestContext.Current.CancellationToken);
            Assert.False(EffectComputeContext.IsBackgroundEffect);
            return result;
        }, TestContext.Current.CancellationToken);
        Assert.Equal(expected, actual);
        Assert.Equal(original, input);

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => recipe.RenderBackground(input, side, side, canceled.Token));
        Assert.False(EffectComputeContext.IsBackgroundEffect);
    }

    [Theory]
    [InlineData("""{"version":2,"name":"Bad","steps":[{"effect":"Film Grain","values":[20,30],"enabled":true,"seed":42}]}""")]
    [InlineData("""{"version":1,"name":"Bad","steps":[{"effect":"Unknown effect","values":[],"enabled":false,"seed":42}]}""")]
    [InlineData("""{"version":1,"name":"Bad","steps":[{"effect":"Film Grain","values":[101,30],"enabled":true,"seed":42}]}""")]
    [InlineData("""{"version":1,"name":"Bad","steps":[{"effect":"Film Grain","values":[1.2,30],"enabled":true,"seed":42}]}""")]
    [InlineData("""{"version":1,"name":"Bad","steps":[{"effect":"Film Grain","values":[10,30],"enabled":true,"seed":42,"script":"not allowed"}]}""")]
    [InlineData("""{"version":1,"name":"Bad","steps":[]}""")]
    [InlineData("""{"version":1,"name":"Missing seed","steps":[{"effect":"Film Grain","values":[10,30],"enabled":true}]}""")]
    public void ImportRejectsBadRecipes(string json)
    {
        using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.Throws<InvalidDataException>(() => EffectRecipe.Read(bytes));
    }

    [Fact]
    public void RecipeIsBoundedAndDisabledStepsDoNotAffectRender()
    {
        var recipe = EffectRecipe.VhsCover;
        using var oversized = new MemoryStream(new byte[EffectRecipe.MaximumFileBytes + 1]);
        Assert.Throws<InvalidDataException>(() => EffectRecipe.Read(oversized));
        var tooMany = recipe with { Steps = Enumerable.Repeat(recipe.Steps[0], EffectRecipe.MaximumSteps + 1).ToImmutableArray() };
        Assert.False(tooMany.IsValid());

        var input = Pixels(24, 16);
        var onlyGrain = recipe with { Steps = [recipe.Steps[0] with { Enabled = false }, recipe.Steps[2]] };
        var onlyGrain2 = recipe with { Steps = [recipe.Steps[2]] };
        Assert.Equal(onlyGrain.Render(input, 24, 16), onlyGrain2.Render(input, 24, 16));
    }

    [Fact]
    public void LegacyAndStackProjectRoundTripPreserveOriginalPixelsAndComposite()
    {
        const int width = 48, height = 32;
        var original = Pixels(width, height);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            using var document = new Document(width, height, false);
            Px.Set(document.Active.Bmp, original);
            document.Touch();
            document.Active.Settings = document.Active.Settings with
            {
                LayerEffect = new LiveAdjustment("Invert Colors", Array.Empty<double>()),
            };
            document.Commit("Legacy Fixture");
            int[] legacy = Px.Get(document.Composite());
            Ora.Save(document, path);
            using (var loaded = Ora.Load(path))
            {
                Assert.Null(loaded.Active.Settings.EffectStack);
                Assert.Equal("Invert Colors", loaded.Active.Settings.LayerEffect.Effect);
                Assert.Equal(legacy, Px.Get(loaded.Composite()));
            }

            var vhs = EffectRecipe.VhsCover;
            document.Active.Settings = document.Active.Settings with { LayerEffect = null, EffectStack = vhs };
            document.Commit("VHS Cover", pixels: false);
            using var exported = document.CopyExportComposite();
            var expected = Px.Get(exported);
            Assert.False(expected.SequenceEqual(original));
            Ora.Save(document, path);
            using var reopened = Ora.Load(path);
            Assert.Equal("VHS Cover", reopened.Active.Settings.EffectStack.Name);
            Assert.Equal(original, Px.Get(reopened.Active.Bmp));
            Assert.Equal(expected, Px.Get(reopened.Composite()));
            using var archive = ZipFile.OpenRead(path);
            using var merged = archive.GetEntry("mergedimage.png").Open();
            using var png = new SD.Bitmap(merged);
            Assert.Equal(expected, Px.Get(png));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BakingWithMergeDownDoesNotIncludeTheStackTwice()
    {
        using var doc = new Document(48, 32, false);
        Px.Set(doc.Active.Bmp, Pixels(doc.W, doc.H));
        doc.Touch();
        doc.Active.Settings = doc.Active.Settings with { EffectStack = EffectRecipe.VhsCover };
        doc.Commit("VHS Cover");
        doc.AddLayer(true);
        int[] before = Px.Get(doc.Composite());
        doc.MergeDown();
        Assert.Single(doc.Layers);
        Assert.Null(doc.Active.Settings.EffectStack);
        Assert.Equal(before, Px.Get(doc.Composite()));
        doc.Undo();
        Assert.NotNull(doc.Layers[0].Settings.EffectStack);
    }

    [AvaloniaFact]
    public void MenuLoadsEditsAndRemovesVhsWithoutChangingArtwork()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        var original = Pixels(doc.W, doc.H);
        Px.Set(doc.Active.Bmp, original);
        doc.Touch();
        doc.Commit("Fixture");
        int oldHistory = doc.HI;
        try
        {
            var command = window.FindControl<MenuItem>("LayerEffectStackMenu")!;
            Assert.NotNull(command.Icon);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog = WaitForWindow(window, "Layer Effect Stack");
            Click(dialog, "Load VHS Cover");
            PumpUntil(() => dialog.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Preview ready"));
            Assert.Null(doc.Active.Settings.EffectStack);
            Assert.Equal(oldHistory, doc.HI);

            Click(dialog, "Apply");
            PumpUntil(() => doc.Active.Settings.EffectStack != null);
            Assert.Equal(oldHistory + 1, doc.HI);
            Assert.Equal(original, Px.Get(doc.Active.Bmp));
            Assert.Equal("VHS Cover", doc.Active.Settings.EffectStack.Name);

            var edit = window.EditLayerEffectStack();
            dialog = WaitForWindow(window, "Layer Effect Stack");
            dialog.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 2;
            Click(dialog, "Move Up");
            Click(dialog, "Edit Parameters");
            var parameters = WaitForWindow(dialog, "Film Grain");
            parameters.GetVisualDescendants().OfType<Slider>().First().Value = 47;
            Dispatcher.UIThread.RunJobs();
            Click(parameters, "OK");
            PumpUntil(() => dialog.OwnedWindows.Count() == 0 &&
                dialog.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, "Apply") && button.IsEnabled));
            Click(dialog, "Toggle Effect");
            Click(dialog, "Apply");
            PumpUntil(() => edit.IsCompleted);
            edit.GetAwaiter().GetResult();
            var grain = doc.Active.Settings.EffectStack.Steps[1];
            Assert.Equal("Film Grain", grain.Effect);
            Assert.Equal(47, grain.Values[0]);
            Assert.False(grain.Enabled);
            Assert.Equal(original, Px.Get(doc.Active.Bmp));

            doc.Undo();
            Assert.Equal("Film Grain", doc.Active.Settings.EffectStack.Steps[2].Effect);
            doc.Undo();
            Assert.Null(doc.Active.Settings.EffectStack);
            doc.Redo();
            Assert.Equal("VHS Cover", doc.Active.Settings.EffectStack.Name);

            var cancel = window.EditLayerEffectStack();
            dialog = WaitForWindow(window, "Layer Effect Stack");
            Click(dialog, "Remove");
            Click(dialog, "Cancel");
            PumpUntil(() => cancel.IsCompleted);
            cancel.GetAwaiter().GetResult();
            Assert.Equal(3, doc.Active.Settings.EffectStack.Steps.Length);
            Assert.Equal(oldHistory + 1, doc.HI);

            window.RemoveLayerEffect();
            Assert.Null(doc.Active.Settings.EffectStack);
            Assert.Equal(original, Px.Get(doc.Active.Bmp));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (window.IsVisible)
            {
                doc.MarkSaved();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
    }

    private static int[] Pixels(int width, int height) => Enumerable.Range(0, width * height)
        .Select(i => unchecked((int)0xFF000000) | ((i * 17 & 255) << 16) |
            ((i * 23 & 255) << 8) | (i * 11 & 255)).ToArray();

    private static Window WaitForWindow(Window owner, string title)
    {
        PumpUntil(() => owner.OwnedWindows.Any(dialog => dialog.Title == title));
        var window = owner.OwnedWindows.Single(dialog => dialog.Title == title);
        window.CaptureRenderedFrame().Dispose();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Click(Window dialog, string label) => dialog.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void PumpUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(12))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(condition(), "Timed out waiting for the effect stack.");
    }
}
