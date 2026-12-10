// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using PaintClone.Updater;

namespace PaintClone;

internal static class UiRendererDiagnostics
{
    internal static Task ShowAsync(Window owner, Func<string> effectStatus = null) =>
        CreateDialog(Program.RendererPlan, effectStatus?.Invoke()).ShowDialog(owner);

    internal static Window CreateDialog(UiRendererPlan plan, string effectStatus,
        Func<CancellationToken, Task<string>> runGpuTest = null)
    {
        var observed = new SelectableTextBlock { Text = "Checking the first rendered frame…", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(observed, "Observed UI renderer");
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true };
        var copy = new Button { Content = "Copy Diagnostic Report" };
        var testGpu = new Button { Content = "Test effect GPU", HorizontalAlignment = HorizontalAlignment.Left };
        var gpuTestStatus = new SelectableTextBlock { Text = "Not tested.", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(gpuTestStatus, "Effect GPU test result");
        var copyStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        AutomationProperties.SetName(copyStatus, "Diagnostic report copy status");
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { copy, close }
        };
        var grid = new Grid();
        grid.Children.Add(new RendererProbe(value => observed.Text = value)
        {
            Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false
        });
        grid.Children.Add(new StackPanel
        {
            Spacing = 10, Children =
            {
                new TextBlock { Text = "Interface rendering", FontWeight = FontWeight.SemiBold },
                new SelectableTextBlock
                {
                    Text = plan == null ? "Startup renderer settings were not captured."
                        : $"Preference: {plan.PreferenceLabel}\nConfigured path: {plan.ConfiguredPath}",
                    TextWrapping = TextWrapping.Wrap
                },
                observed,
                new TextBlock
                {
                    Text = "A graphics API can still use a software driver. This does not identify a physical GPU.",
                    TextWrapping = TextWrapping.Wrap
                },
                new TextBlock { Text = "Image-processing compute", FontWeight = FontWeight.SemiBold },
                new SelectableTextBlock
                {
                    Text = effectStatus ?? "Separate from interface rendering; each effect determines its own compute support.",
                    TextWrapping = TextWrapping.Wrap
                },
                testGpu,
                gpuTestStatus,
                new SelectableTextBlock { Text = PenInputPath(plan), TextWrapping = TextWrapping.Wrap },
                copyStatus,
                buttons
            }
        });
        var dialog = new Window
        {
            Title = "Graphics Diagnostics", Width = 520, MinWidth = 420,
            SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border { Padding = new Thickness(18), Child = grid }
        };
        CancellationTokenSource pending = null;
        dialog.Closed += (_, _) => pending?.Cancel();
        testGpu.Click += async (_, _) =>
        {
            if (pending != null) return;
            using var request = new CancellationTokenSource();
            pending = request;
            testGpu.IsEnabled = false;
            gpuTestStatus.Text = "Testing a few sample pixels...";
            try
            {
                var result = runGpuTest != null ? await runGpuTest(request.Token)
                    : await Task.Run(() => EffectGpuProbe.Run(request.Token), request.Token);
                if (!request.IsCancellationRequested) gpuTestStatus.Text = result;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) when (ex is InvalidOperationException or ExternalException
                or NotSupportedException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                if (!request.IsCancellationRequested) gpuTestStatus.Text = "The Vulkan test could not run. Hardware compute was not verified.";
            }
            finally
            {
                pending = null;
                if (!request.IsCancellationRequested) testGpu.IsEnabled = true;
            }
        };
        copy.Click += async (_, _) =>
        {
            copyStatus.IsVisible = true;
            if (dialog.Clipboard is not { } clipboard)
            {
                copyStatus.Text = "Clipboard unavailable.";
                return;
            }
            copy.IsEnabled = false;
            try
            {
                var build = InstalledUpdateBuild.TryRead(AppContext.BaseDirectory);
                await clipboard.SetTextAsync(BuildReport(plan, observed.Text, effectStatus, build, gpuTestStatus.Text));
                copyStatus.Text = "Copied. Nothing was sent.";
            }
            catch (Exception error) when (error is InvalidOperationException or
                NotSupportedException or System.Runtime.InteropServices.ExternalException)
            {
                copyStatus.Text = "Couldn’t copy the report.";
            }
            finally { copy.IsEnabled = true; }
        };
        close.Click += (_, _) => dialog.Close();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); }
        };
        return dialog;
    }

    internal static string BuildReport(UiRendererPlan plan, string observed, string effectStatus,
        InstalledUpdateBuild build, string gpuTest = null) => string.Join("\n", new[]
    {
        "GMPDT Graphics Diagnostics",
        $"Build: {build?.Tag ?? "development or unknown"}",
        $"Platform: {(OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "Other")} {RuntimeInformation.ProcessArchitecture}",
        $".NET: {Environment.Version}",
        $"Interface preference: {plan?.PreferenceLabel ?? "not captured"}",
        $"Configured path: {plan?.ConfiguredPath ?? "not captured"}",
        observed ?? "Observed frame: not available.",
        effectStatus ?? "Image-processing compute: not reported.",
        $"Effect GPU test: {gpuTest ?? "Not tested."}",
        PenInputPath(plan)
    });

    private static string PenInputPath(UiRendererPlan plan) => plan?.WindowSystem switch
    {
        UiWindowSystem.Win32 => "Pen input: Windows pen events can carry pressure. The GPU test does not test your tablet.",
        UiWindowSystem.X11 => "Pen input: X11 / XWayland can receive tablet pressure when the driver exposes it, even with software rendering.",
        UiWindowSystem.Wayland => "Pen input: native Wayland tablet pressure is not verified. If your stylus behaves like a mouse, relaunch with X11 / XWayland.",
        _ => "Pen input: the display backend was not identified. Tablet pressure was not tested."
    };

    private sealed class RendererProbe(Action<string> report) : Control
    {
        private int reported;

        public override void Render(DrawingContext context) =>
            context.Custom(new ProbeFrame(new Rect(Bounds.Size), this));

        private void Report(string value)
        {
            if (Interlocked.Exchange(ref reported, 1) == 0)
                Dispatcher.UIThread.Post(() => report(value), DispatcherPriority.Background);
        }

        private sealed class ProbeFrame(Rect bounds, RendererProbe owner) : ICustomDrawOperation
        {
            public Rect Bounds => bounds;
            public bool HitTest(Point point) => false;
            public bool Equals(ICustomDrawOperation other) => other is ProbeFrame probe &&
                ReferenceEquals(owner, probe.Owner) && Bounds == probe.Bounds;
            private RendererProbe Owner => owner;
            public void Dispose() { }

            public void Render(ImmediateDrawingContext context)
            {
                if (Volatile.Read(ref owner.reported) != 0) return;
                string value = "Observed frame: interface renderer not exposed.";
                if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is { } feature)
                {
                    try
                    {
                        using var lease = feature.Lease();
                        value = lease.GrContext is { } gpuContext
                            ? $"Observed frame: Skia graphics context ({gpuContext.Backend}); physical GPU not verified."
                            : "Observed frame: Skia software raster.";
                    }
                    catch (InvalidOperationException)
                    {
                        // A lost/disposed context is not proof of either software or hardware.
                    }
                }
                owner.Report(value);
            }
        }
    }
}
