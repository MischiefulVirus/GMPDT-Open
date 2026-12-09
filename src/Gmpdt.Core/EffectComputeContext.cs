// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone;

/// <summary>
/// GPU effect dispatch is permitted only inside a synchronous section of a
/// background effect worker. Plain Fx calls, layer/live composite and the UI
/// render thread use the CPU. A scope must not be held across awaits.
/// </summary>
internal static class EffectComputeContext
{
    [ThreadStatic] private static Scope? current;

    internal static bool IsBackgroundEffect => current != null;

    internal static bool BackendAllowed(string? preference) =>
        preference == null || preference.Length == 0 ||
        string.Equals(preference, "auto", StringComparison.OrdinalIgnoreCase);

    internal static bool CanTryGpu =>
        IsBackgroundEffect && BackendAllowed(Environment.GetEnvironmentVariable("GMPDT_GPU_EFFECTS"));

    internal static IDisposable BeginBackgroundEffect() => current = new Scope(current);

    private sealed class Scope : IDisposable
    {
        private readonly Scope? previous;
        private readonly int thread = Environment.CurrentManagedThreadId;
        private bool disposed;

        internal Scope(Scope? previous) => this.previous = previous;

        public void Dispose()
        {
            if (disposed) return;
            if (thread != Environment.CurrentManagedThreadId || !ReferenceEquals(current, this))
                throw new InvalidOperationException("The GPU effect scope must be disposed in order on its worker thread.");
            current = previous;
            disposed = true;
        }
    }
}
