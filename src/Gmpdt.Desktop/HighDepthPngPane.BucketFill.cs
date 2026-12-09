// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private const string BucketFillMode = "Bucket fill";
    private bool BucketFillModeActive => Equals(mode.SelectedItem, BucketFillMode);
    private WrapPanel? precisionBucketControls;
    private NumericUpDown? bucketTolerance, bucketAlpha;
    private ComboBox? bucketMode;

    private Control CreatePrecisionBucketControls()
    {
        bucketTolerance = Number("Precision bucket tolerance", 0, 65535, 0, 1, "0");
        bucketTolerance.ParsingNumberStyle = NumberStyles.Integer;
        bucketAlpha = Number("Precision bucket alpha", 0, 65535, 65535, 1, "0");
        bucketAlpha.ParsingNumberStyle = NumberStyles.Integer;
        bucketMode = new ComboBox
        {
            ItemsSource = new[]
            {
                new ComboBoxItem { Content = "Replace", Tag = HighDepthPng.FillMode.Replace },
                new ComboBoxItem { Content = "Source over", Tag = HighDepthPng.FillMode.SourceOver },
            },
            SelectedIndex = 0,
        };
        AutomationProperties.SetName(bucketMode, "Precision bucket blend");
        ToolTip.SetTip(bucketTolerance, "Maximum difference in any stored RGBA channel, from 0 to 65535.");
        ToolTip.SetTip(bucketAlpha, "The exact 16-bit alpha to write or composite, from 0 to 65535.");
        ToolTip.SetTip(bucketMode, "Replace sets RGBA. Source over composites over existing pixels.");
        precisionBucketControls = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, IsVisible = false };
        precisionBucketControls.Children.Add(Labeled("Tolerance", bucketTolerance));
        precisionBucketControls.Children.Add(Labeled("Fill alpha", bucketAlpha));
        precisionBucketControls.Children.Add(bucketMode);
        ToolTip.SetTip(precisionBucketControls, "Click a seed to fill its contiguous, four-connected region on the active precision layer.");
        return precisionBucketControls;
    }

    private void RefreshPrecisionBucketControls()
    {
        if (precisionBucketControls == null) return;
        precisionBucketControls.IsVisible = Png != null && BucketFillModeActive && !EditingMask;
        precisionBucketControls.IsEnabled = !closed && !IsBusy;
    }

    private async Task<bool> TryBeginPrecisionBucketFillAsync(PointerPressedEventArgs e, HighDepthPng image)
    {
        if (!BucketFillModeActive || EditingMask) return false;
        e.Handled = true;
        if (closed || IsBusy || !TryCanvasPoint(e, image, out var point)) return true;
        if (project?[activeLayer].Visible != true)
        {
            status.Text = "Show the selected layer before filling it.";
            return true;
        }
        if (!TryReadColor(ink.Text, out var rgb))
        {
            status.Text = "Use a 12-digit color, with four hex digits for each RGB channel.";
            return true;
        }
        if (bucketTolerance?.Value is not { } tolerance || bucketAlpha?.Value is not { } alpha) return true;
        var fillMode = bucketMode?.SelectedItem is ComboBoxItem { Tag: HighDepthPng.FillMode selected }
            ? selected : HighDepthPng.FillMode.Replace;
        var selection = activeSelection;
        int seedX = Math.Clamp((int)point.X, 0, image.Width - 1);
        int seedY = Math.Clamp((int)point.Y, 0, image.Height - 1);
        Focus();
        e.PreventGestureRecognition();
        await Edit(source => source.FloodFill(seedX, seedY, (rgb.R, rgb.G, rgb.B, (ushort)alpha),
            (ushort)tolerance, fillMode, selection), "Filled a contiguous region at 16-bit precision.",
            supportsSelection: true);
        if (!closed && Png is { } after && seedX < after.Width && seedY < after.Height) InspectPixel(seedX, seedY);
        return true;
    }
}
