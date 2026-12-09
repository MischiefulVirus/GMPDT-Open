// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;

namespace PaintClone
{
    internal enum BlurKernel { Gaussian, Box, Surface, Motion }

    // Unified Windows/Linux build: optional Vulkan for proven large effect workloads.
    internal sealed partial class GpuEffects : IDisposable
    {
        internal static bool IsGpuBlurWorkload(BlurKernel kernel, long pixelCount, int radius) => kernel switch
        {
            BlurKernel.Surface => radius >= 2 && (pixelCount >= 262_144 || (pixelCount >= 65_536 && radius >= 7)),
            BlurKernel.Motion => pixelCount >= 1_048_576 && radius >= 10,
            // Rolling CPU Box is insensitive to radius. Keep the reference
            // GPU Box kernel for parity CI, not for general routing.
            _ => false,
        };

        internal static int[] TryBlur(int[] pixels, int width, int height, int radius, BlurKernel kernel,
            float threshold = 0, int repetitions = 1, int[] offsets = null)
        {
            if (!EffectComputeContext.IsBackgroundEffect ||
                (kernel != BlurKernel.Surface && kernel != BlurKernel.Motion))
                return null;
            string effectName = kernel == BlurKernel.Surface ? "Surface Blur" : "Motion Blur";
            var telemetry = EffectComputeTelemetry.Shared;
            if (!EffectComputeContext.CanTryGpu)
            {
                telemetry.RecordCpu(effectName, "GPU effect compute is disabled.");
                return null;
            }
            if (pixels == null || width < 1 || height < 1 || (long)width * height != pixels.Length ||
                repetitions != 1 || (kernel == BlurKernel.Surface &&
                (!float.IsFinite(threshold) || threshold != MathF.Truncate(threshold) || threshold < 0 || threshold > 255)))
                return null;
            if (!IsGpuBlurWorkload(kernel, pixels.Length, radius))
            {
                telemetry.RecordCpu(effectName, "This workload is below the GPU threshold.");
                return null;
            }
            var result = VulkanBlurBackend.Shared.TryBlur(pixels, width, height, width, radius, kernel,
                out var report, (int)threshold, offsets, Fx.RenderCancellation);
            if (result != null && report.Route == VulkanBlurRoute.Hardware)
                telemetry.RecordGpu(effectName, report.Detail);
            else
                telemetry.RecordCpu(effectName, report.Detail);
            return result;
        }

        internal static int[] TryResizePremultiplied(int[] pixels, int sw, int sh, int dw, int dh) => null;

        internal static GradientSurface CreateGradientSurface(Bitmap bitmap, byte[] mask) => null;

        internal sealed class GradientSurface : IDisposable
        {
            internal bool TryRender(GradientParameters settings, Bitmap bitmap) => false;

            public void Dispose() { }
        }

        public void Dispose() { }
    }
}
