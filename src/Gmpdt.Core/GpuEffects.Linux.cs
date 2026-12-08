// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;

namespace PaintClone
{
    internal enum BlurKernel { Gaussian, Box, Surface, Motion }

    // Linux build: no Direct3D. Every entry point returns null so the CPU implementations run.
    internal sealed partial class GpuEffects : IDisposable
    {
        internal static int[] TryBlur(int[] pixels, int width, int height, int radius, BlurKernel kernel,
            float threshold = 0, int repetitions = 1, int[] offsets = null) => null;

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
