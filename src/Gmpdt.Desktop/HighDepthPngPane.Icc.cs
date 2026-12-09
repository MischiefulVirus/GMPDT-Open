// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private readonly Button precisionIccConversionButton = new() { Content = "Convert ICC to sRGB…" };
    private CancellationTokenSource? precisionIccConversion;
    private Window? precisionIccDialog;

    private void AttachPrecisionIccConversion(Panel commands)
    {
        AutomationProperties.SetName(precisionIccConversionButton, "Convert embedded RGB ICC to sRGB");
        ToolTip.SetTip(precisionIccConversionButton,
            "Convert all 16-bit layers from the project's embedded RGB ICC profile. Untagged images cannot be converted here.");
        precisionIccConversionButton.Click += async (_, _) => await ShowPrecisionIccConversionAsync();
        DetachedFromVisualTree += (_, _) => CancelPrecisionIccConversion();
        commands.Children.Add(precisionIccConversionButton);
    }

    private void RefreshPrecisionIccConversion(bool ready)
    {
        precisionIccConversionButton.IsEnabled = ready && Png is { HasProfile: true, IsGrayscale: false };
    }

    private void CancelPrecisionIccConversion(bool invalidate = false)
    {
        var work = precisionIccConversion;
        var dialog = precisionIccDialog;
        if (invalidate)
        {
            precisionIccConversion = null;
            precisionIccDialog = null;
        }
        work?.Cancel();
        if (dialog?.IsVisible == true) dialog.Close();
    }

    internal async Task ShowPrecisionIccConversionAsync()
    {
        if (closed || IsBusy || precisionIccConversion != null || project is not { } original ||
            Png is not { HasProfile: true, IsGrayscale: false } || !owner.IsVisible ||
            !this.IsAttachedToVisualTree()) return;

        int layerIndex = activeLayer;
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var apply = new Button { Content = "Convert", IsDefault = false, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var messages = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(messages, "Precision ICC conversion status");
        var dialog = new Window
        {
            Title = "Convert embedded RGB ICC to sRGB", Width = 450, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = "This converts the stored 16-bit RGB values on every layer, including hidden layers and pixels outside the selection. Layer alpha and masks are unchanged. The composited image can look different after conversion.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = "Uses the embedded RGB ICC profile. This is not profile assignment or HDR tone mapping. You can undo the whole conversion in one step.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    messages,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8, Children = { cancel, apply },
                    },
                },
            },
        };

        bool CurrentTarget() => !closed && !token.IsCancellationRequested &&
            ReferenceEquals(precisionIccConversion, cancellation) && ReferenceEquals(project, original) &&
            activeLayer == layerIndex && this.IsAttachedToVisualTree() && dialog.IsVisible;

        bool committed = false;
        bool failed = false;
        Task? worker = null;
        // Closing (including Escape and the window chrome) signals cancellation immediately.
        dialog.Closed += (_, _) => cancellation.Cancel();
        cancel.Click += (_, _) => dialog.Close();
        apply.Click += (_, _) =>
        {
            if (worker != null || !CurrentTarget()) return;
            apply.IsEnabled = false;
            messages.Text = "Converting all layers…";
            worker = ConvertAsync();
        };

        precisionIccConversion = cancellation;
        precisionIccDialog = dialog;
        try
        {
            SetBusy(true);
            await dialog.ShowDialog(owner);
        }
        finally
        {
            cancellation.Cancel();
            try
            {
                // A close does not tear down the token while native code may still be
                // winding down. The owner stays busy until this task has left the transform.
                if (worker != null) await worker;
            }
            finally
            {
                if (ReferenceEquals(precisionIccConversion, cancellation))
                {
                    precisionIccConversion = null;
                    precisionIccDialog = null;
                    if (!closed)
                    {
                        if (!committed && !failed && worker != null && ReferenceEquals(project, original))
                            status.Text = "ICC conversion canceled. No pixels changed.";
                        SetBusy(false);
                    }
                }
            }
        }

        async Task ConvertAsync()
        {
            // Yield for immediate Cancel and to render progress before queuing the
            // immutable full-project operation. No precision or raster state enters the worker.
            await Task.Yield();
            HighDepthProject result;
            try
            {
                result = await Task.Run(() => original.ConvertEmbeddedRgbIccToSrgb(token), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (IsFileError(error) || error is InvalidOperationException)
            {
                ReportFailure(error.Message);
                return;
            }

            if (!CurrentTarget()) return;
            // TrimHistory counts current, saved and previous projects by shared tile
            // identity. An oversized three-revision case must not commit without Undo.
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            long bytes = result.CountNewTileBytes(seen) + (savedProject?.CountNewTileBytes(seen) ?? 0) +
                original.CountNewTileBytes(seen);
            if (bytes > MaxHistoryPixelBytes)
            {
                ReportFailure("The converted result would exceed the undo memory limit. Save this project as a new copy and retry.");
                return;
            }
            // Same geometry: do not reset the selected layer, viewport, active selection,
            // mask-edit target, or saved precision project.
            CommitEdit(result, layerIndex, "Converted all layers from their embedded RGB ICC profile to sRGB.");
            committed = true;
            dialog.Close();
        }

        void ReportFailure(string description)
        {
            if (!CurrentTarget()) return;
            failed = true;
            messages.Text = "Conversion not applied. " + description;
            status.Text = messages.Text;
            cancel.Content = "Close";
        }
    }
}
