// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using PaintClone.Updater;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class GraphicsDiagnosticReportTests
{
    [Fact]
    public void ReportNamesBuildWithoutIncludingInstallPath()
    {
        var build = new InstalledUpdateBuild(new string('9', 40), "win-x64");
        var plan = UiRendererPlan.Resolve(true, false, null, null);
        string report = UiRendererDiagnostics.BuildReport(plan, "Observed frame: software.", "Image processing: CPU.", build);
        Assert.Contains("Build: unified-9999999", report);
        Assert.Contains(".NET:", report);
        Assert.Contains("Observed frame: software.", report);
        Assert.Contains("Image processing: CPU.", report);
        Assert.DoesNotContain(AppContext.BaseDirectory, report);
    }

    [AvaloniaFact]
    public async Task CopyButtonCopiesTheObservedFrameAndEffectStatus()
    {
        var dialog = UiRendererDiagnostics.CreateDialog(UiRendererPlan.Resolve(false, true, null, "gpu"), "Image processing: CPU.");
        dialog.Show();
        try
        {
            var clipboard = dialog.Clipboard!;
            await clipboard.SetTextAsync("previous text");
            Dispatcher.UIThread.RunJobs();
            using var frame = dialog.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("previous text", await clipboard.TryGetTextAsync());
            var button = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(),
                item => Equals(item.Content, "Copy Diagnostic Report"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var report = await clipboard.TryGetTextAsync();
            Assert.Contains("Observed frame: Skia software raster.", report);
            Assert.Contains("Image processing: CPU.", report);
        }
        finally { dialog.Close(); }
    }
}
