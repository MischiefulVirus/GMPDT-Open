// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading.Tasks;

namespace PaintClone;

/// <summary>One in-flight preview and one replaceable pending preview per dialog.
/// Queue/Invalidate/Dispose run on the UI synchronization context. Render uses
/// only an immutable 16-bit input and a bounded preview proxy, not a view bitmap.</summary>
internal sealed class PrecisionPointPreviewSession : IDisposable
{
    internal sealed record Frame(int Width, int Height, int[] Pixels);
    private sealed record Request(long Version, PrecisionPointOperation Operation, double Amount);

    private readonly HighDepthPng source;
    private readonly bool linearExposure;
    private readonly Func<int, int, ushort>? selection;
    private readonly Action<Frame> publish;
    private readonly Action<string> reportError;
    private HighDepthPng? proxy; // Used only by the single in-flight worker.
    private Request? pending;
    private long version;
    private bool running, closed;

    internal PrecisionPointPreviewSession(HighDepthPng source, bool linearExposure, Func<int, int, ushort>? selection,
        Action<Frame> publish, Action<string> reportError)
    {
        this.source = source;
        this.linearExposure = linearExposure;
        this.selection = selection;
        this.publish = publish;
        this.reportError = reportError;
    }

    internal void Queue(PrecisionPointOperation operation, double amount)
    {
        if (closed) return;
        pending = new Request(++version, operation, amount);
        if (!running) _ = PumpAsync();
    }

    internal void Invalidate()
    {
        pending = null;
        version++;
    }

    public void Dispose()
    {
        closed = true;
        Invalidate();
    }

    private async Task PumpAsync()
    {
        running = true;
        try
        {
            while (!closed && pending is { } next)
            {
                pending = null;
                Frame frame;
                try { frame = await Task.Run(() => Render(next)); }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    if (!closed && next.Version == version) reportError(ex.Message);
                    continue;
                }
                // A late frame cannot replace a newer requested state, and no
                // completed job can reattach a bitmap after cancellation/closure.
                if (!closed && next.Version == version) publish(frame);
            }
        }
        finally { running = false; }
    }

    private Frame Render(Request request)
    {
        var input = proxy ??= source.CreatePointPreviewProxy();
        Func<int, int, ushort>? sampledSelection = selection == null ? null : (x, y) => selection(
            HighDepthPng.PointPreviewCoordinate(x, source.Width, input.Width),
            HighDepthPng.PointPreviewCoordinate(y, source.Height, input.Height));
        var adjusted = Evaluate(input, request.Operation, request.Amount, linearExposure, sampledSelection);
        var pixels = new int[adjusted.Width * adjusted.Height];
        for (int y = 0, i = 0; y < adjusted.Height; y++)
            for (int x = 0; x < adjusted.Width; x++, i++)
            {
                var p = adjusted.Pixel(x, y);
                pixels[i] = ((p.A >> 8) << 24) | ((p.R >> 8) << 16) | ((p.G >> 8) << 8) | (p.B >> 8);
            }
        return new Frame(adjusted.Width, adjusted.Height, pixels);
    }

    // Shared point math for the bounded preview and real, full-resolution edits.
    internal static HighDepthPng Evaluate(HighDepthPng input, PrecisionPointOperation operation, double amount,
        bool linear, Func<int, int, ushort>? coverage) => operation switch
    {
        PrecisionPointOperation.Invert => input.WithInvertedColors(coverage),
        PrecisionPointOperation.Saturation => input.WithSaturation(amount, coverage),
        PrecisionPointOperation.Exposure => input.WithExposure(amount, linear, coverage),
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };
}
