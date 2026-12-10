using System;
using System.IO;
using System.Linq;
using Avalonia.Platform.Storage;
// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace PaintClone
{
    public sealed class App : Application
    {
        internal static void RestoreStartupPlugins(string[] args)
        {
            // Recovery must be decided before any user plugin can be loaded.
            bool disabled = args?.Contains("--no-plugins", StringComparer.OrdinalIgnoreCase) == true;
            CodecPluginRegistry.Default.StartupDisabled = disabled;
            PluginHost.Load(null, disabled, null);
        }

        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                // Only real desktop startup restores the per-user trusted plugin catalog.
                RestoreStartupPlugins(desktop.Args);
                var window = new MainWindow();
                desktop.MainWindow = window;
                if (desktop.Args?.Contains("--enable-mcp", StringComparer.OrdinalIgnoreCase) == true)
                    window.SetLocalMcpEnabled(true);
                window.PluginPathLauncher = async path =>
                {
                    if (Directory.Exists(path))
                        await window.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
                    else if (File.Exists(path))
                        await window.Launcher.LaunchFileInfoAsync(new FileInfo(path));
                };
                // The WinForms window registered its DragEnter/DragDrop handlers in the
                // constructor. The Avalonia window is created here, so install the local
                // file drop lane before the desktop lifetime opens the main window.
                window.EnableLocalFileDrop();
                // WinForms opens its startup arguments from the Shown handler. The
                // Avalonia window already exists here, so hand the classic lifetime
                // argument vector over for the same sequential startup intake.
                window.BeginStartupFileIntake(desktop.Args);
                // Install the Studio layout menu after the classic handoffs are wired, but
                // before the desktop lifetime shows the window.
                window.InitializeStudioLayout();
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
