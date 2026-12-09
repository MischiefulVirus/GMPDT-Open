// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private readonly Button previewPrecisionLevels = new() { Content = "Preview Levels…" };
    private readonly Button previewPrecisionBlur = new() { Content = "Preview Gaussian Blur…" };

    private void AttachPrecisionFilterPreviews(Panel commands)
    {
        AutomationProperties.SetName(previewPrecisionLevels, "Preview precision Levels");
        AutomationProperties.SetName(previewPrecisionBlur, "Preview precision Gaussian Blur");
        previewPrecisionLevels.Click += async (_, _) => await ShowPrecisionFilterPreviewAsync(PrecisionFilterKind.Levels);
        previewPrecisionBlur.Click += async (_, _) => await ShowPrecisionFilterPreviewAsync(PrecisionFilterKind.GaussianBlur);
        commands.Children.Add(previewPrecisionLevels);
        commands.Children.Add(previewPrecisionBlur);
    }

    private void RefreshPrecisionFilterPreviews(bool available)
    {
        previewPrecisionLevels.IsEnabled = previewPrecisionBlur.IsEnabled = available;
    }

    private sealed record FilterPreviewChoice(PrecisionFilterSettings Settings, int X, int Y);

    internal async Task ShowPrecisionFilterPreviewAsync(PrecisionFilterKind kind)
    {
        if (closed || IsBusy || EditingMask || project is not { } target || Png is not { } stored ||
            kind is not (PrecisionFilterKind.Levels or PrecisionFilterKind.GaussianBlur)) return;

        int layer = activeLayer;
        bool linear = target.LinearLight;
        var selected = activeSelection;
        var source = stored.Snapshot();
        Func<int, int, ushort>? coverage = selected == null ? null : selected.GetCoverage;

        bool TargetIsCurrent() => !closed && ReferenceEquals(project, target) &&
            activeLayer == layer && ReferenceEquals(activeSelection, selected);

        bool levels = kind == PrecisionFilterKind.Levels;
        int width = Math.Min(HighDepthPng.FilterPreviewMaxWidth, source.Width);
        int height = Math.Min(HighDepthPng.FilterPreviewMaxHeight, source.Height);
        var blackText = Field("Precision preview black", black.Value ?? 0);
        var whiteText = Field("Precision preview white", white.Value ?? 65535);
        var gammaText = Field("Precision preview gamma", gamma.Value ?? 1);
        var radiusText = Field("Precision preview radius", blurRadius.Value ?? 3);
        var xText = Field("Precision preview crop X", (source.Width - width) / 2);
        var yText = Field("Precision preview crop Y", (source.Height - height) / 2);
        var controls = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        if (levels)
        {
            controls.Children.Add(Labeled("Black", blackText));
            controls.Children.Add(Labeled("White", whiteText));
            controls.Children.Add(Labeled("Gamma", gammaText));
        }
        else controls.Children.Add(Labeled("Radius (px)", radiusText));
        controls.Children.Add(Labeled("Crop X", xText));
        controls.Children.Add(Labeled("Crop Y", yText));
        var statusLabel = new TextBlock { Text = "Preparing the source crop…", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(statusLabel, "Precision filter preview status");
        var picture = new Image { Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(picture, "Precision filter crop preview");
        var apply = new Button { Content = "Apply", IsDefault = true, IsEnabled = false, MinWidth = 78 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 78 };
        var dialog = new Window
        {
            Title = levels ? "Preview 16-bit Levels" : "Preview 16-bit Gaussian Blur",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 10,
                Children =
                {
                    new TextBlock { TextWrapping = TextWrapping.Wrap, Text =
                        $"{width} × {height} original-pixel crop of the active layer, before masks or compositing. " +
                        "Only the display is 8-bit. Apply uses the full 16-bit layer." },
                    controls,
                    new Border { Height = Math.Max(60, height + 8), BorderThickness = new Thickness(1),
                        BorderBrush = Brushes.Gray, Background = Brushes.Black, Child = picture },
                    statusLabel,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                        HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, apply } },
                },
            },
        };

        bool visible = false, disposed = false, rendering = false;
        long version = 0;
        (FilterPreviewChoice Choice, long Version)? pending = null;
        FilterPreviewChoice? rendered = null;
        WriteableBitmap? bitmap = null;

        void ClearFrame()
        {
            picture.Source = null;
            bitmap?.Dispose();
            bitmap = null;
        }

        FilterPreviewChoice? ReadChoice()
        {
            if (!IntValue(xText.Text, 0, source.Width - width, out int x) ||
                !IntValue(yText.Text, 0, source.Height - height, out int y))
                return null;
            PrecisionFilterSettings settings;
            if (levels)
            {
                if (!IntValue(blackText.Text, 0, 65535, out int low) ||
                    !IntValue(whiteText.Text, 0, 65535, out int high) || low >= high ||
                    !decimal.TryParse(gammaText.Text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite |
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out decimal mid) ||
                    mid is < .1m or > 10m) return null;
                settings = PrecisionFilterSettings.Levels((ushort)low, (ushort)high, (double)mid);
            }
            else
            {
                if (!IntValue(radiusText.Text, 1, 16, out int radius)) return null;
                settings = PrecisionFilterSettings.Blur(radius);
            }
            return new FilterPreviewChoice(settings, x, y);
        }

        void Queue()
        {
            if (!visible || disposed || !TargetIsCurrent()) return;
            long next = ++version;
            pending = null;
            rendered = null;
            apply.IsEnabled = false;
            if (ReadChoice() is not { } choice)
            {
                ClearFrame();
                statusLabel.Text = levels
                    ? "Enter a black point below white, gamma 0.1–10, and crop coordinates within the image."
                    : "Enter a whole radius from 1–16 and crop coordinates within the image.";
                return;
            }
            pending = (choice, next);
            statusLabel.Text = "Updating the source-pixel preview…";
            if (!rendering) _ = PumpAsync();
        }

        async Task PumpAsync()
        {
            rendering = true;
            try
            {
                // One worker and just its latest successor. Old edits cannot
                // publish stale frames even when the bounded Gaussian is in flight.
                while (!disposed && pending is { } request)
                {
                    pending = null;
                    try
                    {
                        int[] display = await Task.Run(() =>
                        {
                            var crop = source.RenderPrecisionFilterCrop(request.Choice.X, request.Choice.Y, width, height,
                                request.Choice.Settings, linear, coverage);
                            var pixels = new int[width * height];
                            for (int y = 0, i = 0; y < height; y++)
                                for (int x = 0; x < width; x++, i++)
                                {
                                    var p = crop.Pixel(x, y);
                                    pixels[i] = ((p.A >> 8) << 24) | ((p.R >> 8) << 16) | ((p.G >> 8) << 8) | (p.B >> 8);
                                }
                            return pixels;
                        });
                        if (disposed || request.Version != version || !TargetIsCurrent()) continue;
                        var frame = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
                            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                        try
                        {
                            using var locked = frame.Lock();
                            for (int y = 0; y < height; y++)
                                Marshal.Copy(display, y * width, IntPtr.Add(locked.Address, y * locked.RowBytes), width);
                        }
                        catch { frame.Dispose(); throw; }

                        var previous = bitmap;
                        bitmap = frame;
                        picture.Source = frame;
                        previous?.Dispose();
                        rendered = request.Choice;
                        apply.IsEnabled = true;
                        statusLabel.Text = selected == null ? "Preview ready." : "Preview ready · selection applied.";
                    }
                    catch (Exception error) when (error is ArgumentException or InvalidOperationException or AggregateException)
                    {
                        if (disposed || request.Version != version || !TargetIsCurrent()) continue;
                        ClearFrame();
                        statusLabel.Text = "Preview unavailable: " + error.GetBaseException().Message;
                    }
                }
            }
            finally { rendering = false; }
        }

        foreach (var field in new[] { blackText, whiteText, gammaText, radiusText, xText, yText })
            field.TextChanged += (_, _) => Queue();
        dialog.Opened += (_, _) => { visible = true; Queue(); };
        dialog.Closed += (_, _) => { disposed = true; pending = null; ClearFrame(); };
        apply.Click += (_, _) =>
        {
            if (apply.IsEnabled && TargetIsCurrent() && ReadChoice() is { } current && rendered == current)
                dialog.Close(current);
        };
        cancel.Click += (_, _) => dialog.Close();

        FilterPreviewChoice? chosen;
        SetBusy(true);
        try { chosen = await dialog.ShowDialog<FilterPreviewChoice?>(owner); }
        finally
        {
            disposed = true;
            pending = null;
            ClearFrame();
            if (!closed) SetBusy(false);
        }
        if (chosen == null || !TargetIsCurrent()) return;
        if (levels)
        {
            black.Value = chosen.Settings.Black;
            white.Value = chosen.Settings.White;
            gamma.Value = (decimal)chosen.Settings.Gamma;
        }
        else blurRadius.Value = chosen.Settings.Radius;
        await Edit(image =>
        {
            if (!ReferenceEquals(image, stored)) return image;
            // Apply only the full frozen source. Preview crops and their
            // screen pixels never feed this path, even for selected edits.
            var adjusted = chosen.Settings.Evaluate(source, linear, coverage);
            return ReferenceEquals(adjusted, source) ? image : adjusted;
        }, levels ? "Adjusted Levels in 16-bit sample space." : "Applied Gaussian Blur in 16-bit sample space.",
            supportsSelection: true);

        static TextBox Field(string name, decimal value)
        {
            var control = new TextBox { Text = value.ToString("0.#####", CultureInfo.CurrentCulture), Width = 82, MaxLength = 20 };
            AutomationProperties.SetName(control, name);
            return control;
        }

        static bool IntValue(string? text, int minimum, int maximum, out int value) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out value) && value >= minimum && value <= maximum;
    }
}
