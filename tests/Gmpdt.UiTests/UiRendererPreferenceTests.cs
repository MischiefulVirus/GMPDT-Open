// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class UiRendererPreferenceTests
{
    [Fact]
    public void Win32ModesRetainOrderedSoftwareFallback()
    {
        var defaults = UiRendererPlan.Resolve(true, false, null, null);
        Assert.Equal(new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Software }, defaults.WindowsModes());
        var gpu = UiRendererPlan.Resolve(true, false, "wayland", " GPU ");
        Assert.Equal(UiWindowSystem.Win32, gpu.WindowSystem);
        Assert.Equal(new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software }, gpu.WindowsModes());
        Assert.Equal(new[] { Win32RenderingMode.Software }, UiRendererPlan.Resolve(true, false, null, "software").WindowsModes());
    }

    [Fact]
    public void LinuxRendererFallbackDoesNotChangeTheDefaultBackend()
    {
        var defaults = UiRendererPlan.Resolve(false, true, null, null);
        Assert.Equal(UiWindowSystem.X11, defaults.WindowSystem);
        Assert.Equal(new[] { X11RenderingMode.Glx, X11RenderingMode.Software }, defaults.X11Modes());
        var gpu = UiRendererPlan.Resolve(false, true, null, "gpu");
        Assert.Equal(new[] { X11RenderingMode.Glx, X11RenderingMode.Egl, X11RenderingMode.Software }, gpu.X11Modes());
    }

    [Fact]
    public void NativeWaylandSoftwareOverrideIsExplicit()
    {
        var wayland = UiRendererPlan.Resolve(false, true, "wayland", "gpu");
        Assert.Equal(UiWindowSystem.Wayland, wayland.WindowSystem);
        Assert.NotNull(wayland.StartupIssue(":0", null));
        Assert.Null(wayland.StartupIssue(null, "wayland-0"));

        var software = UiRendererPlan.Resolve(false, true, "wayland", "software");
        Assert.Equal(UiWindowSystem.X11, software.WindowSystem);
        Assert.True(software.ReplacedNativeWayland);
        Assert.Equal(new[] { X11RenderingMode.Software }, software.X11Modes());
        Assert.Contains("X11/XWayland", software.StartupIssue(null, "wayland-0"));
        Assert.Null(software.StartupIssue(":0", null));
    }

    [Fact]
    public void UnrecognizedPreferenceUsesAutoWithoutEchoingTheValue()
    {
        var plan = UiRendererPlan.Resolve(false, true, null, "unrecognized");
        Assert.True(plan.InvalidPreference);
        Assert.Equal(UiRendererPreference.Auto, plan.Preference);
        Assert.DoesNotContain("unrecognized", plan.ConfiguredPath);
    }

    [AvaloniaFact]
    public void DiagnosticsReportsAnActualSoftwareFrameDespiteGpuPreference()
    {
        var plan = UiRendererPlan.Resolve(false, true, null, "gpu");
        var dialog = UiRendererDiagnostics.CreateDialog(plan, "Image effects test status");
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            using var frame = dialog.CaptureRenderedFrame();
            Assert.NotNull(frame);
            Dispatcher.UIThread.RunJobs();
            var selectable = dialog.GetLogicalDescendants().OfType<SelectableTextBlock>().ToArray();
            Assert.Contains(selectable, control => control.Text.Contains("Preference: Prefer GPU"));
            Assert.Contains(selectable, control => control.Text == "Image effects test status");
            Assert.Equal("Observed frame: Skia software raster.", Assert.Single(selectable, control =>
                AutomationProperties.GetName(control) == "Observed UI renderer").Text);
        }
        finally { dialog.Close(); }
    }
}
