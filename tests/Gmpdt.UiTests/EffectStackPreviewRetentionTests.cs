// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EffectStackPreviewRetentionTests
{
    [AvaloniaFact]
    public async Task ReorderingKeepsTheVisibleOverlayUntilReplacementAndOffOrCloseClearsIt()
    {
        var editor = new MainWindow();
        editor.Show();
        Dispatcher.UIThread.RunJobs();
        var view = editor.FindControl<DocumentView>("View")!;
        var document = view.Document;
        document.MarkSaved();
        int history = document.HI;
        try
        {
            using var frame = editor.CaptureRenderedFrame();
            var edit = editor.EditLayerEffectStack();
            var dialog = Assert.Single(editor.OwnedWindows, window => window.Title == "Layer Effect Stack");
            using var dialogFrame = dialog.CaptureRenderedFrame();
            Click(dialog, "Load VHS Cover");
            await WaitForReady(dialog);
            var previous = Assert.IsType<WriteableBitmap>(CanvasOverlay(view));

            Click(dialog, "Move Down");
            // Observe on the same dispatcher turn as the real button event, before the
            // asynchronous full recipe can publish. The current overlay must still exist.
            Assert.Same(previous, CanvasOverlay(view));

            var preview = Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>(),
                check => Equals(check.Content, "Preview on canvas"));
            preview.IsChecked = false;
            Assert.Null(CanvasOverlay(view));

            preview.IsChecked = true;
            await WaitForReady(dialog);
            Assert.IsType<WriteableBitmap>(CanvasOverlay(view));
            Click(dialog, "Move Up");
            Click(dialog, "Cancel");
            await edit.WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
            await Task.Delay(30, TestContext.Current.CancellationToken);
            Assert.Null(CanvasOverlay(view));
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
        }
        finally
        {
            foreach (var child in editor.OwnedWindows.ToArray()) child.Close();
            Dispatcher.UIThread.RunJobs();
            if (editor.IsVisible) editor.Close();
        }
    }

    private static object CanvasOverlay(DocumentView view) =>
        typeof(DocumentView).GetField("editSurface", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view);

    private static void Click(Window dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitForReady(Window dialog)
    {
        bool Ready() => dialog.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Preview ready");
        for (int i = 0; i < 150 && !Ready(); i++)
            await Task.Delay(40, TestContext.Current.CancellationToken);
        Assert.True(Ready(), "The latest Effect Stack preview should finish.");
    }
}
