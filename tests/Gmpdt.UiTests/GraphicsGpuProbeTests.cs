// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class GraphicsGpuProbeTests
{
    [Fact]
    public void VerificationRequiresCorrectPixelsFromHardwareAndHonorsDisabledPreference()
    {
        string Test(VulkanBlurRoute route, int[] result) => EffectGpuProbe.Run("auto",
            (_, _) => (result, new VulkanBlurReport(route, "fixture adapter")), CancellationToken.None);

        int[] correct = [0x581e3c0c, 0x791e3c0c, unchecked((int)0x9a1e3c0c)];
        Assert.StartsWith("Verified Vulkan effect compute on fixture adapter", Test(VulkanBlurRoute.Hardware, correct));
        Assert.Contains("did not match", Test(VulkanBlurRoute.Hardware, [0, 0, 0]));
        Assert.Contains("did not match", Test(VulkanBlurRoute.Hardware, null));
        Assert.StartsWith("Hardware Vulkan compute was not verified", Test(VulkanBlurRoute.SoftwareVulkan, correct));
        Assert.Contains("can use the CPU", Test(VulkanBlurRoute.Unavailable, null));
        Assert.Contains("No GPU test was run", EffectGpuProbe.Run("off",
            (_, _) => throw new InvalidOperationException("Disabled diagnostics must not touch the backend."),
            CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => EffectGpuProbe.Run("auto",
            (_, _) => throw new InvalidOperationException("A canceled probe must not touch the backend."), canceled.Token));
    }

    [Fact]
    public void ReportSeparatesNativeWaylandFromX11SoftwarePenInput()
    {
        string Report(string renderer) => UiRendererDiagnostics.BuildReport(
            UiRendererPlan.Resolve(false, true, "wayland", renderer), null, null, null);
        Assert.Contains("native Wayland tablet pressure is not verified", Report("gpu"));
        Assert.Contains("even with software rendering", Report("software"));
    }

    [AvaloniaFact]
    public async Task SettingsGraphicsTestsRealComputeOnlyAfterClickAndKeepsFrameResultSeparate()
    {
        var editor = new MainWindow();
        Window settings = null, graphics = null;
        editor.Show();
        try
        {
            var settingsTask = editor.ShowEditorSettingsAsync("graphics");
            settings = Assert.Single(editor.OwnedWindows);
            var open = Assert.Single(settings.GetLogicalDescendants().OfType<Button>(),
                b => b.Content is string label && label.StartsWith("Graphics Diagnostics", StringComparison.Ordinal));
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            graphics = Assert.Single(settings.OwnedWindows);
            var controls = graphics.GetLogicalDescendants().ToArray();
            var test = Assert.Single(controls.OfType<Button>(), b => Equals(b.Content, "Test effect GPU"));
            var status = Assert.Single(controls.OfType<SelectableTextBlock>(), b =>
                AutomationProperties.GetName(b) == "Effect GPU test result");
            Assert.Equal("Not tested.", status.Text);
            test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var timeout = Stopwatch.StartNew();
            while (!test.IsEnabled && timeout.Elapsed < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.True(test.IsEnabled, "The on-demand GPU probe did not finish.");
            string result = status.Text;
            TestContext.Current.TestOutputHelper?.WriteLine(result);
            bool disabled = !EffectComputeContext.BackendAllowed(Environment.GetEnvironmentVariable("GMPDT_GPU_EFFECTS"));
            if (disabled) Assert.Contains("No GPU test was run", result);
            else if (Environment.GetEnvironmentVariable("GMPDT_EXPECT_VULKAN") == "Hardware")
                Assert.StartsWith("Verified Vulkan effect compute", result);
            else Assert.True(result.StartsWith("Verified Vulkan effect compute") ||
                             result.StartsWith("Hardware Vulkan compute was not verified"), result);
            Assert.Single(controls.OfType<SelectableTextBlock>(), b => AutomationProperties.GetName(b) == "Observed UI renderer");
            graphics.Close();
            graphics = null;
            settings.Close();
            settings = null;
            await settingsTask;
        }
        finally { graphics?.Close(); settings?.Close(); editor.Close(); }
    }
}
