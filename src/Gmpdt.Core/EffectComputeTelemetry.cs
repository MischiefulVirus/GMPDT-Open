// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading;

namespace PaintClone;

/// <summary>Process-local diagnostics; no image data, filesystem or persistence.</summary>
internal sealed class EffectComputeTelemetry
{
    internal static EffectComputeTelemetry Shared { get; } = new();
    private string? last;

    internal void RecordGpu(string effectName, string adapter) =>
        Volatile.Write(ref last, $"Last routed effect: {effectName} completed on Vulkan GPU ({adapter}).");

    internal void RecordCpu(string effectName, string reason) =>
        Volatile.Write(ref last, $"Last routed effect: {effectName} used the CPU path. {reason}");

    internal string Describe(string? preference)
    {
        if (!EffectComputeContext.BackendAllowed(preference))
            return "GPU effect compute is disabled. This does not change the UI renderer.";
        return Volatile.Read(ref last) ??
            "No eligible effect has run yet. Most small effects and live layer compositing use the CPU.";
    }
}
