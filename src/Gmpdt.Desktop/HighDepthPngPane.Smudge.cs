// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using Avalonia.Controls;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private const string SmudgeMode = "Smudge";
    private HighDepthPng.SmudgeStroke? smudgeStroke;
    private NumericUpDown smudgePickup = null!;
    private Control smudgePickupControl = null!;
    private bool SmudgeModeActive => Equals(mode.SelectedItem, SmudgeMode);

    private Control CreateSmudgePickupControl()
    {
        smudgePickup = Number("Precision smudge pickup percent", 0, 100, 65, .1m, "0.#####");
        ToolTip.SetTip(smudgePickup, "How quickly visible paint under the brush replaces its carried color. Set to zero to disable smudging.");
        smudgePickupControl = Labeled("Pickup %", smudgePickup);
        smudgePickupControl.IsVisible = false;
        return smudgePickupControl;
    }

    private void RefreshSmudgeControls(bool pixelControls)
    {
        smudgePickupControl.IsVisible = SmudgeModeActive && Png != null && !EditingMask;
        smudgePickupControl.IsEnabled = pixelControls;
    }

    private bool BeginSmudge(HighDepthPng image, ushort opacity, double width)
    {
        ushort pickup = (ushort)Math.Round((smudgePickup.Value ?? 65) * ushort.MaxValue / 100);
        if (pickup == 0) return false;
        smudgeStroke = new HighDepthPng.SmudgeStroke(image, opacity, width, pickup, activeSelection, MakePaintStrokeStyle());
        return true;
    }
}
