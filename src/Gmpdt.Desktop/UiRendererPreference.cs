// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;

namespace PaintClone;

internal enum UiRendererPreference { Auto, PreferGpu, Software }
internal enum UiWindowSystem { Win32, X11, Wayland, Other }

/// <summary>Startup policy for Avalonia presentation, not image-processing compute.</summary>
internal sealed record UiRendererPlan(UiRendererPreference Preference, UiWindowSystem WindowSystem,
    bool ReplacedNativeWayland, bool InvalidPreference)
{
    internal static UiRendererPlan Resolve(bool windows, bool linux, string backend, string renderer)
    {
        var requested = renderer?.Trim();
        var preference = requested?.ToLowerInvariant() switch
        {
            "gpu" => UiRendererPreference.PreferGpu,
            "software" => UiRendererPreference.Software,
            _ => UiRendererPreference.Auto
        };
        bool invalid = !string.IsNullOrEmpty(requested) &&
            !string.Equals(requested, "auto", StringComparison.OrdinalIgnoreCase) &&
            preference == UiRendererPreference.Auto;
        bool wayland = linux && string.Equals(backend, "wayland", StringComparison.OrdinalIgnoreCase);
        bool replacedWayland = wayland && preference == UiRendererPreference.Software;
        var effective = windows ? UiWindowSystem.Win32
            : wayland && !replacedWayland ? UiWindowSystem.Wayland
            : linux ? UiWindowSystem.X11
            : UiWindowSystem.Other;
        return new(preference, effective, replacedWayland, invalid);
    }

    internal static UiRendererPlan FromEnvironment() => Resolve(
        OperatingSystem.IsWindows(), OperatingSystem.IsLinux(),
        Environment.GetEnvironmentVariable("GMPDT_BACKEND"),
        Environment.GetEnvironmentVariable("GMPDT_UI_RENDERER"));

    internal string StartupIssue(string xDisplay, string waylandDisplay)
    {
        if (WindowSystem == UiWindowSystem.Wayland && string.IsNullOrWhiteSpace(waylandDisplay))
            return "GMPDT_BACKEND=wayland requires a Wayland session. Unset it to use the default backend.";
        if (ReplacedNativeWayland && string.IsNullOrWhiteSpace(xDisplay))
            return "GMPDT_UI_RENDERER=software needs X11/XWayland on Linux. Start an XWayland session or remove the renderer override.";
        return null;
    }

    internal Win32RenderingMode[] WindowsModes() => Preference switch
    {
        UiRendererPreference.Software => new[] { Win32RenderingMode.Software },
        UiRendererPreference.PreferGpu => new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software },
        _ => new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Software }
    };

    internal X11RenderingMode[] X11Modes() => Preference switch
    {
        UiRendererPreference.Software => new[] { X11RenderingMode.Software },
        UiRendererPreference.PreferGpu => new[] { X11RenderingMode.Glx, X11RenderingMode.Egl, X11RenderingMode.Software },
        _ => new[] { X11RenderingMode.Glx, X11RenderingMode.Software }
    };

    internal string PreferenceLabel => Preference switch
    {
        UiRendererPreference.PreferGpu => "Prefer GPU",
        UiRendererPreference.Software => "Software only",
        _ => "Automatic"
    };

    internal string ConfiguredPath => WindowSystem switch
    {
        UiWindowSystem.Win32 => "Win32: " + string.Join(" → ", WindowsModes()),
        UiWindowSystem.X11 => "X11 / XWayland: " + string.Join(" → ", X11Modes()) +
            (ReplacedNativeWayland ? " (software override replaces native Wayland)" : ""),
        UiWindowSystem.Wayland => "Native Wayland (Avalonia EGL defaults; no explicit software selector)",
        _ => "Platform defaults (GMPDT renderer override not supported on this OS)"
    };
}
