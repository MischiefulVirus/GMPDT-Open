// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Raw;

namespace Gmpdt.UiTests;

internal static class SyntheticPenMove
{
    // Avalonia exposes intermediate samples to applications, but only the platform
    // can construct a coalesced event in the reference assembly. Keep that small
    // bit of platform simulation here; the application always uses the public API.
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly PropertyInfo Position = typeof(RawPointerPoint).GetProperty("Position", Instance)!;
    private static readonly PropertyInfo Pressure = typeof(RawPointerPoint).GetProperty("Pressure", Instance)!;
    private static readonly ConstructorInfo NativeMove = typeof(PointerEventArgs).GetConstructors(Instance).Single(ctor =>
        ctor.GetParameters() is { Length: 10 } p && p[8].ParameterType == typeof(Lazy<IReadOnlyList<RawPointerPoint>>));

    // Coordinates are relative to root. Avalonia appends current after previousPoints.
    internal static PointerEventArgs Coalesced(object source, IPointer pen, Visual root, Point current, ulong timestamp,
        PointerPointProperties properties, params (Point Position, float Pressure)[] previousPoints)
    {
        var previous = new Lazy<IReadOnlyList<RawPointerPoint>>(() =>
        {
            var samples = new RawPointerPoint[previousPoints.Length];
            for (int i = 0; i < samples.Length; i++)
            {
                object raw = default(RawPointerPoint);
                Position.SetValue(raw, previousPoints[i].Position);
                Pressure.SetValue(raw, previousPoints[i].Pressure);
                samples[i] = (RawPointerPoint)raw;
            }
            return samples;
        });
        return (PointerEventArgs)NativeMove.Invoke(new object[] { InputElement.PointerMovedEvent, source, pen, root,
            current, timestamp, properties, KeyModifiers.None, previous, null });
    }
}
