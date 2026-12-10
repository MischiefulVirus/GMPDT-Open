// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PaintClone;
using PaintClone.Updater;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class UpdateDeferredNoticeTests
{
    [AvaloniaFact]
    public async Task Startup_Result_Remains_Actionable_After_Recovery_Dialog_And_Later()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var startupChecked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int checks = 0;
        var installed = new InstalledUpdateBuild(new string('a', 40), "linux-x64");
        var page = new Uri("https://github.com/lowonopsec/GMPDT-Open/releases/tag/unified-bbbbbbb");
        var release = new UpdateRelease("unified-bbbbbbb", new string('b', 40), "Test update", "Fixture release",
            page, page, 12345, new string('c', 64), page, 123, new string('d', 64));
        var editor = new MainWindow
        {
            ResolveInstalledUpdateBuild = () => installed,
            FetchUpdateRelease = (_, _) =>
            {
                checks++;
                startupChecked.TrySetResult();
                return Task.FromResult(release);
            },
        };
        var recovery = new Window { Title = "Recovery prompt", Width = 180, Height = 80 };
        editor.CheckUpdatesAtStartup = true;
        try
        {
            editor.Show();
            _ = recovery.ShowDialog(editor);
            await startupChecked.Task.WaitAsync(TimeSpan.FromSeconds(6), cancellation);
            Assert.Same(recovery, Assert.Single(editor.OwnedWindows));
            Assert.Contains("unified-bbbbbbb available", editor.LastUpdateCheckStatus);

            recovery.Close();
            Assert.Empty(editor.OwnedWindows);
            Assert.Equal(1, checks);
            var settings = UpdateUiTests.OpenUpdateSettings(editor);
            var status = UpdateUiTests.UpdateControl<TextBlock>(settings, "LastUpdateCheck");
            var review = UpdateUiTests.UpdateControl<Button>(settings, "CheckForUpdates");
            Assert.Contains("unified-bbbbbbb available", status.Text);
            Assert.Equal("Review Update…", review.Content);
            Assert.True(review.IsEnabled);

            review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => settings.OwnedWindows.Any(w => w.Title == "GMPDT update available"), cancellation);

            var offer = Assert.Single(settings.OwnedWindows);
            Assert.Equal(2, checks); // Review refreshes the trusted feed before offering the release.
            Assert.False(review.IsEnabled);
            var later = offer.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Later"));
            later.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => review.IsEnabled, cancellation);
            Assert.Empty(settings.OwnedWindows);
            Assert.Contains("unified-bbbbbbb available", status.Text);
        }
        finally
        {
            foreach (var dialog in editor.OwnedWindows.ToArray()) dialog.Close();
            editor.Close();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        while (!predicate()) await Task.Delay(20, timeout.Token);
    }
}
