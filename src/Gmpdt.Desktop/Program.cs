// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;

namespace PaintClone
{
    internal static class Program
    {
        internal static UiRendererPlan RendererPlan { get; private set; }

        [STAThread]
        public static int Main(string[] args)
        {
            var plan = UiRendererPlan.FromEnvironment();
            if (plan.StartupIssue(Environment.GetEnvironmentVariable("DISPLAY"),
                                  Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) is { } error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
            if (plan.InvalidPreference)
                Console.Error.WriteLine("Unknown GMPDT_UI_RENDERER. Expected auto, gpu, or software. Using auto.");
            if (plan.ReplacedNativeWayland)
                Console.Error.WriteLine("Using X11/XWayland for explicitly requested software UI rendering.");
            return BuildAvaloniaApp(plan).StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(UiRendererPlan.FromEnvironment());

        private static AppBuilder BuildAvaloniaApp(UiRendererPlan plan)
        {
            RendererPlan = plan;
            var app = AppBuilder.Configure<App>();
            if (plan.WindowSystem == UiWindowSystem.Wayland)
                app.UseWayland().UseSkia().UseHarfBuzz();
            else
                app.UsePlatformDetect();

            if (plan.WindowSystem == UiWindowSystem.Win32)
                app.With(new Win32PlatformOptions { RenderingMode = plan.WindowsModes() });
            else if (plan.WindowSystem == UiWindowSystem.X11)
                app.With(new X11PlatformOptions { RenderingMode = plan.X11Modes() });
            return app.WithInterFont().LogToTrace();
        }
    }
}
