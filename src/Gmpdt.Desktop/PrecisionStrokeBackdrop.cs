// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone;

/// <summary>A single gesture's bounded canvas sample grid, not document data.
/// The immutable project identity covers all stable layer/mask/blend changes.</summary>
internal sealed class PrecisionStrokeBackdrop
{
    private readonly HighDepthProject project;
    private readonly HighDepthProject.Layer[] layers;
    private readonly int width, height;
    private readonly HighDepthPng.CompositePixelState[] samples;
    private bool ready;

    internal const int MaxWidth = 760, MaxHeight = 510;

    // A clipped top layer belongs to the previous base, so it cannot be
    // evaluated independently. Require at least two lower layers to amortize the cache.
    internal static bool CanReuse(HighDepthProject project, int activeIndex) =>
        activeIndex >= 2 && activeIndex == project.Count - 1 && !project[activeIndex].Clipped;

    internal PrecisionStrokeBackdrop(HighDepthProject project, int width, int height)
    {
        if (width is < 1 or > MaxWidth || height is < 1 or > MaxHeight)
            throw new ArgumentOutOfRangeException(nameof(width), "Backdrop dimensions exceed the preview grid.");
        this.project = project;
        this.width = width;
        this.height = height;
        layers = project.PreviewLayers(project.Count - 1, null);
        samples = new HighDepthPng.CompositePixelState[width * height];
    }

    internal bool Matches(HighDepthProject current, int w, int h) =>
        ReferenceEquals(project, current) && width == w && height == h;

    internal (ushort R, ushort G, ushort B, ushort A) Pixel(int x, int y, int sx, int sy,
        ReadOnlySpan<HighDepthProject.Layer> top)
    {
        int offset = y * width + x;
        if (!ready)
            samples[offset] = HighDepthPng.AccumulateCompositeAt(layers.AsSpan(0, layers.Length - 1),
                sx, sy, project.LinearLight);
        return HighDepthPng.AccumulateCompositeAt(top, sx, sy, project.LinearLight, samples[offset])
            .Finish(project.LinearLight);
    }

    internal void FinishFirstFrame() => ready = true;
}
