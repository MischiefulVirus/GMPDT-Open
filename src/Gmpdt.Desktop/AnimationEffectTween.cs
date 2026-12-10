// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

internal enum EffectTweenEasing { Linear, SmoothStep }

internal sealed record EffectTweenSettings(
    string Effect, double Start, double End, EffectTweenEasing Easing, int Count, int Delay)
{
    // Only deterministic built-ins with a vetted first scalar parameter. All other
    // parameters (including CRT's seed) remain fixed at their defaults throughout.
    internal static readonly string[] Supported =
        { "Chromatic Aberration", "Radial Chromatic Aberration", "CRT Signal Damage" };

    internal static Effect Resolve(string name)
    {
        if (!Supported.Contains(name, StringComparer.Ordinal))
            throw new InvalidDataException("This effect is not supported by animation keyframes.");
        var effect = Fx.FindEffect(name);
        if (effect?.PluginEffectId != null || effect?.Ps is not { Length: > 0 } ||
            effect.Ps[0].Choices != null || effect.Ps[0].Color)
            throw new InvalidDataException("The animated effect is not available.");
        return effect;
    }

    internal Effect Validate()
    {
        var effect = Resolve(Effect);
        if (!Fx.IsValidParameter(effect.Ps[0], Start) || !Fx.IsValidParameter(effect.Ps[0], End) ||
            !Enum.IsDefined(Easing) || Count is < 2 or > AnimationTimeline.MaxFrames ||
            Delay is < AnimationTimeline.MinimumDelay or > AnimationTimeline.MaximumDelay)
            throw new InvalidDataException("Invalid effect keyframes, frame count, or duration.");
        return effect;
    }

    internal double ValueAt(double t, bool integer)
    {
        t = Math.Clamp(t, 0, 1);
        if (Easing == EffectTweenEasing.SmoothStep) t = t * t * (3 - 2 * t);
        double value = (1 - t) * Start + t * End;
        return integer ? Math.Round(value, MidpointRounding.AwayFromZero) : value;
    }
}

internal sealed record EffectTweenSource(int[] Pixels, int Width, int Height, byte[] OriginalPng = null)
{
    internal static EffectTweenSource Capture(SD.Bitmap input) =>
        new(Px.Get(input), input.Width, input.Height);

    internal static EffectTweenSource Restore(byte[] png)
    {
        using var stream = new MemoryStream(png, writable: false);
        using var source = new SD.Bitmap(stream);
        return new EffectTweenSource(Px.Get(source), source.Width, source.Height, png);
    }

    internal byte[] Encode()
    {
        if (OriginalPng != null) return OriginalPng;
        using var bitmap = Px.Make(Width, Height);
        Px.Set(bitmap, Pixels);
        using var stream = new MemoryStream();
        bitmap.Save(stream, SDI.ImageFormat.Png);
        return stream.ToArray();
    }

    internal SD.Bitmap Render(EffectTweenSettings settings, Effect effect, double position, CancellationToken token)
    {
        var parameters = effect.Ps.Select(p => p.Def).ToArray();
        parameters[0] = settings.ValueAt(position, effect.Ps[0].Int);
        // Never pass the retained source to an effect that might use it as scratch.
        int[] result = Fx.RenderEffect(effect, (int[])Pixels.Clone(), Width, Height, parameters, null, token);
        token.ThrowIfCancellationRequested();
        var frame = Px.Make(Width, Height);
        try { Px.Set(frame, result); return frame; }
        catch { frame.Dispose(); throw; }
    }
}

internal sealed record EffectTweenSegment(EffectTweenSettings Settings, byte[] SourcePng);

public sealed partial class AnimationTimeline
{
    internal const int MaximumTweenSourceBytes = 72 * 1024 * 1024;

    private void DetachTween(EffectTweenSegment segment)
    {
        if (segment == null) return;
        for (int i = 0; i < Count; i++)
            if (ReferenceEquals(frames[i].Tween, segment))
                frames[i] = frames[i] with { Tween = null, TweenIndex = 0 };
    }

    internal static AnimationTimeline RenderTween(
        EffectTweenSource source, EffectTweenSettings settings, CancellationToken token)
    {
        var effect = settings.Validate();
        ValidateCanvas(source.Width, source.Height, settings.Count);
        token.ThrowIfCancellationRequested();
        byte[] png = source.Encode();
        if (png.Length > MaximumTweenSourceBytes) throw new InvalidOperationException("The effect animation source is too large.");
        var tween = new EffectTweenSegment(settings, png);
        var staged = new AnimationTimeline();
        try
        {
            for (int index = 0; index < settings.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                double position = index / (double)(settings.Count - 1);
                var frame = source.Render(settings, effect, position, token);
                staged.frames.Add(NewFrame(frame, settings.Delay) with { Tween = tween, TweenIndex = index });
            }
            return staged;
        }
        catch
        {
            staged.Dispose();
            throw;
        }
    }

    internal (int Start, EffectTweenSegment Segment)? EditableTweenAt(int index)
    {
        if (index < 0 || index >= Count) return null;
        var frame = frames[index];
        if (frame.Tween is not { } segment) return null;
        int start = index - frame.TweenIndex;
        if (start < 0 || start + segment.Settings.Count > Count) return null;
        for (int i = 0; i < segment.Settings.Count; i++)
        {
            if (!ReferenceEquals(frames[start + i].Tween, segment) || frames[start + i].TweenIndex != i)
                return null;
        }
        return (start, segment);
    }

    internal int MaximumTweenFrames(int width, int height, int replacing = 0)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw new InvalidOperationException($"Timeline frames are limited to {MaxSide} pixels per side.");
        if (Count > 0 && frames[0].Image.Size != new SD.Size(width, height))
            throw new InvalidOperationException("The source must match the current timeline canvas size.");
        return Math.Max(0, (int)Math.Min(MaxFrames, MaximumPixels / ((long)width * height)) - Count + replacing);
    }

    internal int CommitTween(AnimationTimeline staged, EffectTweenSegment replacing)
    {
        ArgumentNullException.ThrowIfNull(staged);
        if (staged.Count < 2 || staged.EditableTweenAt(0) is null)
            throw new ArgumentException("The generated keyframes are incomplete.", nameof(staged));
        int start = Count;
        int removing = 0;
        if (replacing != null)
        {
            start = frames.FindIndex(frame => ReferenceEquals(frame.Tween, replacing));
            var editable = EditableTweenAt(start);
            if (!editable.HasValue || editable.Value.Start != start ||
                !ReferenceEquals(editable.Value.Segment, replacing))
                throw new InvalidOperationException("These keyframes no longer form an editable range.");
            removing = replacing.Settings.Count;
        }

        var size = staged.frames[0].Image.Size;
        if (staged.Count > MaximumTweenFrames(size.Width, size.Height, removing))
            throw new InvalidOperationException("Not enough timeline space for these frames.");
        long sources = staged.frames[0].Tween.SourcePng.Length;
        for (int i = 0; i < Count; i++)
            if ((i < start || i >= start + removing) && frames[i].TweenIndex == 0 &&
                EditableTweenAt(i) is { } existing)
                sources += existing.Segment.SourcePng.Length;
        if (sources > MaximumCelBytes)
            throw new InvalidOperationException("The project contains too much effect animation source data.");

        frames.EnsureCapacity(Count - removing + staged.Count);
        for (int i = 0; i < removing; i++) frames[start + i].Image.Dispose();
        frames.RemoveRange(start, removing);
        frames.InsertRange(start, staged.frames);
        staged.frames.Clear();
        IsModified = true;
        return start;
    }
}
