// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimationEffectTweenTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("gmpdt-tween-tests-");
    public void Dispose() => temp.Delete(recursive: true);
    private string FilePath(string filename) => Path.Combine(temp.FullName, filename);

    private static SD.Bitmap Artwork()
    {
        var bitmap = Px.Make(36, 24);
        Px.Set(bitmap, Enumerable.Range(0, 36 * 24).Select(i => (i % 36) switch
        {
            < 8 => unchecked((int)0xffff8272),
            < 16 => unchecked((int)0xff09cfeb),
            < 24 => unchecked((int)0xff9788ff),
            _ => unchecked((int)0xff263440),
        }).ToArray());
        return bitmap;
    }

    [AvaloniaFact]
    public void ProjectRetainsTwoKeyframesAndTheOriginalSourceForFurtherEdits()
    {
        var settings = new EffectTweenSettings("Chromatic Aberration", 0, 12, EffectTweenEasing.Linear, 5, 120);
        using var source = Artwork();
        var original = Px.Get(source);
        using var timeline = new AnimationTimeline();
        timeline.Add(source, 300); // unrelated frame must not be replaced
        using var staged = AnimationTimeline.RenderTween(EffectTweenSource.Capture(source), settings, default);
        Assert.Equal(1, timeline.CommitTween(staged, null));
        Assert.Equal(0, staged.Count);
        Assert.Equal(original, Px.Get(timeline[1].Image));
        Assert.NotEqual(original, Px.Get(timeline[5].Image));
        Assert.Equal(original, Px.Get(source));
        var effect = settings.Validate();
        using (var midpoint = EffectTweenSource.Capture(source).Render(settings, effect, .5, default))
            Assert.Equal(Px.Get(midpoint), Px.Get(timeline[3].Image));
        Assert.Equal(3, (settings with { End = 20, Easing = EffectTweenEasing.SmoothStep }).ValueAt(.25, true));

        string projectPath = FilePath("editable-keyframes.gmpanim");
        AnimationTimeline.SaveProject(projectPath, timeline);
        using var loaded = AnimationTimeline.LoadProject(projectPath);
        var clip = loaded.EditableTweenAt(3).Value;
        Assert.Equal(1, clip.Start);
        Assert.Equal(settings, clip.Segment.Settings);
        var savedSource = EffectTweenSource.Restore(clip.Segment.SourcePng);
        Assert.Equal(original, savedSource.Pixels);
        Assert.Equal(Px.Get(timeline[5].Image), Px.Get(loaded[5].Image));

        using var replacement = AnimationTimeline.RenderTween(savedSource,
            settings with { End = 7, Count = 3, Delay = 200 }, default);
        Assert.Equal(1, loaded.CommitTween(replacement, clip.Segment));
        Assert.Equal(4, loaded.Count);
        Assert.Equal(300, loaded[0].Delay);
        Assert.Equal(200, loaded[3].Delay);
        Assert.NotEqual(Px.Get(timeline[5].Image), Px.Get(loaded[3].Image));

        string outApng = FilePath("effect.png"), outGif = FilePath("effect.gif");
        AnimationTimeline.ExportApng(outApng, loaded);
        AnimationTimeline.ExportGif(outGif, loaded);
        using var decoded = new AnimationTimeline();
        using var gif = new AnimationTimeline();
        Assert.Equal(4, AnimationTimeline.ImportApng(outApng, decoded));
        Assert.Equal(4, AnimationTimeline.ImportGif(outGif, gif));
        Assert.Equal(Px.Get(loaded[3].Image), Px.Get(decoded[3].Image));
        Assert.Equal(200, decoded[3].Delay);
    }

    [AvaloniaFact]
    public void CancelledOrInvalidTweenDoesNotAlterTimelineAndFixedSeedRepeats()
    {
        using var artwork = Artwork();
        var input = EffectTweenSource.Capture(artwork);
        var range = new EffectTweenSettings("CRT Signal Damage", 1, 16, EffectTweenEasing.SmoothStep, 4, 100);
        using var timeline = new AnimationTimeline();
        timeline.Add(artwork);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AnimationTimeline.RenderTween(input, range, new CancellationToken(canceled: true)));
        Assert.Throws<InvalidDataException>(() =>
            AnimationTimeline.RenderTween(input, range with { End = double.NaN }, default));
        Assert.Throws<InvalidDataException>(() =>
            AnimationTimeline.RenderTween(input, range with { Effect = "Film Grain" }, default));
        Assert.Equal(1, timeline.Count);
        using var first = AnimationTimeline.RenderTween(input, range, default);
        using var second = AnimationTimeline.RenderTween(input, range, default);
        Assert.Equal(Px.Get(first[2].Image), Px.Get(second[2].Image));

        timeline.CommitTween(first, null);
        Assert.NotNull(timeline.EditableTweenAt(2));
        timeline.Replace(2, artwork);
        Assert.Null(timeline.EditableTweenAt(1));
        Assert.Null(timeline.EditableTweenAt(3));
    }

    [AvaloniaFact]
    public async Task TimelineDialogCreatesPreviewsAndReopensExistingKeyframes()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            using var input = Artwork();
            window.AnimationFrames.Add(input);
            window.ShowAnimationTimeline();
            var timelineWindow = Assert.Single(window.OwnedWindows);
            Click(timelineWindow, "Animate effect…");
            var dialog = Assert.Single(timelineWindow.OwnedWindows);
            var endKey = dialog.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Last keyframe");
            var image = dialog.GetLogicalDescendants().OfType<Image>().Single();
            endKey.Value = 11;
            await WaitFor(() => image.Source != null);
            Click(dialog, "Add frames");
            await WaitFor(() => window.AnimationFrames.Count == 13);
            Assert.Equal(0, window.AnimationFrames.EditableTweenAt(1).Value.Segment.Settings.Start);
            Assert.Equal(11, window.AnimationFrames.EditableTweenAt(1).Value.Segment.Settings.End);
            Click(timelineWindow, "Animate effect…");
            await WaitFor(() => timelineWindow.OwnedWindows.Count() == 1);
            var reopened = Assert.Single(timelineWindow.OwnedWindows);
            Assert.Equal("Edit effect keyframes", reopened.Title);
            var endAgain = reopened.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Last keyframe");
            Assert.Equal(11m, endAgain.Value);
            Click(reopened, "Cancel");
            Assert.Equal(13, window.AnimationFrames.Count);
            window.AnimationFrames.MarkSaved();
        }
        finally
        {
            window.CloseAnimationTimeline();
            window.Close();
        }
    }

    private static void Click(Window window, string caption) =>
        window.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, caption))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitFor(Func<bool> condition)
    {
        var stop = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < stop) await Task.Delay(20);
        Assert.True(condition(), "The effect animation dialog did not reach the expected state.");
    }
}
