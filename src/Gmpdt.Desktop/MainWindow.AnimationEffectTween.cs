// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SD = System.Drawing;
using AvaloniaBitmap = Avalonia.Media.Imaging.Bitmap;

namespace PaintClone;

public sealed partial class MainWindow
{
    internal SD.Bitmap CaptureEffectAnimationSource()
    {
        if (doc == null || ActivePrecisionPane != null)
            throw new InvalidOperationException("Open an ordinary raster canvas or select a timeline frame.");
        FinishCanvasDraft();
        EndInteractions();
        CommitLayerOpacity();
        return doc.CopyExportComposite();
    }
}

internal sealed partial class AnimationTimelineWindow
{
    private bool openingEffectTween;

    private async Task AnimateEffectAsync()
    {
        if (openingEffectTween) return;
        openingEffectTween = true;
        try
        {
            StopPlayback();
            owner.SyncEditedAnimationCel();
            var selection = timeline.EditableTweenAt(list.SelectedIndex);
            var segment = selection?.Segment;
            EffectTweenSource source;
            string sourceLabel;
            if (segment != null)
            {
                source = await Task.Run(() => EffectTweenSource.Restore(segment.SourcePng));
                sourceLabel = "Original source saved with these keyframes";
            }
            else if (list.SelectedIndex >= 0)
            {
                source = EffectTweenSource.Capture(timeline[list.SelectedIndex].Image);
                sourceLabel = $"Selected timeline frame {list.SelectedIndex + 1}";
            }
            else
            {
                using var canvas = owner.CaptureEffectAnimationSource();
                source = EffectTweenSource.Capture(canvas);
                sourceLabel = "Active canvas composite";
            }
            if (!IsVisible || owner.AnimationOwnerClosed) return;
            int maximum = timeline.MaximumTweenFrames(source.Width, source.Height, segment?.Settings.Count ?? 0);
            if (maximum < 2) throw new InvalidOperationException("There is not enough room for two more frames.");
            var dialog = new EffectTweenDialog(source, sourceLabel, segment?.Settings, maximum, DelayValue);
            using var staged = await dialog.ShowDialog<AnimationTimeline>(this);
            if (staged != null && IsVisible && !owner.AnimationOwnerClosed)
            {
                var former = selection is { } selected
                    ? Enumerable.Range(selected.Start, selected.Segment.Settings.Count).Select(i => timeline[i].Id).ToArray()
                    : Array.Empty<Guid>();
                int first = timeline.CommitTween(staged, segment);
                foreach (Guid id in former) owner.DetachDeletedAnimationCel(id);
                RefreshList(first);
            }
        }
        catch (Exception error)
        {
            if (IsVisible && !owner.AnimationOwnerClosed) ShowError("Animate effect", error.Message);
        }
        finally { openingEffectTween = false; }
    }

    private sealed class EffectTweenDialog : Window
    {
        private readonly EffectTweenSource source;
        private readonly ComboBox effects;
        private readonly ComboBox easing;
        private readonly NumericUpDown start;
        private readonly NumericUpDown end;
        private readonly NumericUpDown count;
        private readonly NumericUpDown delay;
        private readonly TextBlock parameter;
        private readonly TextBlock position;
        private readonly TextBlock status;
        private readonly Image preview;
        private readonly Slider scrub;
        private readonly Button add;
        private readonly StackPanel options;
        private readonly DispatcherTimer debounce;
        private readonly CancellationTokenSource lifetime = new();
        private CancellationTokenSource previewCancellation;
        private bool changing, renderingPreview, previewPending, generating, closed;

