// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EffectComputeContextTests
{
    [Fact]
    public void AuthorizationIsLocalToSynchronousWorkerAndRestoresAfterNestedUse()
    {
        Assert.False(EffectComputeContext.IsBackgroundEffect);
        bool childObserved = true;
        using (EffectComputeContext.BeginBackgroundEffect())
        {
            Assert.True(EffectComputeContext.IsBackgroundEffect);
            using (EffectComputeContext.BeginBackgroundEffect())
                Assert.True(EffectComputeContext.IsBackgroundEffect);
            var thread = new Thread(() => childObserved = EffectComputeContext.IsBackgroundEffect);
            thread.Start();
            thread.Join();
            Assert.False(childObserved);
            Assert.Throws<InvalidOperationException>((Action)(() =>
            {
                using var scope = EffectComputeContext.BeginBackgroundEffect();
                throw new InvalidOperationException("Interrupted effect");
            }));
            Assert.True(EffectComputeContext.IsBackgroundEffect);
        }
        Assert.False(EffectComputeContext.IsBackgroundEffect);
    }

    [Fact]
    public void DiagnosticsSayGpuOnlyAfterAReportedGpuCompletionAndRespectOptOut()
    {
        var telemetry = new EffectComputeTelemetry();
        Assert.Contains("No eligible effect", telemetry.Describe(null));
        telemetry.RecordCpu("Surface Blur", "Driver not available.");
        Assert.Contains("CPU path", telemetry.Describe("auto"));
        Assert.DoesNotContain("Vulkan GPU", telemetry.Describe("auto"));
        telemetry.RecordGpu("Surface Blur", "Test hardware");
        Assert.Contains("Vulkan GPU (Test hardware)", telemetry.Describe("AUTO"));
        Assert.Contains("disabled", telemetry.Describe("off"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("AUTO", true)]
    [InlineData("off", false)]
    [InlineData("unexpected", false)]
    public void BackendPreferenceFailsClosed(string? preference, bool expected) =>
        Assert.Equal(expected, EffectComputeContext.BackendAllowed(preference));
}
