// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class GpuEffectRoutingTests
{
    [Fact]
    public void ConservativeCutoversKeepSmallAndRollingBoxWorkOnCpu()
    {
        Assert.False(GpuEffects.IsGpuBlurWorkload(BlurKernel.Box, 4_000_000, 20));
        Assert.False(GpuEffects.IsGpuBlurWorkload(BlurKernel.Motion, 262_144, 35));
        Assert.False(GpuEffects.IsGpuBlurWorkload(BlurKernel.Motion, 1_048_576, 9));
        Assert.True(GpuEffects.IsGpuBlurWorkload(BlurKernel.Motion, 1_048_576, 10));
        Assert.False(GpuEffects.IsGpuBlurWorkload(BlurKernel.Surface, 65_535, 8));
        Assert.True(GpuEffects.IsGpuBlurWorkload(BlurKernel.Surface, 65_536, 7));
        Assert.True(GpuEffects.IsGpuBlurWorkload(BlurKernel.Surface, 262_144, 2));
    }

    [Fact]
    public void ScopedSurfaceUsesExpectedRouteAndMatchesUnscopedCpuExactly()
    {
        const int width = 512, height = 512, radius = 2, threshold = 20;
        var fixture = VulkanBlurBackendTests.Input(width, height, width)[..(width * height)];
        var effect = Fx.FindEffect("Surface Blur");
        var expected = effect.Run(fixture, width, height, [radius, threshold]);
        Assert.Null(GpuEffects.TryBlur(fixture, width, height, radius, BlurKernel.Surface, threshold));
        var requirement = Environment.GetEnvironmentVariable("GMPDT_EXPECT_VULKAN");
        if (requirement is not ("Hardware" or "SoftwareVulkan" or "Unavailable"))
            return; // Dedicated Vulkan lanes require and assert the actual route.
        using var scope = EffectComputeContext.BeginBackgroundEffect();
        var result = Fx.RenderEffect(effect, fixture, width, height, [radius, threshold], null,
            TestContext.Current.CancellationToken);
        Assert.Equal(expected, result);
        string status = EffectComputeTelemetry.Shared.Describe(null);
        if (requirement == "Hardware")
            Assert.Contains("completed on Vulkan GPU", status);
        else
        {
            Assert.Contains("used the CPU path", status);
            Assert.DoesNotContain("completed on Vulkan GPU", status);
        }
    }
}
