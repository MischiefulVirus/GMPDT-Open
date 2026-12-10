// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using PaintClone.Updater;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class UpdateUiTests
{
    [Fact]
    public void Startup_Check_Defaults_On_And_Persists_Explicit_Changes()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-updates-ui-test-" + Guid.NewGuid().ToString("N"));
        string state = Path.Combine(folder, "update-startup.txt");
        try
        {
            Assert.True(UpdateStartupPreference.Load(state));
            UpdateStartupPreference.Save(state, false);
            Assert.False(UpdateStartupPreference.Load(state));
            Assert.Single(Directory.GetFiles(folder));
            UpdateStartupPreference.Save(state, true);
            Assert.True(UpdateStartupPreference.Load(state));
            File.WriteAllText(state, "0garbage");
            Assert.True(UpdateStartupPreference.Load(state));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    [AvaloniaFact]
    public async Task Startup_Check_Actually_Runs_While_Recovery_Dialog_Is_Open()
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var window = new MainWindow
        {
            ResolveInstalledUpdateBuild = () => new InstalledUpdateBuild(new string('a', 40), "linux-x64"),
            FetchUpdateRelease = (_, _) =>
            {
                calls++;
                signal.TrySetResult();
                return Task.FromResult<UpdateRelease>(null);
            }
        };
        var recovery = new Window { Title = "Recovery prompt", Width = 180, Height = 80 };
        window.CheckUpdatesAtStartup = true;
        try
        {
            window.Show();
            _ = recovery.ShowDialog(window);
            await signal.Task.WaitAsync(TimeSpan.FromSeconds(6), TestContext.Current.CancellationToken);
            Assert.Equal(1, calls);
            Assert.StartsWith("No newer release", window.LastUpdateCheckStatus);
            Assert.Same(recovery, Assert.Single(window.OwnedWindows));
        }
        finally
        {
            recovery.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Startup_Opt_Out_Does_Not_Call_The_Network()
    {
        int calls = 0;
        var window = new MainWindow
        {
            ResolveInstalledUpdateBuild = () => new InstalledUpdateBuild(new string('a', 40), "linux-x64"),
            FetchUpdateRelease = (_, _) => { calls++; return Task.FromResult<UpdateRelease>(null); },
        };
        window.CheckUpdatesAtStartup = false;
        try
        {
            window.Show();
            await Task.Delay(TimeSpan.FromMilliseconds(1200), TestContext.Current.CancellationToken);
            Assert.Equal(0, calls);
            Assert.Equal("Startup checks off", window.LastUpdateCheckStatus);
            var settings = OpenUpdateSettings(window);
            Assert.True(UpdateControl<Button>(settings, "CheckForUpdates").IsEnabled);
            settings.Close();
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Manual_Check_Remains_Available_With_Startup_Off_And_Offers_Official_Download_On_Dev_Build()
    {
        var window = new MainWindow
        {
            CheckUpdatesAtStartup = false,
            ResolveInstalledUpdateBuild = () => null,
        };
        try
        {
            window.Show();
            var settings = OpenUpdateSettings(window);
            var startup = UpdateControl<CheckBox>(settings, "CheckUpdatesAtStartup");
            var manual = UpdateControl<Button>(settings, "CheckForUpdates");
            Assert.False(startup.IsChecked);
            Assert.True(manual.IsEnabled);
            manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(settings.OwnedWindows);
            Assert.Equal("GMPDT updates", dialog.Title);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t =>
                t.Text?.Contains("isn’t an official portable package", StringComparison.Ordinal) == true);
            ClickButton(dialog, "Close");
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(settings.OwnedWindows);
            Assert.Same(settings, Assert.Single(window.OwnedWindows));
            Assert.True(manual.IsEnabled);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Settings_Checkbox_Toggles_And_Persists_The_Startup_Preference()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-update-settings-test-");
        string previous = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", folder.FullName);
        var window = new MainWindow { ResolveInstalledUpdateBuild = () => null };
        try
        {
            window.Show();
            var settings = OpenUpdateSettings(window);
            var startup = UpdateControl<CheckBox>(settings, "CheckUpdatesAtStartup");
            Assert.True(startup.IsChecked);

            ClickStartupCheckbox();
            Assert.False(startup.IsChecked);
            Assert.False(window.CheckUpdatesAtStartup);
            Assert.False(UpdateStartupPreference.Load(UpdateStartupPreference.SettingsPath));

            ClickStartupCheckbox();
            Assert.True(startup.IsChecked);
            Assert.True(window.CheckUpdatesAtStartup);
            Assert.True(UpdateStartupPreference.Load(UpdateStartupPreference.SettingsPath));

            void ClickStartupCheckbox()
            {
                var point = startup.TranslatePoint(new Point(8, startup.Bounds.Height / 2), settings);
                Assert.NotNull(point);
                settings.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
                settings.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", previous);
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Update_Offer_Shows_Plain_Notes_And_Requires_An_Explicit_Download_Choice()
    {
        var installed = new InstalledUpdateBuild(new string('a', 40), "linux-x64");
        var uri = new Uri("https://github.com/lowonopsec/GMPDT-Open/releases/tag/unified-bbbbbbb");
        var release = new UpdateRelease("unified-bbbbbbb", new string('b', 40), "Patch release",
            "Notes with [literal](https://example.test/) Markdown", uri, uri, 12345, new string('c', 64),
            uri, 123, new string('d', 64));

        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = MainWindow.CreateUpdateOfferDialog(installed, release, canInstall: true);
            var result = dialog.ShowDialog<bool>(owner);
            Assert.False(result.IsCompleted);
            Assert.Contains(dialog.GetVisualDescendants().OfType<SelectableTextBlock>(), b => b.Text == release.Notes);
            ClickButton(dialog, "Later");
            Assert.False(await result);

            dialog = MainWindow.CreateUpdateOfferDialog(installed, release, canInstall: true);
            result = dialog.ShowDialog<bool>(owner);
            Assert.False(result.IsCompleted);
            ClickButton(dialog, "Download Update");
            Assert.True(await result);

            dialog = MainWindow.CreateUpdateOfferDialog(installed, release, canInstall: false);
            result = dialog.ShowDialog<bool>(owner);
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Download Update"));
            Assert.Contains(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Release Notes"));
            ClickButton(dialog, "Later");
            Assert.False(await result);
        }
        finally
        {
            foreach (var dialog in owner.OwnedWindows.ToArray()) dialog.Close();
            owner.Close();
        }
    }

    internal static Window OpenUpdateSettings(MainWindow window)
    {
        window.FindControl<MenuItem>("OpenUpdateSettingsMenu").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(window.OwnedWindows, dialog => dialog.Title == "Settings");
    }

    internal static T UpdateControl<T>(Window settings, string name) where T : Control =>
        Assert.Single(settings.GetVisualDescendants().OfType<T>(), control => control.Name == name);

    private static void ClickButton(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
