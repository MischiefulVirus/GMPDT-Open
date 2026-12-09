// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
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

internal enum PrecisionPointOperation { Invert, Saturation, Exposure }

internal sealed partial class HighDepthPngPane
{
    private readonly Button precisionPointAdjustments = new() { Content = "Adjust 16-bit…" };

    private void AttachPrecisionPointAdjustments(Panel commands)
    {
        AutomationProperties.SetName(precisionPointAdjustments, "Adjust 16-bit colors");
        precisionPointAdjustments.Click += async (_, _) => await ShowPrecisionPointAdjustmentsAsync();
        commands.Children.Add(precisionPointAdjustments);
    }

    internal async Task ShowPrecisionPointAdjustmentsAsync()
    {
        if (closed || IsBusy || EditingMask || project is not { } target || Png is not { } source) return;
        bool linear = target.LinearLight && source.SupportsLinearExposure;
        int targetLayer = activeLayer;
        var selected = activeSelection;
        Func<int, int, ushort>? coverage = selected == null ? null : selected.GetCoverage;
        bool CurrentTarget() => !closed && ReferenceEquals(project, target) &&
            activeLayer == targetLayer && ReferenceEquals(activeSelection, selected);
        var picker = new ComboBox
        {
            ItemsSource = new[] { "Invert colors", "Saturation", "Exposure" },
            SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(picker, "Precision point adjustment");

        var amountLabel = new TextBlock();
        var amount = Number("Precision adjustment amount", 0, 200, 100, 1, "0.##");
        var amountRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children = { amountLabel, amount },
        };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var previewStatus = new TextBlock { Text = "Preparing preview…" };
        AutomationProperties.SetName(previewStatus, "Precision point preview status");
        var previewImage = new Image
        {
            Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(previewImage, "Precision point adjustment preview");
        var previewFrame = new Border
        {
            Height = HighDepthPng.PointPreviewMaxHeight + 8,
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray, Background = Brushes.Black,
            Child = previewImage,
        };
        var previewInfo = new TextBlock
        {
            Text = "Active layer only, before masks and compositing. The 8-bit display preview is not saved.",
            TextWrapping = TextWrapping.Wrap,
        };
        var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 78 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 78 };
        var dialog = new Window
        {
            Title = "Adjust 16-bit colors", Width = 450, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 10,
                Children =
                {
                    picker, amountRow, hint, previewInfo, previewFrame, previewStatus,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8, Children = { cancel, apply },
                    },
                },
            },
        };
        WriteableBitmap? displayed = null;
        void ClearPreview()
        {
            previewImage.Source = null;
            displayed?.Dispose();
            displayed = null;
        }

        using var previewSession = new PrecisionPointPreviewSession(source, linear, coverage, frame =>
        {
            if (!CurrentTarget() || !dialog.IsVisible) return;
            var bitmap = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            try
            {
                using var locked = bitmap.Lock();
                for (int y = 0; y < frame.Height; y++)
                    Marshal.Copy(frame.Pixels, y * frame.Width, IntPtr.Add(locked.Address, y * locked.RowBytes), frame.Width);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            var previous = displayed;
            displayed = bitmap;
            previewImage.Source = displayed;
            previous?.Dispose();
            previewStatus.Text = selected == null ? "Preview ready." : "Preview ready · selection applied.";
        }, error =>
        {
            if (!dialog.IsVisible || !CurrentTarget()) return;
            ClearPreview();
            previewStatus.Text = "Preview unavailable: " + error;
        });

        bool updating = false;
        void QueuePreview()
        {
            if (updating || !dialog.IsVisible || !CurrentTarget()) return;
            if (!apply.IsEnabled || picker.SelectedIndex < 0)
            {
                previewSession.Invalidate();
                ClearPreview();
                previewStatus.Text = "No preview for this adjustment.";
                return;
            }
            previewStatus.Text = "Updating preview…";
            previewSession.Queue((PrecisionPointOperation)picker.SelectedIndex, (double)(amount.Value ?? 0));
        }

        void Update()
        {
            updating = true;
            try
            {
                bool saturation = picker.SelectedIndex == (int)PrecisionPointOperation.Saturation;
                bool exposure = picker.SelectedIndex == (int)PrecisionPointOperation.Exposure;
                amountRow.IsVisible = saturation || exposure;
                bool supported = !saturation || !source.IsGrayscale;
                amount.IsEnabled = supported;
                apply.IsEnabled = supported;
                if (saturation)
                {
                    amount.Maximum = 200; amount.Minimum = 0; amount.Increment = 1; amount.Value = 100;
                    amountLabel.Text = "Saturation (%)";
                    hint.Text = supported
                        ? "0 removes color; 100 is neutral. This keeps the sampled hue and HSL lightness."
                        : "This layer is grayscale and does not have saturation to adjust.";
                }
                else if (exposure)
                {
                    amount.Minimum = -8; amount.Maximum = 8; amount.Increment = .25m; amount.Value = 0;
                    amountLabel.Text = "Exposure (stops)";
                    hint.Text = linear
                        ? "Each stop doubles or halves intensity after decoding linear sRGB. Alpha and the profile are unchanged."
                        : "Each stop doubles or halves the stored color samples. This does not convert the color profile or change alpha.";
                }
                else hint.Text = "Complements each visible color sample across the 16-bit range. Alpha and fully transparent source samples stay unchanged.";
            }
            finally { updating = false; }
            QueuePreview();
        }
        picker.SelectionChanged += (_, _) => Update();
        amount.ValueChanged += (_, _) => QueuePreview();
        dialog.Opened += (_, _) => QueuePreview();
        dialog.Closed += (_, _) =>
        {
            previewSession.Dispose();
            ClearPreview();
        };
        Update();
        apply.Click += (_, _) =>
        {
            if (apply.IsEnabled && picker.SelectedIndex >= 0)
                dialog.Close(new PointAdjustmentChoice((PrecisionPointOperation)picker.SelectedIndex, (double)(amount.Value ?? 0)));
        };
        cancel.Click += (_, _) => dialog.Close();

        PointAdjustmentChoice? choice;
        SetBusy(true);
        try { choice = await dialog.ShowDialog<PointAdjustmentChoice?>(owner); }
        finally
        {
            previewSession.Dispose();
            ClearPreview();
            if (!closed) SetBusy(false);
        }
        if (choice != null && CurrentTarget())
            await ApplyPrecisionPointAdjustment(choice.Operation, choice.Amount, linear, coverage);
    }

    // Typed entry point for UI and future precision-specific automation. Do not use
    // raster effect IDs or call this against an 8-bit Document or the preview.
    internal Task ApplyPrecisionPointAdjustmentAsync(PrecisionPointOperation operation, double amount,
        Func<int, int, ushort>? selection = null)
    {
        bool linear = project?.LinearLight == true && Png?.SupportsLinearExposure == true;
        if (selection == null && activeSelection is { } area) selection = area.GetCoverage;
        return ApplyPrecisionPointAdjustment(operation, amount, linear, selection);
    }

    private Task ApplyPrecisionPointAdjustment(PrecisionPointOperation operation, double amount, bool linear,
        Func<int, int, ushort>? selection)
    {
        string status = operation switch
        {
            PrecisionPointOperation.Invert => "Inverted 16-bit color samples.",
            PrecisionPointOperation.Saturation => "Adjusted 16-bit saturation.",
            PrecisionPointOperation.Exposure => "Adjusted 16-bit exposure.",
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        // Always evaluate from full stored source pixels. Preview frames and their
        // proxy live only inside the modal and cannot be used for Apply.
        return Edit(image => PrecisionPointPreviewSession.Evaluate(image, operation, amount, linear, selection),
            status, supportsSelection: true);
    }

    private sealed record PointAdjustmentChoice(PrecisionPointOperation Operation, double Amount);
}
