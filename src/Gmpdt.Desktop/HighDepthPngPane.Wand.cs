// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private const string PrecisionWandMode = "Magic wand";
    private bool PrecisionWandModeActive => Equals(mode.SelectedItem, PrecisionWandMode);
    private WrapPanel? precisionWandControls;
    private NumericUpDown? wandTolerance;
    private ComboBox? wandRange;
    private CancellationTokenSource? wandSearch;

    private Control CreatePrecisionWandControls()
    {
        wandTolerance = Number("Precision wand tolerance", 0, 65535, 0, 1, "0");
        wandTolerance.ParsingNumberStyle = NumberStyles.Integer;
        wandRange = new ComboBox { ItemsSource = new[] { "Contiguous", "All matching" }, SelectedIndex = 0 };
        AutomationProperties.SetName(wandRange, "Precision wand matching");
        ToolTip.SetTip(wandTolerance, "Maximum difference in any original 16-bit RGBA channel, including RGB beneath zero alpha.");
        ToolTip.SetTip(wandRange, "Contiguous selects one four-connected area. All matching can select disconnected pixels.");
        precisionWandControls = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, IsVisible = false };
        precisionWandControls.Children.Add(Labeled("Tolerance", wandTolerance));
        precisionWandControls.Children.Add(wandRange);
        ToolTip.SetTip(precisionWandControls, "Click to sample the active layer. Shift adds, Alt subtracts, Shift+Alt intersects. Esc cancels a search.");
        AddHandler(InputElement.KeyDownEvent, OnPrecisionWandKeyDown, RoutingStrategies.Tunnel);
        return precisionWandControls;
    }

    private void RefreshPrecisionWandControls()
    {
        if (precisionWandControls == null) return;
        precisionWandControls.IsVisible = !closed && Png != null && PrecisionWandModeActive && !EditingMask;
        precisionWandControls.IsEnabled = !closed && !IsBusy;
    }

    private async Task<bool> TryBeginPrecisionWandAsync(PointerPressedEventArgs e, HighDepthPng image)
    {
        if (!PrecisionWandModeActive || EditingMask) return false;
        e.Handled = true;
        if (closed || IsBusy || project is not { } basis || wandTolerance?.Value is not { } tolerance ||
            !TryCanvasPoint(e, image, out var point)) return true;

        int layerIndex = activeLayer;
        var prior = activeSelection;
        var operation = ((e.KeyModifiers & KeyModifiers.Shift) != 0, (e.KeyModifiers & KeyModifiers.Alt) != 0) switch
        {
            (true, true) => SelMode.Intersect,
            (true, false) => SelMode.Add,
            (false, true) => SelMode.Subtract,
            _ => SelMode.Replace,
        };
        int x = Math.Clamp((int)point.X, 0, image.Width - 1);
        int y = Math.Clamp((int)point.Y, 0, image.Height - 1);
        bool contiguous = wandRange?.SelectedIndex != 1;
        using var search = new CancellationTokenSource();
        var token = search.Token;
        wandSearch = search;
        Focus();
        e.PreventGestureRecognition();
        SetBusy(true);
        status.Text = "Matching the original 16-bit layer samples…";
        try
        {
            var result = await Task.Run(() =>
            {
                var next = image.SelectMatching(x, y, (ushort)tolerance, contiguous, token);
                if (operation != SelMode.Replace) next = PrecisionSelection.Combine(prior, next, operation);
                token.ThrowIfCancellationRequested();
                return next;
            }, token);
            if (!OwnsSearch() || token.IsCancellationRequested || !PrecisionWandModeActive ||
                !ReferenceEquals(activeSelection, prior)) return true;
            SetPrecisionSelection(result, image.Width, image.Height);
            status.Text = result.IsEmpty ? "The precision selection is empty." : "Updated the precision selection.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (OwnsSearch()) status.Text = "Precision wand canceled.";
        }
        catch (Exception error) when (IsFileError(error))
        {
            if (OwnsSearch()) status.Text = error.Message;
        }
        finally
        {
            if (ReferenceEquals(wandSearch, search))
            {
                wandSearch = null;
                if (!closed) SetBusy(false);
            }
        }
        return true;

        bool OwnsSearch() => !closed && ReferenceEquals(wandSearch, search) &&
            ReferenceEquals(project, basis) && activeLayer == layerIndex;
    }

    private void OnPrecisionWandKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None || e.Source is TextBox || wandSearch == null) return;
        e.Handled = true;
        CancelPrecisionWandSearch();
        status.Text = "Canceling the precision wand…";
    }

    private void CancelPrecisionWandSearch() => wandSearch?.Cancel();

    private void AbandonPrecisionWandSearch()
    {
        var search = wandSearch;
        wandSearch = null;
        search?.Cancel();
    }
}
