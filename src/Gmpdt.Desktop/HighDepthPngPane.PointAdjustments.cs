// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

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
                    picker, amountRow, hint,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8, Children = { cancel, apply },
                    },
                },
            },
        };
        void Update()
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
        picker.SelectionChanged += (_, _) => Update();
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
        finally { if (!closed) SetBusy(false); }
        if (choice != null && !closed && ReferenceEquals(project, target))
            await ApplyPrecisionPointAdjustmentAsync(choice.Operation, choice.Amount);
    }

    // Typed entry point for UI and future precision-specific automation. Do not use
    // raster effect IDs or call this against an 8-bit Document or the preview.
    internal Task ApplyPrecisionPointAdjustmentAsync(PrecisionPointOperation operation, double amount,
        Func<int, int, ushort>? selection = null)
    {
        bool linear = project?.LinearLight == true && Png?.SupportsLinearExposure == true;
        if (selection == null && activeSelection is { } area) selection = area.GetCoverage;
        return operation switch
        {
            PrecisionPointOperation.Invert => Edit(image => image.WithInvertedColors(selection), "Inverted 16-bit color samples.", supportsSelection: true),
            PrecisionPointOperation.Saturation => Edit(image => image.WithSaturation(amount, selection), "Adjusted 16-bit saturation.", supportsSelection: true),
            PrecisionPointOperation.Exposure => Edit(image => image.WithExposure(amount, linear, selection), "Adjusted 16-bit exposure.", supportsSelection: true),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    private sealed record PointAdjustmentChoice(PrecisionPointOperation Operation, double Amount);
}
