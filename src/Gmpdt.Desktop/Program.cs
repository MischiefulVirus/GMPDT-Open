// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;

namespace PaintClone
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (NativeWayland && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
            {
                Console.Error.WriteLine("GMPDT_BACKEND=wayland requires a Wayland session. Unset it to use the default backend.");
                return 1;
            }
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        private static bool NativeWayland => OperatingSystem.IsLinux() &&
            string.Equals(Environment.GetEnvironmentVariable("GMPDT_BACKEND"), "wayland", StringComparison.OrdinalIgnoreCase);

        public static AppBuilder BuildAvaloniaApp()
        {
            var app = AppBuilder.Configure<App>();
            return (NativeWayland ? app.UseWayland().UseSkia().UseHarfBuzz() : app.UsePlatformDetect()).WithInterFont().LogToTrace();
        }
    }
}