        internal EffectTweenDialog(EffectTweenSource source, string sourceLabel, EffectTweenSettings existing, int maxFrames, int defaultDelay)
        {
            this.source = source;
            Title = existing == null ? "Animate effect" : "Edit effect keyframes";
            Width = 660;
            Height = 625;
            MinWidth = 530;
            MinHeight = 530;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            effects = new ComboBox { ItemsSource = EffectTweenSettings.Supported, SelectedItem = existing?.Effect ?? EffectTweenSettings.Supported[0], MinWidth = 240 };
            AutomationProperties.SetName(effects, "Animated effect");
            easing = new ComboBox { ItemsSource = new[] { "Linear", "Ease in and out" }, SelectedIndex = (int)(existing?.Easing ?? EffectTweenEasing.Linear) };
            AutomationProperties.SetName(easing, "Keyframe interpolation");
            start = Number("First keyframe");
            end = Number("Last keyframe");
            count = Number("Frames");
            count.Minimum = 2;
            count.Maximum = maxFrames;
            count.Value = existing?.Count ?? Math.Min(12, maxFrames);
            delay = Number("Frame duration (ms)");
            delay.Minimum = AnimationTimeline.MinimumDelay;
            delay.Maximum = AnimationTimeline.MaximumDelay;
            delay.Value = existing?.Delay ?? defaultDelay;
            delay.Increment = 10;

            parameter = new TextBlock();
            position = new TextBlock();
            status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            preview = new Image { Stretch = Stretch.Uniform };
            AutomationProperties.SetName(preview, "Effect animation preview");
            scrub = new Slider { Minimum = 0, Maximum = 100, Value = 50, SmallChange = 1, LargeChange = 10 };
            AutomationProperties.SetName(scrub, "Preview position");
            add = MakeButton(existing == null ? "Add frames" : "Update frames", () => _ = GenerateAsync());
            var cancel = MakeButton("Cancel", () => Close());
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { add, cancel } };
            options = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Source: " + sourceLabel, TextWrapping = TextWrapping.Wrap }, effects, parameter,
                    new WrapPanel
                    {
                        Children = { Field("Start", start), Field("End", end), Field("Frames", count),
                            Field("Duration (ms)", delay), Field("Easing", easing) }
                    },
                    new TextBlock { Text = "Scrub between the keyframes. The original artwork is not changed.", TextWrapping = TextWrapping.Wrap },
                    scrub, position,
                },
            };
            var panel = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(options, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            DockPanel.SetDock(status, Dock.Bottom);
            panel.Children.Add(options);
            panel.Children.Add(buttons);
            panel.Children.Add(status);
            panel.Children.Add(new Border { Child = preview, Margin = new Thickness(0, 8), Background = Brushes.Black });
            Content = panel;

            debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
            debounce.Tick += (_, _) => { debounce.Stop(); _ = RefreshPreviewAsync(); };
            SetEffect(existing);
            effects.SelectionChanged += (_, _) => SetEffect(null);
            start.ValueChanged += (_, _) => QueuePreview();
            end.ValueChanged += (_, _) => QueuePreview();
            count.ValueChanged += (_, _) => QueuePreview();
            delay.ValueChanged += (_, _) => QueuePreview();
            easing.SelectionChanged += (_, _) => QueuePreview();
            scrub.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) QueuePreview(); };
            Opened += (_, _) => QueuePreview();
            Closed += (_, _) =>
            {
                closed = true;
                debounce.Stop();
                lifetime.Cancel();
                lifetime.Dispose();
                previewCancellation?.Cancel();
                (preview.Source as AvaloniaBitmap)?.Dispose();
                preview.Source = null;
            };
        }

        private static NumericUpDown Number(string name)
        {
            var number = new NumericUpDown { Width = 92, FormatString = "0", ClipValueToMinMax = true };
            AutomationProperties.SetName(number, name);
            return number;
        }

        private static Control Field(string label, Control value) => new StackPanel
        {
            Margin = new Thickness(0, 0, 8, 3),
            Children = { new TextBlock { Text = label }, value },
        };

        private void SetEffect(EffectTweenSettings existing)
        {
            if (effects.SelectedItem is not string name) return;
            changing = true;
            try
            {
                var p = EffectTweenSettings.Resolve(name).Ps[0];
                parameter.Text = $"Keyframes: {p.Name}. Other parameters stay at their defaults.";
                foreach (var number in new[] { start, end })
                {
                    number.Minimum = (decimal)p.Min;
                    number.Maximum = (decimal)p.Max;
                    number.Increment = p.Int ? 1 : .25m;
                    number.FormatString = p.Int ? "0" : "0.##";
                }
                start.Value = (decimal)(existing?.Start ?? Math.Clamp(0, p.Min, p.Max));
                end.Value = (decimal)(existing?.End ?? p.Def);
            }
            finally { changing = false; }
            QueuePreview();
        }

        private EffectTweenSettings Read() => new((string)effects.SelectedItem,
            (double)(start.Value ?? EndpointFallback(start)), (double)(end.Value ?? EndpointFallback(end)),
            (EffectTweenEasing)easing.SelectedIndex, (int)(count.Value ?? count.Minimum), (int)(delay.Value ?? delay.Minimum));

        private static decimal EndpointFallback(NumericUpDown n) => Math.Max(n.Minimum, 0);

        private void QueuePreview()
        {
            if (changing || generating || closed || !IsVisible) return;
            previewPending = true;
            previewCancellation?.Cancel();
            debounce.Stop();
            debounce.Start();
        }

        private async Task RefreshPreviewAsync()
        {
            if (closed || generating || renderingPreview || !previewPending) return;
            previewPending = false;
            renderingPreview = true;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            previewCancellation = cancellation;
            try
            {
                var settings = Read();
                var fx = settings.Validate();
                int index = (int)Math.Round(scrub.Value / 100 * (settings.Count - 1));
                double at = index / (double)(settings.Count - 1);
                position.Text = $"Frame {index + 1}/{settings.Count}: {settings.ValueAt(at, fx.Ps[0].Int):0.##}";
                using var image = await Task.Run(() => RenderSmall(settings, fx, at, cancellation.Token), cancellation.Token);
                if (closed || cancellation.IsCancellationRequested) return;
                var old = preview.Source as AvaloniaBitmap;
                preview.Source = ToAvalonia(image);
                old?.Dispose();
                status.Text = "";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { if (!closed) status.Text = error.Message; }
            finally
            {
                previewCancellation = null;
                renderingPreview = false;
                if (previewPending && !closed && !generating) QueuePreview();
            }
        }

        private SD.Bitmap RenderSmall(EffectTweenSettings settings, Effect fx, double at, CancellationToken token)
        {
            using var full = source.Render(settings, fx, at, token);
            double scale = Math.Min(1, 640d / Math.Max(full.Width, full.Height));
            var size = new SD.Size(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)));
            return CanvasViewport.Sample(full, new SD.Rectangle(0, 0, full.Width, full.Height), size);
        }

        private async Task GenerateAsync()
        {
            if (closed || generating) return;
            generating = true;
            previewCancellation?.Cancel();
            debounce.Stop();
            add.IsEnabled = options.IsEnabled = false;
            status.Text = "Generating frames…";
            try
            {
                var settings = Read();
                var token = lifetime.Token;
                var staging = await Task.Run(() => AnimationTimeline.RenderTween(source, settings, token), token);
                if (token.IsCancellationRequested || closed) staging.Dispose();
                else Close(staging);
            }
            catch (OperationCanceledException) when (closed) { }
            catch (Exception error) { if (!closed) status.Text = error.Message; }
            finally
            {
                generating = false;
                if (!closed) add.IsEnabled = options.IsEnabled = true;
            }
        }
    }
}
