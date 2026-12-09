// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class UpdateRestartCloseTests
{
    [AvaloniaFact]
    public async Task CancelingUpdateSavePromptKeepsTheWindowAndDirtyDocument()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            document.Active.Bmp.SetPixel(2, 2, System.Drawing.Color.Red);
            document.Commit("Keep this edit");
            Assert.True(document.Dirty);

            var confirm = typeof(MainWindow).GetMethod("ConfirmEditorCloseAsync",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(confirm);
            var result = (Task<bool>)confirm.Invoke(window, null)!;
            ClickSavePrompt(window, "Cancel");

            Assert.False(await result);
            Assert.True(window.IsVisible);
            Assert.True(document.Dirty);
            Assert.Equal(System.Drawing.Color.Red.ToArgb(), document.Active.Bmp.GetPixel(2, 2).ToArgb());

            window.Close();
            Assert.True(window.IsVisible);
            ClickSavePrompt(window, "Discard");
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
                if (window.OwnedWindows.Any())
                    ClickSavePrompt(window, "Discard");
            }
        }
    }

    private static void ClickSavePrompt(Window owner, string label)
    {
        Dispatcher.UIThread.RunJobs();
        var prompt = Assert.Single(owner.OwnedWindows.OfType<Window>());
        Assert.Equal("Unsaved changes", prompt.Title);
        var button = Assert.Single(prompt.GetVisualDescendants().OfType<Button>()
            .Where(candidate => Equals(candidate.Content, label)));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
