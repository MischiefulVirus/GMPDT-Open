// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using Avalonia.Threading;
using SD = System.Drawing;

namespace PaintClone;

internal sealed partial class BrushPresetRaster
{
    private readonly record struct StrokeReplaySample(SD.PointF Point, float Pressure, float Speed, float DwellMilliseconds = 0);

    internal const int InkDwellGrowthMilliseconds = 280;

    internal bool UsesInkDwell => CanPoolInk(preset) && recolor == null && automation == null;

    internal float InkDwellLimit => advanced.InkPool.DelayMilliseconds + InkDwellGrowthMilliseconds;

    internal static bool CanPoolInk(BrushPreset brush) =>
        brush is { Tip: null, Scatter: 0, WetMix: 0, DualColor: false } &&
        brush.Materials is not { Length: > 0 } && brush.ProceduralScript == null &&
        brush.Advanced is { InkPool.Strength: > 0, WetPigment: null, Outline: 0,
            NonOverlappingStipple: false, HueJitter: 0, Flow: >= 1 } advanced &&
        advanced.Passes is not { Length: > 0 };

    internal bool ApplyInkDwell(float milliseconds)
    {
        if (!UsesInkDwell || !started || !float.IsFinite(milliseconds)) return false;
        var options = advanced.InkPool;
        float phase = Math.Clamp((milliseconds - options.DelayMilliseconds) / InkDwellGrowthMilliseconds, 0, 1);
        if (phase <= 0) return false;
        float swell = options.Strength * phase * phase * (3 - 2 * phase);
        float pooledRadius = RadiusAt(traveled) * SizeAt(lastPressure, 0) * (1 + .55f * swell);
        float pooledOpacity = Math.Min(1, OpacityAt(lastPressure, 0) * (1 + .5f * swell));
        RecordStrokeSample(new StrokeReplaySample(default, 0, 0, milliseconds));
        // A pool is a growing stationary imprint of the existing round tip,
        // not extra input samples. No path advance, seeded jitter, or extra undo.
        PaintComponent(last, last, pooledRadius, 0, -1, pooledOpacity, pooledOpacity, null, 0, 0);
        return true;
    }

    private void RecordStrokeSample(StrokeReplaySample sample)
    {
        if (taperSamples == null) return;
        if (taperSamples.Count >= MaxTaperSamples || tiles.Count > MaxTaperTiles) taperSamples = null;
        else taperSamples.Add(sample);
    }
}

/// <summary>Advance the round-ink pool while the captured pointer is held, even when the OS emits no move events.</summary>
internal sealed class BrushDwellTimer
{
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(48) };
    private readonly float limit;
    private readonly Action<float> advance;
    private long since;
    private SD.PointF anchor;

    internal BrushDwellTimer(SD.PointF at, float limit, Action<float> advance)
    {
        this.limit = limit;
        this.advance = advance;
        anchor = at;
        since = Stopwatch.GetTimestamp();
        timer.Tick += Tick;
        timer.Start();
    }

    internal void Observe(SD.PointF at)
    {
        float dx = at.X - anchor.X, dy = at.Y - anchor.Y;
        // Ignore subpixel jitter; moving one image pixel starts a new dwell.
        if (dx * dx + dy * dy < 1) return;
        anchor = at;
        since = Stopwatch.GetTimestamp();
        if (!timer.IsEnabled) timer.Start();
    }

    internal void Stop() => timer.Stop();

    private void Tick(object sender, EventArgs args)
    {
        float elapsed = (float)Stopwatch.GetElapsedTime(since).TotalMilliseconds;
        advance(Math.Min(limit, elapsed));
        if (elapsed >= limit) timer.Stop();
    }
}
