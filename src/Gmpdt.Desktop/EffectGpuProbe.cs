// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;

namespace PaintClone;

/// <summary>Opt-in test of the production compute backend, independent of document pixels and the UI renderer.</summary>
internal static class EffectGpuProbe
{
    internal static string Run(CancellationToken token) =>
        Run(Environment.GetEnvironmentVariable("GMPDT_GPU_EFFECTS"), Dispatch, token);

    internal static string Run(string preference,
        Func<int[], CancellationToken, (int[] Pixels, VulkanBlurReport Report)> dispatch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!EffectComputeContext.BackendAllowed(preference))
            return "GPU effects are disabled. No GPU test was run.";

        // Surface blur averages all three columns at the unrestricted threshold,
        // with repeated edge pixels. Alpha is deliberately different in each pixel.
        int[] source = [0x21000000, unchecked((int)0xc65ab424), unchecked((int)0x84000000)];
        (var pixels, var report) = dispatch(source, token);
        token.ThrowIfCancellationRequested();
        if (report.Route != VulkanBlurRoute.Hardware)
            return $"Hardware Vulkan compute was not verified: {report.Detail} Effects can use the CPU.";
        if (pixels is not { Length: 3 } || pixels[0] != 0x581e3c0c || pixels[1] != 0x791e3c0c ||
            pixels[2] != unchecked((int)0x9a1e3c0c))
            return "The Vulkan result did not match the expected pixels. Hardware compute was not verified.";
        return $"Verified Vulkan effect compute on {report.Detail}: all 3 sample pixels matched.";
    }

    private static (int[] Pixels, VulkanBlurReport Report) Dispatch(int[] source, CancellationToken token)
    {
        // Use the actual shader and selected adapter. This deliberately tiny diagnostic
        // bypasses normal workload-size routing, without changing its policy or last-effect telemetry.
        int[] result = VulkanBlurBackend.Shared.TryBlur(source, 3, 1, 3, 1, BlurKernel.Surface,
            out var report, threshold: 255, cancellationToken: token);
        return (result, report);
    }
}
