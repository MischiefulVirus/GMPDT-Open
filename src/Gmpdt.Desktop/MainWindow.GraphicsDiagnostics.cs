// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Interactivity;

namespace PaintClone;

public sealed partial class MainWindow
{
    private async void OnGraphicsDiagnostics(object sender, RoutedEventArgs e) =>
        await UiRendererDiagnostics.ShowAsync(this, () => EffectComputeTelemetry.Shared.Describe(
            Environment.GetEnvironmentVariable("GMPDT_GPU_EFFECTS")));
}
