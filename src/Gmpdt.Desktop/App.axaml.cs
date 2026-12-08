// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace PaintClone
{
    public sealed class App : Application
    {
        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var window = new MainWindow();
                desktop.MainWindow = window;
                // WinForms opens its startup arguments from the Shown handler. The
                // Avalonia window already exists here, so hand the classic lifetime
                // argument vector over for the same sequential startup intake.
                window.BeginStartupFileIntake(desktop.Args);
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
