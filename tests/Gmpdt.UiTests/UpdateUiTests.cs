// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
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
        window.FindControl<MenuItem>("CheckUpdatesAtStartupMenu").IsChecked = true;
        try
        {
            window.Show();
            _ = recovery.ShowDialog(window);
            await signal.Task.WaitAsync(TimeSpan.FromSeconds(6), TestContext.Current.CancellationToken);
            Assert.Equal(1, calls);
            Assert.StartsWith("Updates: No newer release", window.FindControl<MenuItem>("UpdateCheckStatusMenu").Header as string);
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
        window.FindControl<MenuItem>("CheckUpdatesAtStartupMenu").IsChecked = false;
        try
        {
            window.Show();
            await Task.Delay(TimeSpan.FromMilliseconds(1200), TestContext.Current.CancellationToken);
            Assert.Equal(0, calls);
            Assert.Equal("Updates: Startup checks off", window.FindControl<MenuItem>("UpdateCheckStatusMenu").Header);
            Assert.True(window.FindControl<MenuItem>("CheckForUpdatesMenu").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Manual_Check_Remains_Available_With_Startup_Off_And_Offers_Official_Download_On_Dev_Build()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            var startup = window.FindControl<MenuItem>("CheckUpdatesAtStartupMenu");
            var manual = window.FindControl<MenuItem>("CheckForUpdatesMenu");
            Assert.Equal(MenuItemToggleType.CheckBox, startup.ToggleType);
            startup.IsChecked = false;
            Assert.True(manual.IsEnabled);
            manual.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("GMPDT updates", dialog.Title);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t =>
                t.Text?.Contains("isn’t an official portable package", StringComparison.Ordinal) == true);
            ClickButton(dialog, "Close");
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            Assert.True(manual.IsEnabled);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Real_Help_Menu_Click_Toggles_The_Startup_Preference()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-update-settings-test-");
        string previous = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", folder.FullName);
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var help = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Help"));
            var startup = window.FindControl<MenuItem>("CheckUpdatesAtStartupMenu");
            Assert.True(startup.IsChecked);

            ClickHelpItem();
            Assert.False(startup.IsChecked);
            Assert.False(UpdateStartupPreference.Load(UpdateStartupPreference.SettingsPath));

            ClickHelpItem();
            Assert.True(startup.IsChecked);
            Assert.True(UpdateStartupPreference.Load(UpdateStartupPreference.SettingsPath));

            void ClickHelpItem()
            {
                help.Open();
                Dispatcher.UIThread.RunJobs();
                var top = TopLevel.GetTopLevel(startup);
                Assert.NotNull(top);
                var point = startup.TranslatePoint(new Point(startup.Bounds.Width / 2, startup.Bounds.Height / 2), top);
                Assert.NotNull(point);
                top.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
                top.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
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

    private static void ClickButton(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
